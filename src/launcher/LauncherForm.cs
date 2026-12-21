using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace CoCHD
{
    /// <summary>One settings line. Values live in PatchSettings / GameOptions, so the Start page and the detail pages share them.</summary>
    sealed class Row
    {
        public string Label;
        public RowKind Kind;
        public Func<string> Value;
        public Func<bool> IsOn;
        public Action<int> Change;
        public Func<double> Ratio;
        public Action<double> SetRatio;
        public Action Activate;
    }

    sealed class Page
    {
        public string Title, Name;

        public readonly List<Row> Rows = new List<Row>();
        public Func<string> Note;              // small text above the footer

    }

    sealed partial class LauncherForm : Form
    {
        const int W=1024, H=576;
        readonly string dir;
        readonly PatchSettings s;
        readonly GameOptions options = GameOptions.Load();
        readonly GameCheck check;
        readonly Pads pads = new Pads();
        readonly MenuSounds sounds = new MenuSounds();
        readonly System.Windows.Forms.Timer padTimer = new System.Windows.Forms.Timer { Interval = 20 };
        readonly System.Windows.Forms.Timer animTimer = new System.Windows.Forms.Timer { Interval = 15 };
        readonly ToolTip tip = new ToolTip { InitialDelay = 300, ReshowDelay = 100 };
        readonly List<Page> pages = new List<Page>();
        readonly string uninstSetup;
        Image labsLogo;
        float scale = 1f;          // window DPI / 96
        float renderScale = 1f;    // scale of the surface currently drawn on (window or /snapshot bitmap)

        int cur, focus;
        PadKind activePadKind = PadKind.None;
        bool snapshotMode;
        string statusMessage;
        DateTime statusUntil = DateTime.MinValue;
        ushort prevButtons;
        int prevAxisY, prevAxisX;
        DateTime nextRepeat = DateTime.MinValue;

        UpdateInfo pendingUpdate;
        string updateText;
        bool updateBusy;

        // key binding: the action waiting for a key, and when Del went down (held 1 s = clear)
        GameAction capturing;
        DateTime delDown = DateTime.MinValue;

        sealed class Hit { public RectangleF R; public Action OnClick; public Action<MouseEventArgs> OnPoint; public string Tip; public bool Hand = true; }
        readonly List<Hit> hits = new List<Hit>();
        string shownTip;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Test switch /nobackdrop: without the pale picture from the game (to compare).</summary>
        public static bool NoBackdrop;

        public LauncherForm(string dir)
        {
            this.dir = dir;
            check = Game.Check(dir);
            s = PatchSettings.Load(dir);
            sounds.Enabled = s.Sounds;
            uninstSetup = Path.Combine(dir, Game.PatchDir, "CoCHD_Setup.exe");
            updateText = s.UpdateCheck ? T.Get("i_upd_checking") : T.Get("btn_check_upd");
            if (!NoBackdrop) LoadPictures();

            Text = T.Get("title");
            FormBorderStyle = FormBorderStyle.None;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.Black;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            scale = Fit(BladeDpi.WindowDpi(this) / 96f);
            ClientSize = new Size((int)Math.Round(W * scale), (int)Math.Round(H * scale));

            var appIcon = BladeDpi.AppIcon(Path.Combine(dir, Game.PatchDir, IconArt.IconFile));
            if (appIcon != null) Icon = appIcon;
            try
            {
                var st = typeof(LauncherForm).Assembly.GetManifestResourceStream("labs.png");
                if (st != null) labsLogo = Image.FromStream(st);
            }
            catch (Exception) { }

            BuildPages();

            padTimer.Tick += OnPadTick;
            padTimer.Start();
            animTimer.Tick += OnAnimTick;
            Shown += (o, e) => MaybeAutoCheckUpdate();
        }

        // ------------------------------------------------------------------ DPI

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            CenterToScreen();
        }

        protected override void WndProc(ref Message m)
        {
            float sc = BladeDpi.HandleDpiChanged(this, ref m);
            if (sc > 0)
            {
                scale = Fit(sc);
                ClientSize = new Size((int)Math.Round(W * scale), (int)Math.Round(H * scale));
                Invalidate();
                return;
            }
            base.WndProc(ref m);
        }

        // ------------------------------------------------------------------ pages

        Row Toggle(string key, Func<bool> get, Action<bool> set)
        {
            return new Row
            {
                Label = T.Get(key), Kind = RowKind.Toggle, IsOn = get,
                Value = () => get() ? T.Get("on") : T.Get("off"),
                Change = d => set(!get()),
            };
        }

        /// <summary>A list of (value, text) pairs; a value set by hand in the ini is shown as "Custom (…)".</summary>
        Row Choice(string key, string[][] items, Func<string> get, Action<string> set)
        {
            Func<int> index = () =>
            {
                for (int i = 0; i < items.Length; i++)
                    if (string.Equals(items[i][0], get(), StringComparison.OrdinalIgnoreCase)) return i;
                return -1;
            };
            return new Row
            {
                Label = T.Get(key), Kind = RowKind.Choice,
                Value = () => { int i = index(); return i >= 0 ? items[i][1] : T.Get("opt_custom", get()); },
                Change = d => { int i = index(); set(items[((Math.Max(0, i) + d) % items.Length + items.Length) % items.Length][0]); },
            };
        }

        Row Number(string key, double min, double max, double step, Func<double> get, Action<double> set, Func<string> text)
        {
            return new Row
            {
                Label = T.Get(key), Kind = RowKind.Number, Value = text,
                Ratio = () => (get()-min)/(max-min),
                SetRatio = x => set(Math.Max(min, Math.Min(max, Math.Round((min + x*(max-min))/step)*step))),
                Change = d => set(Math.Max(min, Math.Min(max, Math.Round((get() + d * step) / step) * step))),
            };
        }

        Row Act(string key, Func<string> value, Action act)
        {
            return new Row { Label = T.Get(key), Kind = RowKind.Action, Value = value, Activate = act };
        }

        static Row Info(string label, string value)
        {
            return new Row { Label = label, Kind = RowKind.Info, Value = () => value };
        }

        Page NewPage(string key, string name)
        {
            var p = new Page { Title = T.Get(key), Name = name };
            pages.Add(p);
            return p;
        }

        static string[] P(string value, string text) { return new[] { value, text }; }

        void BuildPages()
        {
            var auto = Display.Auto();
            var resolutions = new List<string[]> { P("auto", T.Get("gfx_res_auto", auto.Width, auto.Height)) };
            foreach (var m in Display.Modes()) resolutions.Add(P(m.Width + "x" + m.Height, m.ToString()));
            var modes = new[] { P("fullscreen", T.Get("gfx_mode_fs")), P("borderless", T.Get("gfx_mode_bl")), P("windowed", T.Get("gfx_mode_win")) };
            Func<Row> mode = () => Choice("gfx_mode", modes, () => s.Mode, v => s.Mode = v);
            Func<Row> grain = () => Toggle("gfx_grain", () => s.FilmGrain, v => s.FilmGrain = v);
            Func<Row> mouse = () => Toggle("mo_modern", () => s.ModernMouse, v => s.ModernMouse = v);
            Func<Row> pad = () => Toggle("pad_enable", () => s.Pad, v => s.Pad = v);
            Func<Row> intro = () => Toggle("ga_intro", () => s.SkipIntro, v => s.SkipIntro = v);
            Func<Row> subtitles = () => Toggle("au_subtitles", () => s.Subtitles, v => s.Subtitles = v);

            var start = NewPage("nav_start", "start");
            start.Rows.Add(mouse());
            start.Rows.Add(pad());
            start.Rows.Add(grain());
            start.Rows.Add(LanguageRow());
            start.Rows.Add(subtitles());
            start.Rows.Add(intro());
            var controls = NewPage("nav_mouse","controls");

            var gfx = NewPage("nav_gfx", "graphics");
            gfx.Rows.Add(Choice("gfx_res", resolutions.ToArray(), () => s.Resolution, v => s.Resolution = v));
            gfx.Rows.Add(mode());
            gfx.Rows.Add(Choice("gfx_aa", new[] { P("0", T.Get("gfx_off")), P("2", "2x MSAA"), P("4", "4x MSAA"), P("8", "8x MSAA") },
                () => s.Msaa.ToString(Inv), v => s.Msaa = int.Parse(v, Inv)));
            gfx.Rows.Add(Choice("gfx_af", new[] { P("0", T.Get("gfx_af_off")), P("4", T.Get("gfx_af_x", 4)), P("8", T.Get("gfx_af_x", 8)), P("16", T.Get("gfx_af_x", 16)) },
                () => s.Anisotropy <= 1 ? "0" : s.Anisotropy.ToString(Inv), v => s.Anisotropy = int.Parse(v, Inv)));
            gfx.Rows.Add(Toggle("gfx_vsync", () => s.VSync, v => s.VSync = v));
            gfx.Rows.Add(Toggle("gfx_stretch", () => s.StretchFullscreenImages, v => s.StretchFullscreenImages = v));
            gfx.Rows.Add(grain());

            var audio = new Page();
            var spk = Speakers.Config();
            audio.Rows.Add(Info(T.Get("au_windows"), spk == null ? T.Get("spk_unknown") : T.Get(spk)));
            audio.Rows.Add(Act("au_open_row", () => T.Get("act_open"), () => { try { Process.Start("control.exe", "mmsys.cpl"); } catch (Exception) { } }));


            var kb = keysPage = new Page { Name="keys", Title=T.Get("keys_title") };
            controls.Rows.Add(mouse());
            controls.Rows.Add(Number("mo_sens", 0.1, 10, 0.1, () => s.Sens, v => s.Sens = v,
                () => s.ModernMouse ? s.Sens.ToString("0.0", Inv) : T.Get("mo_sens_off")));
            if (options.Loaded)
            {
                controls.Rows.Add(Toggle("mo_invert", () => options.InvertMouse, v => options.InvertMouse = v));
                var presets = new[] { T.Get("keys_modern"), T.Get("keys_original") };
                int preset = 0;
                kb.Rows.Add(new Row
                {
                    Label = T.Get("keys_preset"), Kind = RowKind.Choice, Value = () => presets[preset],
                    Change = d => preset = (preset + d + 2) % 2,
                    Activate = () => options.Apply(preset == 0 ? GameOptions.ModernLayout() : GameOptions.OriginalLayout()),
                });
                foreach (var a in GameOptions.Actions)
                {
                    var act = a;
                    kb.Rows.Add(new Row
                    {
                        Label = act.Name, Kind = RowKind.Action,
                        Value = () => capturing == act ? T.Get("keys_capture") : KeyText(act),
                        Activate = () => StartCapture(act),
                    });
                }
            }
            else
                kb.Note = () => T.Get("keys_nofile");

            controls.Rows.Add(Act("keys_title", () => T.Get("keys_edit"), () => SelectPage(5)));
            var ctl = padPage = new Page { Name="controller", Title=L("Controller-Belegung","Controller layout") };
            controls.Rows.Add(pad());
            controls.Rows.Add(Number("pad_look", 60, 400, 20, () => s.PadLook, v => s.PadLook = v, () => s.PadLook.ToString("0", Inv) + " °/s"));
            controls.Rows.Add(Toggle("pad_invert", () => s.PadInvert, v => s.PadInvert = v));
            controls.Rows.Add(Choice("c_glyphs", new[] { P("auto", T.Get("c_glyphs_auto")), P("xbox", "Xbox"), P("ps", "PlayStation") },
                () => s.Glyphs, v => s.Glyphs = v));
            controls.Rows.Add(new Row { Label=ctl.Title, Kind=RowKind.Action, Value=()=>L("Anzeigen","View"), Activate=()=>SelectPage(6) });
            Func<string, string> an = id => GameOptions.Action(id).Name;
            // the Xbox version's default layout (manual: Controller Configuration 1)
            foreach (var r in new[]
            {
                P(T.Get("pad_lstick"), T.Get("pad_move")), P(T.Get("pad_rstick"), T.Get("pad_lookaround")),
                P("RT / R2", an("fire")), P("LT / L2", an("aim")), P(T.Get("pad_a"), an("action")), P(T.Get("pad_b"), an("crouch")),
                P(T.Get("pad_x"), an("jump")), P(T.Get("pad_y"), an("reload")), P("LB / L1", an("heal")), P("RB / R1", an("inv")),
                P(T.Get("pad_r3"), an("sneak")), P(T.Get("pad_view"), an("skip")), P("Start / Options", T.Get("pad_menu")),
                P(T.Get("pad_dup"), T.Get("pad_nextweapon")), P(T.Get("pad_ddown"), an("weapon")),
                P(T.Get("pad_dleft"), an("leanl")), P(T.Get("pad_dright"), an("leanr")),
            })
                ctl.Rows.Add(Info(r[0], r[1]));

            var game = NewPage("nav_game", "game");
            game.Rows.Add(LanguageRow());
            game.Rows.Add(intro());
            game.Rows.Add(subtitles());
            game.Rows.AddRange(audio.Rows);
            game.Rows.Add(Act("ga_saves_row", () => T.Get("act_open"), () =>
            {
                var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"Bethesda\Call of Cthulhu");
                if (Directory.Exists(d)) Process.Start("explorer.exe", "\"" + d + "\"");
            }));

            var info = NewPage("nav_info", "info");

            info.Rows.Add(Toggle("i_upd_auto", () => s.UpdateCheck, v => s.UpdateCheck = v));
            info.Rows.Add(Act("i_upd_row", () => updateText, OnUpdateAction));
            info.Rows.Add(Toggle("s_sounds", () => s.Sounds, v => { s.Sounds = v; sounds.Enabled = v; }));
            var langs = new[] { P("auto", T.Get("lang_auto")), P("de", "Deutsch"), P("en", "English") };
            info.Rows.Add(new Row
            {
                Label = T.Get("info_lang"), Kind = RowKind.Choice,
                Value = () => langs.First(l => l[0] == T.Language)[1],
                Change = d => ChangeLanguage(langs[(Array.FindIndex(langs, l => l[0] == T.Language) + d + 3) % 3][0]),
            });
            info.Rows.Add(Act("info_open_row", () => T.Get("act_open"), () => Process.Start("explorer.exe", "\"" + dir + "\"")));
            info.Rows.Add(Act("info_readme_row", () => T.Get("act_open"), () =>
            {
                var r = Path.Combine(dir, Game.PatchDir, "README.txt");
                if (File.Exists(r)) Process.Start("notepad.exe", "\"" + r + "\"");
            }));
            if (File.Exists(uninstSetup))
                info.Rows.Add(Act("info_uninstall_row", () => T.Get("act_remove"), () =>
                {
                    // the uninstaller replaces this launcher with the original: start it, then get out of its way
                    Ask(L("Setup zum Entfernen öffnen?", "Open setup to uninstall?"),()=>{
                        Process.Start(new ProcessStartInfo(uninstSetup, "/uninstall") { WorkingDirectory = dir });
                        Close();
                    });
                }));
            info.Rows.Add(new Row { Label="BockwurstWilly Labs", Kind=RowKind.Action,
                Value=()=>"bockwurstwilly.github.io", Activate=()=>Updater.OpenPage("https://bockwurstwilly.github.io/") });
            pages.Add(kb);
            pages.Add(ctl);
            info.Note = () =>
                T.Get("info_game", check.Version + (check.LargeAddressAware ? "  ·  Large Address Aware" : "")) + "\n" +
                (check.Ok ? (check.Tested ? T.Get("info_tested") : T.Get("info_untested")) : T.Get("info_problems") + " " + string.Join(" | ", check.Problems)) +
                "\n" + T.Get("i_patch", Version.Text) + "\n" + T.Get("i_thirdparty");
        }

        Row LanguageRow() { return Choice("ga_lang", new[] { P("English", "English"), P("Deutsch", "Deutsch"), P("Francais", "Français") },
                () => s.Language, v => s.Language = v); }

        string KeyText(GameAction a)
        {
            var k = options.Get(a);
            if (!k.HasValue || k.Value.IsNone) return "—";
            // Windows names some keys in capitals ("UMSCHALT"): write them like the others
            var t = k.Value.ToString();
            return t.Length > 1 && t == t.ToUpperInvariant() && t.Any(char.IsLetter) ? t.Substring(0, 1) + t.Substring(1).ToLowerInvariant() : t;
        }

        void ChangeLanguage(string lang)
        {
            if (lang == T.Language || snapshotMode) return;
            if (Game.IsRunning() || !Save(true)) return;
            try { T.SaveLanguage(dir, lang); } catch (Exception) { }
            Application.Restart();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            hits.Clear();
            renderScale = scale;
            BladeDpi.Paint(e, this, scale, ref backBuffer, Render);
        }

        Bitmap backBuffer;
        string Warning()
        {
            if (!check.Ok) return T.Get("st_problem");
            if (!File.Exists(Path.Combine(dir, @"Engine\dinput8.dll")) || !File.Exists(Path.Combine(dir, @"Engine\scripts\CoCHD.asi")))
                return T.Get("st_notinstalled");
            return null;
        }
        void MoveFocus(int d)
        {
            if (capturing != null) return;
            int n = pages[cur].Rows.Count;
            if (n == 0) return;
            int nf = Math.Max(0, Math.Min(n - 1, focus + d));
            if (nf != focus) { focus = nf; Follow(); sounds.Play("move"); Invalidate(); }
        }

        void ChangeFocused(int d)
        {
            if (capturing != null) return;
            var rows = pages[cur].Rows;
            if (focus >= rows.Count) return;
            var row = rows[focus];
            if (row.Change == null) return;
            row.Change(d);
            sounds.Play(row.Kind == RowKind.Toggle ? "toggle" : "value");
            Invalidate();
        }

        void ActivateFocused()
        {
            if (capturing != null) return;
            var rows = pages[cur].Rows;
            if (focus >= rows.Count) return;
            var row = rows[focus];
            if (row.Activate != null) { sounds.Play("select"); row.Activate(); }
            else ChangeFocused(+1);
            Invalidate();
        }

        void CloseWithSound()
        {
            if (capturing != null) { CancelCapture(); return; }
            sounds.Play("back");
            Thread.Sleep(120);
            Close();
        }

        // ------------------------------------------------------------------ key binding (inline)

        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);

        void StartCapture(GameAction a)
        {
            capturing = a;
            delDown = DateTime.MinValue;
            ShowStatus(T.Get("keys_capture_hint"), 30);
        }

        void CancelCapture()
        {
            if (capturing == null) return;
            capturing = null;
            statusMessage = null;
            Invalidate();
        }

        void FinishCapture(GameKey k)
        {
            var a = capturing;
            capturing = null;
            statusMessage = null;
            options.Assign(a, k);
            sounds.Play("apply");
            Invalidate();
        }

        /// <summary>DirectInput key code (set-1 scan code, extended keys with bit 7) for a key message.</summary>
        static int ToDik(Keys vk, bool extended, int scan)
        {
            switch (vk)
            {
                case Keys.ShiftKey: return (GetAsyncKeyState(0xA1) & 0x8000) != 0 ? 0x36 : 0x2A;
                case Keys.ControlKey: return (GetAsyncKeyState(0xA3) & 0x8000) != 0 ? 0x9D : 0x1D;
                case Keys.Menu: return (GetAsyncKeyState(0xA5) & 0x8000) != 0 ? 0xB8 : 0x38;
            }
            if (scan == 0) scan = (int)MapVirtualKey((uint)vk, 0);
            if (scan == 0 || scan > 0x7F) return 0;
            return scan | (extended ? 0x80 : 0);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            const int WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
            if (capturing != null && (msg.Msg == WM_KEYDOWN || msg.Msg == WM_SYSKEYDOWN))
            {
                var vk = keyData & Keys.KeyCode;
                if (vk == Keys.Escape) { CancelCapture(); return true; }
                if (vk == Keys.Delete)
                {
                    if ((((long)msg.LParam >> 30) & 1) == 0) delDown = DateTime.UtcNow;   // first press, not auto-repeat
                    return true;
                }
                int dik = ToDik(vk, ((long)msg.LParam & (1 << 24)) != 0, (int)(((long)msg.LParam >> 16) & 0xFF));
                if (dik > 0) FinishCapture(GameKey.Key(dik));
                return true;
            }
            if(question!=null){
                if(keyData==Keys.Escape)Answer(false);
                else if(keyData==Keys.Enter || keyData==Keys.Space)Answer(yes);
                else if(keyData==Keys.Left || keyData==Keys.Right){yes=keyData==Keys.Right; Invalidate();}
                return true;
            }
            keyboard=true;
            switch (keyData)
            {
                case Keys.Control | Keys.Enter: PlayNow(); return true;
                case Keys.Up: MoveFocus(-1); return true;
                case Keys.Down: MoveFocus(+1); return true;
                case Keys.Left: ChangeFocused(-1); return true;
                case Keys.Right: ChangeFocused(+1); return true;
                case Keys.Enter:
                case Keys.Space: ActivateFocused(); return true;
                case Keys.PageUp:
                case Keys.Q: PageStep(-1); return true;
                case Keys.PageDown:
                case Keys.E: PageStep(1); return true;
                case Keys.F5: SaveAndApply(); return true;
                case Keys.F6: Defaults(); return true;
                case Keys.Escape: Back(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>Del while capturing: released early binds Del itself, held for a second clears the binding.</summary>
        void DelTick()
        {
            if (capturing == null || delDown == DateTime.MinValue) return;
            if ((GetAsyncKeyState((int)Keys.Delete) & 0x8000) == 0) { delDown = DateTime.MinValue; FinishCapture(GameKey.Key(0xD3)); }
            else if ((DateTime.UtcNow - delDown).TotalMilliseconds >= 1000) { delDown = DateTime.MinValue; FinishCapture(GameKey.None); }
        }

        Hit HitAt(Point pt)
        {
            var p = new PointF(pt.X / scale, pt.Y / scale);
            for (int i = hits.Count - 1; i >= 0; i--)
                if (hits[i].R.Contains(p) && (hits[i].OnClick != null || hits[i].OnPoint != null || hits[i].Tip != null))
                    return hits[i];
            return null;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            keyboard=false;
            if (capturing != null)
            {
                switch (e.Button)
                {
                    case MouseButtons.Left: FinishCapture(GameKey.Button(GameKey.MouseLeft)); break;
                    case MouseButtons.Right: FinishCapture(GameKey.Button(GameKey.MouseRight)); break;
                    case MouseButtons.Middle: FinishCapture(GameKey.Button(GameKey.MouseMiddle)); break;
                    case MouseButtons.XButton1: FinishCapture(GameKey.Button(GameKey.Mouse4)); break;
                }
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            var h = HitAt(e.Location);
            if (h == null) {
                if(e.Y < 44*scale) { ReleaseCapture(); SendMessage(Handle,0xA1,(IntPtr)2,IntPtr.Zero); }
                return;
            }
            if (h.OnPoint != null) h.OnPoint(e);
            else if (h.OnClick != null) h.OnClick();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if(drag!=null && Capture){drag(e);return;}
            var h = HitAt(e.Location);
            Cursor = h != null && h.Hand && (h.OnClick != null || h.OnPoint != null) ? Cursors.Hand : Cursors.Default;
            string t = h != null ? h.Tip : null;
            if (t != shownTip)
            {
                shownTip = t;
                if (t == null) tip.Hide(this);
                else tip.Show(t, this, e.X + 12, e.Y + 22, 6000);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if(question!=null)return;
            if (capturing != null) { FinishCapture(GameKey.Button(e.Delta > 0 ? GameKey.WheelUp : GameKey.WheelDown)); return; }
            MoveFocus(e.Delta > 0 ? -1 : 1);
        }

        // ------------------------------------------------------------------ controller

        void OnPadTick(object sender, EventArgs e)
        {
            DelTick();
            if (statusMessage != null && DateTime.UtcNow >= statusUntil)
            {
                statusMessage = null;
                Invalidate();
            }

            var st = pads.Poll();
            if (pads.Kind != activePadKind)
            {
                activePadKind = pads.Kind;
                Invalidate();
            }
            if (Form.ActiveForm != this)
            {
                prevButtons = st.Buttons;
                return;
            }

            Navigate(st);
        }

        void Navigate(PadState st)
        {
            ushort pressed = (ushort)(st.Buttons & ~prevButtons);
            prevButtons = st.Buttons;
            if(question!=null) {
                if((pressed & Pads.B)!=0)Answer(false);
                else if((pressed & Pads.A)!=0)Answer(yes);
                else if((pressed & (Pads.DPadLeft|Pads.DPadRight))!=0 || Math.Abs((int)st.LX)>16000) {
                    yes=st.Has(Pads.DPadRight)||st.LX>16000;Invalidate();
                }
                return;
            }
            if (capturing != null)
            {
                // a key binding wants a keyboard key or mouse button; B on the pad cancels
                if ((pressed & Pads.B) != 0) CancelCapture();
                return;
            }

            int ay = st.Has(Pads.DPadUp) || st.LY > 16000 ? -1 : (st.Has(Pads.DPadDown) || st.LY < -16000 ? 1 : 0);
            int ax = st.Has(Pads.DPadLeft) || st.LX < -16000 ? -1 : (st.Has(Pads.DPadRight) || st.LX > 16000 ? 1 : 0);
            bool moveY = (ay != 0 && ay != prevAxisY) || (ay != 0 && DateTime.UtcNow >= nextRepeat);
            bool newAxis = ax != prevAxisX;
            bool moveX = (ax != 0 && ax != prevAxisX) || (ax != 0 && DateTime.UtcNow >= nextRepeat);
            if (ay != prevAxisY || ax != prevAxisX) nextRepeat = DateTime.UtcNow.AddMilliseconds(400);
            else if (moveY || moveX) nextRepeat = DateTime.UtcNow.AddMilliseconds(110);
            prevAxisY = ay;
            prevAxisX = ax;

            if(pressed!=0 || moveX || moveY)keyboard=true;
            if ((pressed & Pads.LB) != 0) { PageStep(-1);return; }
            if ((pressed & Pads.RB) != 0) { PageStep(1);return; }
            if ((pressed & Pads.Y) != 0) SaveAndApply();
            if ((pressed & Pads.X) != 0) { Defaults();return; }
            if ((pressed & Pads.B) != 0) { Back(); return; }
            if ((pressed & Pads.Start) != 0) { PlayNow(); return; }
            if (moveY) MoveFocus(ay);
            if (moveX && !moveY && (newAxis || (focus<pages[cur].Rows.Count && pages[cur].Rows[focus].Kind==RowKind.Number))) ChangeFocused(ax);
            if ((pressed & Pads.A) != 0) ActivateFocused();
        }

        PadKind GlyphKind()
        {
            if (s.Glyphs == "xbox") return PadKind.Xbox;
            if (s.Glyphs == "ps") return PadKind.PlayStation;
            return activePadKind != PadKind.None ? activePadKind : PadKind.Xbox;
        }

        // ------------------------------------------------------------------ actions

        void ShowStatus(string msg, int seconds = 4)
        {
            statusMessage = msg;
            statusUntil = DateTime.UtcNow.AddSeconds(seconds);
            Invalidate();
        }

        bool Save(bool withMessages)
        {
            if (Game.IsRunning())
            {
                if (withMessages) MessageBox.Show(this, T.Get("err_running"), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            try
            {
                s.Save();
                if (options.Loaded) options.Save();
                return true;
            }
            catch (Exception ex)
            {
                if (withMessages) MessageBox.Show(this, T.Get("err_save", ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        void SaveAndApply()
        {
            if (!Save(true)) return;
            sounds.Play("apply");
            ShowStatus(T.Get("st_saved"));
        }

        public void PlayNow()
        {
            if (!Save(true)) return;
            try
            {
                padTimer.Stop();
                if (Opacity > 0 && sounds.Enabled) { sounds.Play("play"); Thread.Sleep(350); }
                // The game needs the foreground at startup. Let it take it, and only close once its
                // window is in front - closing earlier hands the focus to whatever window was before.
                NativeMethods.AllowSetForegroundWindow(-1);
                var game = Process.Start(new ProcessStartInfo(Path.Combine(dir, Game.Exe)) { WorkingDirectory = Path.Combine(dir, Game.EngineDir), UseShellExecute = true });
                Hide();
                var until = DateTime.Now.AddSeconds(20);
                while (game != null && !game.HasExited && DateTime.Now < until)
                {
                    game.Refresh();
                    if (game.MainWindowHandle != IntPtr.Zero)
                    {
                        NativeMethods.SetForegroundWindow(game.MainWindowHandle);
                        break;
                    }
                    Application.DoEvents();
                    Thread.Sleep(100);
                }
                Close();
            }
            catch (Exception ex)
            {
                Show();
                padTimer.Start();
                MessageBox.Show(this, T.Get("err_start", ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>Look for updates each time the launcher starts (if enabled), never with /snapshot.</summary>
        void MaybeAutoCheckUpdate()
        {
            if (!s.UpdateCheck || snapshotMode || Opacity == 0) return;
            CheckUpdatesAsync(true);
        }

        void OnUpdateAction()
        {
            if (updateBusy) return;
            if (pendingUpdate != null)
            {
                if (!Updater.CanInstall(dir))
                {
                    Updater.OpenPage(pendingUpdate.PageUrl);
                    return;
                }
                if (Game.IsRunning()) { ShowStatus(T.Get("err_running"));return; }
                Ask(T.Format("upd_confirm", pendingUpdate.Version), DownloadUpdate);
                return;
            }
            CheckUpdatesAsync(false);
        }

        void DownloadUpdate()
        {
            var info = pendingUpdate;
            updateBusy = true;
            updateText = T.Get("i_upd_downloading");
            Invalidate();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var setup = Updater.Download(info);
                    RunOnUi(() =>
                    {
                        try { Updater.StartSetup(setup, dir, T.Language); Close(); }
                        catch(Exception ex) { updateBusy=false; updateText=T.Get("i_upd_err"); ShowStatus(ex.Message); }
                    });
                }
                catch (Exception ex)
                {
                    RunOnUi(() =>
                    {
                        updateBusy = false;
                        updateText = T.Get("i_upd_err");
                        Invalidate();
                        MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    });
                }
            });
        }

        void RunOnUi(Action a)
        {
            try
            {
                if (!IsDisposed && IsHandleCreated) BeginInvoke(a);
            }
            catch (InvalidOperationException) { }
        }

        void CheckUpdatesAsync(bool silent)
        {
            updateBusy = true;
            updateText = T.Get("i_upd_checking");
            Invalidate();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var info = Updater.Check();
                    RunOnUi(() =>
                    {
                        updateBusy = false;
                        pendingUpdate = info;
                        if (info != null)
                        {
                            updateText = Updater.CanInstall(dir) ? T.Format("btn_install_upd", info.Version) : T.Get("btn_open_rel");
                            ShowStatus(T.Format("i_upd_avail", info.Version));
                        }
                        else updateText = T.Get("i_upd_latest");
                        Invalidate();
                    });
                }
                catch (Exception)
                {
                    RunOnUi(() =>
                    {
                        updateBusy = false;
                        updateText = silent ? T.Get("btn_check_upd") : T.Get("i_upd_err");
                        Invalidate();
                    });
                }
            });
        }

        // ------------------------------------------------------------------ /bench
        // ------------------------------------------------------------------ /bench

        public float SnapshotScale = 1f;

        /// <summary>Renders every page as PNG (window content only, no Windows frame) in controller view.</summary>
        public void Snapshot(string folder)
        {
            renderScale = SnapshotScale;
            Directory.CreateDirectory(folder);
            snapshotMode = true;
            sounds.Enabled = false;
            activePadKind = PadKind.None;
            int hotel=Array.FindIndex(pictures,x=>Path.GetFileName(x).Equals("HOTEL.dds",StringComparison.OrdinalIgnoreCase));
            if(hotel>=0){picture=hotel;ClearArt();}
            updateText = T.Get("i_upd_latest");
            for (int i = 0; i < pages.Count; i++)
            {
                cur = i;
                focus = 0; offset = target = 0;
                using (var bmp = new Bitmap((int)Math.Round(W * renderScale), (int)Math.Round(H * renderScale), PixelFormat.Format32bppArgb))
                {
                    bmp.SetResolution(96, 96);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        hits.Clear();
                        g.ScaleTransform(renderScale, renderScale);
                        Render(g);
                    }
                    bmp.Save(Path.Combine(folder, pages[i].Name + ".png"), ImageFormat.Png);
                }
            }
            Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                padTimer.Stop(); padTimer.Dispose();
                animTimer.Stop(); animTimer.Dispose();
                pads.Dispose();
                sounds.Dispose();
                tip.Dispose();
                ClearArt();
                if (labsLogo != null) labsLogo.Dispose();
                if (backBuffer != null) backBuffer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
