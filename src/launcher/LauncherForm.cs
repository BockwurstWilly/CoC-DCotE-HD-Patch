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
        public Action Activate;
    }

    sealed class Page
    {
        public string Title, Name;
        public Color C0, C1, C2;               // blade colour: centre, middle, rim
        public readonly List<Row> Rows = new List<Row>();
        public string Side;                    // "start" | "info" | null
        public Func<string> Note;              // small text above the footer
        public int Scroll;
    }

    /// <summary>
    /// HD launcher in the "blades" style (same building block as Martian Gothic HD): every page is a curved blade,
    /// the others are stacked as silver strips with a tab at the window edges, LB/RB slide them. Everything is drawn
    /// here (no child controls). Colours: sepia and sea green (Innsmouth, 1922), one shade per page, Info the calmest;
    /// behind the blades a pale picture from the player's own game.
    /// </summary>
    sealed class LauncherForm : Form
    {
        // Layout (unscaled, 16:9)
        const int W = 1024, H = 576, S = 36, C = 11, TB = 11, TabTop = 80, TabBot = 400;
        const int HeadH = 72, FootH = 74, RowsTop = 92, RowH = 40, RowGap = 6, SideGap = 20, SideRows = 420;
        readonly BladeCanvas canvas = new BladeCanvas
        {
            W = W, H = H, S = S, C = C, TB = TB, TabTop = TabTop, TabBot = TabBot, HeadH = HeadH, FootH = FootH,
            Logo2b = "HD EDITION  ·  v" + Version.Text,
        };

        readonly string dir;
        readonly PatchSettings s;
        readonly GameOptions options = GameOptions.Load();
        readonly GameCheck check;
        readonly Pads pads = new Pads();
        readonly MenuSounds sounds = new MenuSounds();
        readonly System.Windows.Forms.Timer padTimer = new System.Windows.Forms.Timer { Interval = 50 };
        readonly System.Windows.Forms.Timer animTimer = new System.Windows.Forms.Timer { Interval = 15 };
        readonly ToolTip tip = new ToolTip { InitialDelay = 300, ReshowDelay = 100 };
        readonly List<Page> pages = new List<Page>();
        readonly string uninstSetup;
        Image labsLogo;
        float scale = 1f;          // window DPI / 96
        float renderScale = 1f;    // scale of the surface currently drawn on (window or /snapshot bitmap)

        int cur, focus;
        float[] edgeX;
        PadKind activePadKind = PadKind.None;
        bool snapshotMode;
        string statusMessage;
        DateTime statusUntil = DateTime.MinValue;
        ushort prevButtons;
        int prevAxisY, prevAxisX;
        DateTime nextRepeat = DateTime.MinValue;

        UpdateInfo pendingUpdate;
        string updateText;
        bool updateBusy, updateChecked;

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
            if (!NoBackdrop) canvas.Backdrop = GameArt.Backdrop(dir, H);

            Text = T.Get("title");
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = BladeCanvas.BgSilver;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            scale = BladeDpi.WindowDpi(this) / 96f;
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
            edgeX = new float[pages.Count];
            for (int i = 0; i < pages.Count; i++) edgeX[i] = TargetEdge(i);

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
                scale = sc;
                DropSlideCache();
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

        Page NewPage(string key, string name, int c0, int c1, int c2)
        {
            var p = new Page { Title = T.Get(key), Name = name, C0 = BladeCanvas.Rgb(c0), C1 = BladeCanvas.Rgb(c1), C2 = BladeCanvas.Rgb(c2) };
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

            // Innsmouth, 1922, by gaslight: dark sepia and sea green in turns, one shade per page, Info the calmest
            var start = NewPage("nav_start", "start", 0x22604f, 0x0d2d26, 0x040f0c);
            start.Side = "start";
            start.Rows.Add(mode());
            start.Rows.Add(grain());
            start.Rows.Add(mouse());
            start.Rows.Add(pad());
            start.Rows.Add(subtitles());
            start.Rows.Add(intro());

            var gfx = NewPage("nav_gfx", "graphics", 0x6e4f2e, 0x352311, 0x120b05);
            gfx.Rows.Add(Choice("gfx_res", resolutions.ToArray(), () => s.Resolution, v => s.Resolution = v));
            gfx.Rows.Add(mode());
            gfx.Rows.Add(Choice("gfx_aa", new[] { P("0", T.Get("gfx_off")), P("2", "2x MSAA"), P("4", "4x MSAA"), P("8", "8x MSAA") },
                () => s.Msaa.ToString(Inv), v => s.Msaa = int.Parse(v, Inv)));
            gfx.Rows.Add(Choice("gfx_af", new[] { P("0", T.Get("gfx_af_off")), P("4", T.Get("gfx_af_x", 4)), P("8", T.Get("gfx_af_x", 8)), P("16", T.Get("gfx_af_x", 16)) },
                () => s.Anisotropy <= 1 ? "0" : s.Anisotropy.ToString(Inv), v => s.Anisotropy = int.Parse(v, Inv)));
            gfx.Rows.Add(Toggle("gfx_vsync", () => s.VSync, v => s.VSync = v));
            gfx.Rows.Add(Toggle("gfx_stretch", () => s.StretchFullscreenImages, v => s.StretchFullscreenImages = v));
            gfx.Rows.Add(grain());

            var audio = NewPage("nav_audio", "sound", 0x2b575b, 0x12282b, 0x050d0e);
            var spk = Speakers.Config();
            audio.Rows.Add(Info(T.Get("au_windows"), spk == null ? T.Get("spk_unknown") : T.Get(spk)));
            audio.Rows.Add(Act("au_open_row", () => T.Get("act_open"), () => { try { Process.Start("control.exe", "mmsys.cpl"); } catch (Exception) { } }));
            audio.Rows.Add(subtitles());

            var kb = NewPage("nav_mouse", "mouse", 0x634428, 0x2e1e10, 0x100a05);
            kb.Rows.Add(mouse());
            kb.Rows.Add(Number("mo_sens", 0.1, 10, 0.1, () => s.Sens, v => s.Sens = v,
                () => s.ModernMouse ? s.Sens.ToString("0.0", Inv) : T.Get("mo_sens_off")));
            if (options.Loaded)
            {
                kb.Rows.Add(Toggle("mo_invert", () => options.InvertMouse, v => options.InvertMouse = v));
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

            var ctl = NewPage("nav_pad", "controller", 0x305c3d, 0x152b1b, 0x060e08);
            ctl.Rows.Add(pad());
            ctl.Rows.Add(Number("pad_look", 60, 400, 20, () => s.PadLook, v => s.PadLook = v, () => s.PadLook.ToString("0", Inv) + " °/s"));
            ctl.Rows.Add(Toggle("pad_invert", () => s.PadInvert, v => s.PadInvert = v));
            ctl.Rows.Add(Choice("c_glyphs", new[] { P("auto", T.Get("c_glyphs_auto")), P("xbox", "Xbox"), P("ps", "PlayStation") },
                () => s.Glyphs, v => s.Glyphs = v));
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

            var game = NewPage("nav_game", "game", 0x214e57, 0x0e2428, 0x040b0d);
            game.Rows.Add(Choice("ga_lang", new[] { P("English", "English"), P("Deutsch", "Deutsch"), P("Francais", "Français") },
                () => s.Language, v => s.Language = v));
            game.Rows.Add(intro());
            game.Rows.Add(subtitles());
            game.Rows.Add(Act("ga_saves_row", () => T.Get("act_open"), () =>
            {
                var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"Bethesda\Call of Cthulhu");
                if (Directory.Exists(d)) Process.Start("explorer.exe", "\"" + d + "\"");
            }));

            var info = NewPage("nav_info", "info", 0x363b3b, 0x1b1e1e, 0x0a0b0b);
            info.Side = "info";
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
                    Process.Start(new ProcessStartInfo(uninstSetup, "/uninstall") { WorkingDirectory = dir });
                    Close();
                }));
            info.Note = () =>
                T.Get("info_game", check.Version + (check.LargeAddressAware ? "  ·  Large Address Aware" : "")) + "  ·  " +
                (check.Ok ? (check.Tested ? T.Get("info_tested") : T.Get("info_untested")) : T.Get("info_problems") + " " + string.Join(" | ", check.Problems)) +
                "\n" + T.Get("i_patch", Version.Text) + "\n" + T.Get("i_thirdparty");
        }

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
            if (!Game.IsRunning()) Save(false);
            try { T.SaveLanguage(dir, lang); } catch (Exception) { }
            Application.Restart();
        }

        // ------------------------------------------------------------------ blade layout

        float TargetEdge(int i)
        {
            int n = pages.Count;
            return i == cur ? cur * S - 3 : i > cur ? W - (n - i) * S : (i + 1) * S;
        }

        // ------------------------------------------------------------------ painting

        protected override void OnPaint(PaintEventArgs e)
        {
            hits.Clear();
            renderScale = scale;
            BladeDpi.Paint(e, this, scale, ref backBuffer, Render);
        }

        Bitmap backBuffer;

        void Render(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (var bg = new SolidBrush(BladeCanvas.BgSilver)) g.FillRectangle(bg, 0, 0, W, H);

            DrawActive(g);
            for (int i = cur - 1; i >= 0; i--) DrawStrip(g, i, true);
            for (int i = cur + 1; i < pages.Count; i++) DrawStrip(g, i, false);
        }

        void DrawStrip(Graphics g, int i, bool left)
        {
            float edge = left ? (i + 1) * S : edgeX[i];
            int idx = i;
            RectangleF r;
            if (sliding && !snapshotMode && !slideCacheOff) r = DrawStripCached(g, i, left, edge);
            else r = canvas.DrawStrip(g, pages[i].Title, left, edge, i);
            hits.Add(new Hit { R = r, OnClick = () => SelectPage(idx) });
        }

        // While sliding the strips are drawn from prepared pictures too: a strip only shifts sideways with its edge, so one
        // picture of its visible band per strip and side is enough (gradients and rotated text cost ~7 ms per frame at 200 %).
        readonly Dictionary<int, Bitmap> stripCache = new Dictionary<int, Bitmap>();
        float stripScale;

        /// <summary>Quiet time: prepare one missing strip picture (all strips, both sides), so no slide starts with a hitch.</summary>
        void PrepareOneStrip()
        {
            for (int i = 0; i < pages.Count; i++)
                foreach (var left in new[] { true, false })
                    if (!stripCache.ContainsKey(i * 2 + (left ? 1 : 0))) { StripPicture(i, left); return; }
        }

        RectangleF DrawStripCached(Graphics g, int i, bool left, float edge)
        {
            float m = C + TB + 6;
            float e0 = left ? S + m : m;   // the edge inside the picture; the band starts at 0
            var bmp = StripPicture(i, left);
            int pw = bmp.Width, ph = bmp.Height;
            // whole device pixels, so the strip stays sharp while it moves
            float x = (float)Math.Round((edge - e0) * renderScale) / renderScale;
            var st = g.Save();
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.CompositingQuality = CompositingQuality.HighSpeed;
            g.DrawImage(bmp, new RectangleF(x, 0, pw / renderScale, H), new RectangleF(0, 0, pw, ph), GraphicsUnit.Pixel);
            g.Restore(st);
            return left ? new RectangleF(i * S, 0, S + TB, H) : new RectangleF(edge - TB, 0, S + TB, H);
        }

        Bitmap StripPicture(int i, bool left)
        {
            float m = C + TB + 6, bandW = S + 2 * m;
            float e0 = left ? S + m : m;
            int pw = (int)Math.Ceiling(bandW * renderScale), ph = (int)Math.Round(H * renderScale);
            if (stripScale != renderScale) { DropStripCache(); stripScale = renderScale; }
            int key = i * 2 + (left ? 1 : 0);
            Bitmap bmp;
            if (!stripCache.TryGetValue(key, out bmp))
            {
                bmp = new Bitmap(pw, ph, PixelFormat.Format32bppPArgb);
                bmp.SetResolution(96, 96);
                using (var sg = Graphics.FromImage(bmp))
                {
                    sg.SmoothingMode = SmoothingMode.AntiAlias;
                    sg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    sg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    sg.ScaleTransform(renderScale, renderScale);
                    canvas.DrawStrip(sg, pages[i].Title, left, e0, i);
                }
                stripCache[key] = bmp;
            }
            return bmp;
        }

        void DropStripCache()
        {
            foreach (var b in stripCache.Values) b.Dispose();
            stripCache.Clear();
        }

        // While a blade slides its content does not change, it only moves: it is drawn once into this bitmap (at its
        // final place, real pixel size) and then just shifted. A full render at 200 % takes ~80 ms - far more than the
        // 15 ms animation step, which made the sliding stutter. After the slide the blade is drawn normally again.
        // The neighbours' pictures are prepared ahead in idle time, so the first frame of a slide has no hitch either.
        bool sliding;
        bool slideCacheOff;   // /bench only: measure the old full render per frame
        readonly Dictionary<int, Bitmap> slideCache = new Dictionary<int, Bitmap>();
        float slideScale;
        DateTime lastChange = DateTime.UtcNow;

        /// <summary>Something on the pages changed (value, focus, status, controller): prepared pictures are outdated.</summary>
        void DropSlideCache()
        {
            lastChange = DateTime.UtcNow;
            foreach (var b in slideCache.Values) b.Dispose();
            slideCache.Clear();
        }

        /// <summary>Draws page i (focus on its first row, as after LB/RB) at its final place into a bitmap at real pixel size.</summary>
        Bitmap BuildSlideCache(int i)
        {
            int pw = (int)Math.Round(W * renderScale), ph = (int)Math.Round(H * renderScale);
            int keepCur = cur, keepFocus = focus;
            var keepHits = new List<Hit>(hits);
            var bmp = new Bitmap(pw, ph, PixelFormat.Format32bppPArgb);
            bmp.SetResolution(96, 96);
            try
            {
                cur = i;
                if (i != keepCur) focus = 0;
                using (var cg = Graphics.FromImage(bmp))
                {
                    cg.SmoothingMode = SmoothingMode.AntiAlias;
                    cg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    cg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    cg.ScaleTransform(renderScale, renderScale);
                    DrawActiveAt(cg, TargetEdge(i));
                }
            }
            finally
            {
                cur = keepCur;
                focus = keepFocus;
                hits.Clear();
                hits.AddRange(keepHits);
            }
            return bmp;
        }

        /// <summary>Quiet time (0.4 s without changes): prepare the pictures of the pages next to the current one.</summary>
        void PrepareNeighbours()
        {
            if (sliding || snapshotMode || IsDisposed || !Visible || Opacity == 0 || Form.ActiveForm != this || capturing != null) return;
            if ((DateTime.UtcNow - lastChange).TotalMilliseconds < 400) return;
            if (slideScale != scale) { DropSlideCache(); slideScale = scale; }
            float keep = renderScale;
            renderScale = scale;
            foreach (var i in new[] { cur + 1, cur - 1 })
            {
                if (i < 0 || i >= pages.Count || slideCache.ContainsKey(i)) continue;
                slideCache[i] = BuildSlideCache(i);
                renderScale = keep;
                return;   // one per call, the window stays responsive
            }
            PrepareOneStrip();
            renderScale = keep;
        }

        void DrawActive(Graphics g)
        {
            float target = TargetEdge(cur);
            if (sliding && !snapshotMode && !slideCacheOff && edgeX[cur] >= target)
            {
                int pw = (int)Math.Round(W * renderScale), ph = (int)Math.Round(H * renderScale);
                if (slideScale != renderScale) { DropSlideCache(); slideScale = renderScale; }
                Bitmap cache;
                if (!slideCache.TryGetValue(cur, out cache) || cache.Width != pw || cache.Height != ph)
                    slideCache[cur] = cache = BuildSlideCache(cur);
                // whole device pixels, so the picture stays sharp while it moves. No clip path needed: the picture already
                // has the blade's shape (transparent outside), shifted by dx it matches the shape at the current edge.
                float dx = (float)Math.Round((edgeX[cur] - target) * renderScale) / renderScale;
                var st = g.Save();
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.CompositingQuality = CompositingQuality.HighSpeed;
                // only the blade's part of the picture (left of it everything is transparent)
                int sx = Math.Max(0, (int)Math.Floor((target - C - TB - 2) * renderScale));
                float lx = sx / renderScale;
                g.DrawImage(cache, new RectangleF(lx + dx, 0, W - lx, H), new RectangleF(sx, 0, pw - sx, ph), GraphicsUnit.Pixel);
                g.Restore(st);
                return;
            }
            DrawActiveAt(g, edgeX[cur]);
        }

        void DrawActiveAt(Graphics g, float edge)
        {
            var p = pages[cur];
            using (var shape = canvas.RightShape(edge))
            {
                var saved = g.Save();
                g.SetClip(shape);
                canvas.BackdropRight = W - (pages.Count - 1 - cur) * S + 4;
                canvas.FillBlade(g, edge, p.C0, p.C1, p.C2, 340, 620, 420);

                float cl = edge + 3 + TB + 28;
                float cw = (W - (pages.Count - 1 - cur) * S - TB - 26) - (cur * S + TB + 28);
                bool status = !string.IsNullOrEmpty(statusMessage);
                var hints = new List<BladeHint>
                {
                    new BladeHint { Glyphs = new[] { "lb", "rb" }, Text = T.Get("pad_page"), Act = () => SelectPage(cur < pages.Count - 1 ? cur + 1 : 0) },
                    new BladeHint { Glyphs = new[] { "y" }, Text = T.Get("pad_apply"), Act = SaveAndApply },
                    new BladeHint { Glyphs = new[] { "b" }, Text = T.Get("pad_close"), Act = CloseWithSound },
                    new BladeHint { Glyphs = new[] { "a" }, Text = T.Get("pad_select"), Act = () => ActivateFocused() },
                };
                canvas.DrawHeadAndFoot(g, edge, cl, cw, p.Title, status ? statusMessage : T.Get("motto"), status, hints, GlyphKind(),
                    (r, act) => hits.Add(new Hit { R = r, OnClick = act }));
                DrawRows(g, p, cl, cw);
                if (p.Side == "start") DrawStartSide(g, cl + SideRows + SideGap, cl + cw);
                if (p.Side == "info") DrawInfoSide(g, cl + SideRows + SideGap, cl + cw);
                g.Restore(saved);
            }
        }

        void DrawRows(Graphics g, Page p, float cl, float cw)
        {
            float listW = p.Side != null ? SideRows : cw;
            float limit = H - FootH - 12;
            if (p.Side == "start") limit = H - 84 - 16 - 12;
            float noteTop = NoteTop(g, p, cw);
            if (noteTop > 0) limit = Math.Min(limit, noteTop - 12);
            float avail = limit - RowsTop;
            int n = p.Rows.Count;
            float total = n * (RowH + RowGap) - RowGap;
            bool scroll = total > avail;
            if (!scroll) p.Scroll = 0;
            float rowW = scroll ? listW - 12 : listW;

            wheelPage = null;
            if (!scroll)
            {
                for (int i = 0; i < n; i++)
                {
                    var r = new RectangleF(cl, RowsTop + i * (RowH + RowGap), rowW, RowH);
                    var pill = DrawRow(g, p, i, r);
                    AddRowHits(p, i, r, pill);
                }
            }
            else
            {
                const int M = 26;
                float fTop = focus * (RowH + RowGap), fBot = fTop + RowH;
                if (fTop - M < p.Scroll) p.Scroll = (int)Math.Max(0, fTop - M);
                if (fBot + M > p.Scroll + avail) p.Scroll = (int)(fBot + M - avail);
                p.Scroll = (int)Math.Max(0, Math.Min(total - avail, p.Scroll));

                int pad = 4;
                var pills = new RectangleF[n];
                float rs = renderScale;
                float bw = rowW + pad * 2, bh = avail + pad * 2;
                using (var bmp = new Bitmap((int)Math.Ceiling(bw * rs), (int)Math.Ceiling(bh * rs), PixelFormat.Format32bppPArgb))
                {
                    bmp.SetResolution(96, 96);
                    using (var bg = Graphics.FromImage(bmp))
                    {
                        bg.SmoothingMode = SmoothingMode.AntiAlias;
                        bg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                        bg.ScaleTransform(rs, rs);
                        bg.TranslateTransform(pad, pad - p.Scroll);
                        for (int i = 0; i < n; i++)
                            pills[i] = DrawRow(bg, p, i, new RectangleF(0, i * (RowH + RowGap), rowW, RowH));
                    }
                    BladeCanvas.FadeEdges(bmp, rs, pad, p.Scroll > 1, p.Scroll + avail < total - 1);
                    g.DrawImage(bmp, new RectangleF(cl - pad, RowsTop - pad, bw, bh));
                }
                for (int i = 0; i < n; i++)
                {
                    float y = RowsTop + i * (RowH + RowGap) - p.Scroll;
                    float top = Math.Max(RowsTop, y), bot = Math.Min(y + RowH, RowsTop + avail);
                    if (bot - top < 4) continue;
                    var pill = pills[i];
                    pill.Offset(cl, RowsTop - p.Scroll);
                    AddRowHits(p, i, new RectangleF(cl, top, rowW, bot - top), pill);
                }
                float tx = cl + listW - 6;
                using (var track = new SolidBrush(Color.FromArgb(46, 0, 0, 0)))
                using (var thumb = new SolidBrush(Color.FromArgb(115, 255, 255, 255)))
                {
                    BladeCanvas.FillRound(g, track, new RectangleF(tx, RowsTop, 6, avail), 3);
                    float th = Math.Max(30, avail * avail / total);
                    float ty = RowsTop + (avail - th) * p.Scroll / (total - avail);
                    BladeCanvas.FillRound(g, thumb, new RectangleF(tx, ty, 6, th), 3);
                }
                wheelPage = p;
            }

            if (noteTop > 0)
            {
                using (var line = new Pen(Color.FromArgb(41, 255, 255, 255)))
                    g.DrawLine(line, cl, noteTop, cl + cw, noteTop);
                var nf = Theme.Display(9f, FontStyle.Regular);
                using (var nb = new SolidBrush(Color.FromArgb(200, 255, 255, 255)))
                    g.DrawString(p.Note(), nf, nb, new RectangleF(cl, noteTop + 7, cw, H - FootH - noteTop));
            }

            if (p.Side == "start") DrawStatusLine(g, cl, cw);
        }

        Page wheelPage;

        float NoteTop(Graphics g, Page p, float cw)
        {
            if (p.Note == null) return 0;
            var text = p.Note();
            if (string.IsNullOrEmpty(text)) return 0;
            var sz = g.MeasureString(text, Theme.Display(9f, FontStyle.Regular), (int)cw);
            return H - FootH - 14 - sz.Height - 8;
        }

        RectangleF DrawRow(Graphics g, Page p, int i, RectangleF r)
        {
            var row = p.Rows[i];
            return BladeCanvas.DrawRow(g, r, row.Label, row.Value != null ? row.Value() : "", row.Kind,
                row.Kind == RowKind.Toggle && row.IsOn(), i == focus);
        }

        void AddRowHits(Page p, int i, RectangleF r, RectangleF pill)
        {
            int idx = i;
            var row = p.Rows[idx];
            hits.Add(new Hit
            {
                R = r,
                Hand = row.Kind != RowKind.Info,
                OnPoint = ev =>
                {
                    if (focus != idx) { focus = idx; sounds.Play("move"); }
                    float px = ev.X / scale, py = ev.Y / scale;
                    bool stepper = row.Kind == RowKind.Choice || row.Kind == RowKind.Number;
                    if (stepper && pill.Contains(px, py) && px < pill.Left + pill.Width / 2) ChangeFocused(-1);
                    else if (row.Kind != RowKind.Info) ActivateFocused();
                    Invalidate();
                },
            });
        }

        /// <summary>Quiet line above the footer: game found (path shortened in the middle, tooltip) · controller · version.</summary>
        void DrawStatusLine(Graphics g, float cl, float cw)
        {
            var f = Theme.Display(9f, FontStyle.Regular);
            float y = H - 84 - 16;
            var dim = Color.FromArgb(168, 255, 255, 255);
            var dot = Color.FromArgb(204, 140, 210, 110);
            var off = Color.FromArgb(120, 255, 255, 255);
            var bad = Color.FromArgb(230, 255, 120, 100);

            string padText = activePadKind == PadKind.Xbox ? T.Get("c_xbox") : activePadKind == PadKind.PlayStation ? T.Get("c_ps") : T.Get("c_none");
            string ver = pendingUpdate != null ? T.Format("i_upd_avail", pendingUpdate.Version)
                : updateChecked ? T.Get("st_latest") : T.Get("i_upd_idle");
            string warning = Warning();
            string found = warning ?? T.Get("st_found");

            float wFound = g.MeasureString(found + " ", f).Width;
            float wPad = 13 + g.MeasureString(padText, f).Width;
            float wVer = 13 + g.MeasureString(ver, f).Width;
            float gap = 22;
            float pathW = cw - (13 + wFound) - wPad - wVer - gap * 2;

            float x = cl;
            BladeCanvas.DrawDot(g, x, y, warning != null ? bad : dot);
            using (var b = new SolidBrush(dim)) g.DrawString(found, f, b, x + 13, y);
            x += 13 + wFound;
            if (warning == null)
            {
                var flags = TextFormatFlags.PathEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
                var pathSize = TextRenderer.MeasureText(g, dir, f, new Size(4000, 30), flags);
                float pw = Math.Min(pathW, pathSize.Width / (g.DpiX / 96f) + 2);
                var rect = new RectangleF(x, y, Math.Max(20, pw), 18);
                using (var pb = new SolidBrush(Color.FromArgb(115, 255, 255, 255)))
                using (var fmt = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisPath })
                    g.DrawString(dir, f, pb, rect, fmt);
                hits.Add(new Hit { R = rect, Hand = false, Tip = T.Get("st_folder") + " " + dir });
                x += rect.Width + gap;
            }
            else x += gap - 8;

            BladeCanvas.DrawDot(g, x, y, activePadKind == PadKind.None ? off : dot);
            using (var b = new SolidBrush(dim)) g.DrawString(padText, f, b, x + 13, y);
            x += wPad + gap;
            BladeCanvas.DrawDot(g, x, y, pendingUpdate != null ? Color.FromArgb(220, BladeCanvas.Accent) : dot);
            using (var b = new SolidBrush(dim)) g.DrawString(ver, f, b, x + 13, y);
            if (pendingUpdate != null)
                hits.Add(new Hit { R = new RectangleF(x, y - 2, wVer, 20), OnClick = () => SelectPage(pages.Count - 1) });
        }

        /// <summary>A problem with the installation, shown instead of "Game found"; null if all is well.</summary>
        string Warning()
        {
            if (!check.Ok) return T.Get("st_problem");
            if (!File.Exists(Path.Combine(dir, @"Engine\dinput8.dll")) || !File.Exists(Path.Combine(dir, @"Engine\scripts\CoCHD.asi")))
                return T.Get("st_notinstalled");
            return null;
        }

        void DrawStartSide(Graphics g, float x, float right)
        {
            var r = new RectangleF(x, RowsTop, right - x, 52);
            BladeCanvas.DrawBigButton(g, r, "start", T.Get("btn_play"), GlyphKind());
            hits.Add(new Hit { R = r, OnClick = PlayNow });
        }

        void DrawInfoSide(Graphics g, float x, float right)
        {
            var r = new RectangleF(x, RowsTop, right - x, 66);
            BladeCanvas.DrawGlass(g, r, 10);
            var logo = new RectangleF(r.Left + 9, r.Top + 9, 48, 48);
            if (labsLogo != null)
            {
                using (var clip = new GraphicsPath())
                {
                    clip.AddEllipse(logo);
                    var st = g.Save();
                    g.SetClip(clip, CombineMode.Intersect);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(labsLogo, logo);
                    g.Restore(st);
                }
            }
            var tr = new RectangleF(logo.Right + 8, r.Top + 13, r.Right - logo.Right - 16, 20);
            using (var fmt = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter })
            {
                using (var b = new SolidBrush(Color.White)) g.DrawString("BockwurstWilly Labs", Theme.Display(10.5f, FontStyle.Regular), b, tr, fmt);
                using (var b = new SolidBrush(BladeCanvas.Rgb(0xe8d9bc))) g.DrawString("bockwurstwilly.github.io", Theme.Display(9f, FontStyle.Regular), b,
                    new RectangleF(tr.X, tr.Y + 21, tr.Width, 18), fmt);
            }
            hits.Add(new Hit { R = r, OnClick = () => Updater.OpenPage("https://bockwurstwilly.github.io/"), Tip = "https://bockwurstwilly.github.io/" });
        }

        // ------------------------------------------------------------------ navigation

        void SelectPage(int idx)
        {
            idx = Math.Max(0, Math.Min(pages.Count - 1, idx));
            if (idx == cur) return;
            CancelCapture();
            int old = cur;
            Bitmap leaving;
            if (slideCache.TryGetValue(old, out leaving)) { leaving.Dispose(); slideCache.Remove(old); }   // its focus row is reset
            cur = idx;
            focus = 0;
            for (int i = 0; i < pages.Count; i++)
            {
                if (i < cur) edgeX[i] = TargetEdge(i);
                else if (i == cur && old > cur) edgeX[i] = TargetEdge(i);
            }
            sounds.Play("page");
            lastChange = DateTime.UtcNow;
            if (snapshotMode) { for (int i = 0; i < pages.Count; i++) edgeX[i] = TargetEdge(i); }
            else { sliding = true; animTimer.Start(); }
            Invalidate();
        }

        void OnAnimTick(object sender, EventArgs e)
        {
            bool moving = false;
            for (int i = 0; i < pages.Count; i++)
            {
                float t = TargetEdge(i);
                float d = t - edgeX[i];
                if (Math.Abs(d) < 0.6f) edgeX[i] = t;
                else { edgeX[i] += d * 0.3f; moving = true; }
            }
            if (!moving) { animTimer.Stop(); sliding = false; }
            Invalidate();
        }

        void MoveFocus(int d)
        {
            if (capturing != null) return;
            int n = pages[cur].Rows.Count;
            if (n == 0) return;
            int nf = Math.Max(0, Math.Min(n - 1, focus + d));
            if (nf != focus) { focus = nf; sounds.Play("move"); Invalidate(); }
        }

        void ChangeFocused(int d)
        {
            if (capturing != null) return;
            DropSlideCache();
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
            DropSlideCache();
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
            DropSlideCache();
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
            lastChange = DateTime.UtcNow;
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
            switch (keyData)
            {
                case Keys.Up: MoveFocus(-1); return true;
                case Keys.Down: MoveFocus(+1); return true;
                case Keys.Left: ChangeFocused(-1); return true;
                case Keys.Right: ChangeFocused(+1); return true;
                case Keys.Enter:
                case Keys.Space: ActivateFocused(); return true;
                case Keys.PageUp:
                case Keys.Q: SelectPage(cur - 1); return true;
                case Keys.PageDown:
                case Keys.E: SelectPage(cur + 1); return true;
                case Keys.Escape: CloseWithSound(); return true;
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
            if (h == null) return;
            if (h.OnPoint != null) h.OnPoint(e);
            else if (h.OnClick != null) h.OnClick();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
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
            if (capturing != null) { FinishCapture(GameKey.Button(e.Delta > 0 ? GameKey.WheelUp : GameKey.WheelDown)); return; }
            if (wheelPage == null || wheelPage != pages[cur]) return;
            MoveFocus(e.Delta > 0 ? -1 : 1);
        }

        // ------------------------------------------------------------------ controller

        void OnPadTick(object sender, EventArgs e)
        {
            DelTick();
            if (statusMessage != null && DateTime.UtcNow >= statusUntil)
            {
                statusMessage = null;
                DropSlideCache();
                Invalidate();
            }

            var st = pads.Poll();
            if (pads.Kind != activePadKind)
            {
                activePadKind = pads.Kind;
                DropSlideCache();
                Invalidate();
            }
            if (Form.ActiveForm != this)
            {
                prevButtons = st.Buttons;
                return;
            }

            ushort pressed = (ushort)(st.Buttons & ~prevButtons);
            prevButtons = st.Buttons;
            if (capturing != null)
            {
                // a key binding wants a keyboard key or mouse button; B on the pad cancels
                if ((pressed & Pads.B) != 0) CancelCapture();
                return;
            }

            int ay = st.Has(Pads.DPadUp) || st.LY > 16000 ? -1 : (st.Has(Pads.DPadDown) || st.LY < -16000 ? 1 : 0);
            int ax = st.Has(Pads.DPadLeft) || st.LX < -16000 ? -1 : (st.Has(Pads.DPadRight) || st.LX > 16000 ? 1 : 0);
            bool moveY = (ay != 0 && ay != prevAxisY) || (ay != 0 && DateTime.UtcNow >= nextRepeat);
            bool moveX = (ax != 0 && ax != prevAxisX) || (ax != 0 && DateTime.UtcNow >= nextRepeat);
            if (ay != prevAxisY || ax != prevAxisX) nextRepeat = DateTime.UtcNow.AddMilliseconds(400);
            else if (moveY || moveX) nextRepeat = DateTime.UtcNow.AddMilliseconds(110);
            prevAxisY = ay;
            prevAxisX = ax;

            if ((pressed & Pads.LB) != 0) SelectPage(cur - 1);
            if ((pressed & Pads.RB) != 0) SelectPage(cur + 1);
            if ((pressed & Pads.Y) != 0) SaveAndApply();
            if ((pressed & Pads.B) != 0) { CloseWithSound(); return; }
            if ((pressed & Pads.Start) != 0) { PlayNow(); return; }
            if (moveY) MoveFocus(ay);
            if (moveX) ChangeFocused(ax);
            if ((pressed & Pads.A) != 0) ActivateFocused();
            if (pressed != 0 || moveX || moveY) lastChange = DateTime.UtcNow;
            PrepareNeighbours();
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
            DropSlideCache();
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
                if (Opacity > 0) { sounds.Play("play"); Thread.Sleep(350); }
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
                if (MessageBox.Show(this, T.Format("upd_confirm", pendingUpdate.Version), Text,
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
                var info = pendingUpdate;
                updateBusy = true;
                DropSlideCache();
                updateText = T.Get("i_upd_downloading");
                Invalidate();
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        var setup = Updater.Download(info);
                        RunOnUi(() =>
                        {
                            Updater.StartSetup(setup, dir, T.Language);
                            Close();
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
                return;
            }
            CheckUpdatesAsync(false);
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
            DropSlideCache();
            updateText = T.Get("i_upd_checking");
            Invalidate();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var info = Updater.Check();
                    RunOnUi(() =>
                    {
                        DropSlideCache();
                        updateBusy = false;
                        updateChecked = true;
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
                        DropSlideCache();
                        updateBusy = false;
                        updateText = silent ? T.Get("btn_check_upd") : T.Get("i_upd_err");
                        Invalidate();
                    });
                }
            });
        }

        // ------------------------------------------------------------------ /bench

        /// <summary>
        /// Test switch: slides through every page like LB/RB and back, renders each animation frame off screen at the
        /// given scale (as the window would) and returns the time per frame. The window timer runs every 15 ms.
        /// </summary>
        public string Bench(float sc, bool cached)
        {
            renderScale = sc;
            sounds.Enabled = false;
            padTimer.Stop();
            slideCacheOff = !cached;
            DropSlideCache();
            var times = new List<double>();
            var sw = new Stopwatch();
            int start = cur;
            using (var bmp = new Bitmap((int)Math.Round(W * sc), (int)Math.Round(H * sc), PixelFormat.Format32bppPArgb))
            {
                bmp.SetResolution(96, 96);
                var order = Enumerable.Range(1, pages.Count - 1).Concat(Enumerable.Range(0, pages.Count - 1).Reverse()).ToList();
                foreach (var target in order)
                {
                    int old = cur;
                    if (cached)
                    {
                        // what the quiet-time handler does while the user looks at a page (not timed)
                        if (slideScale != renderScale) { DropSlideCache(); slideScale = renderScale; }
                        foreach (var i in new[] { old + 1, old - 1 })
                            if (i >= 0 && i < pages.Count && !slideCache.ContainsKey(i)) slideCache[i] = BuildSlideCache(i);
                        for (int k = 0; k < pages.Count * 2; k++) PrepareOneStrip();
                    }
                    Bitmap leaving;
                    if (slideCache.TryGetValue(old, out leaving)) { leaving.Dispose(); slideCache.Remove(old); }
                    cur = target;
                    focus = 0;
                    for (int i = 0; i < pages.Count; i++)
                        if (i < cur || (i == cur && old > cur)) edgeX[i] = TargetEdge(i);
                    sliding = true;
                    for (int frame = 0; frame < 60; frame++)
                    {
                        bool moving = false;
                        for (int i = 0; i < pages.Count; i++)
                        {
                            float d = TargetEdge(i) - edgeX[i];
                            if (Math.Abs(d) < 0.6f) edgeX[i] = TargetEdge(i); else { edgeX[i] += d * 0.3f; moving = true; }
                        }
                        sw.Restart();
                        using (var g = Graphics.FromImage(bmp))
                        {
                            hits.Clear();
                            g.ScaleTransform(sc, sc);
                            Render(g);
                        }
                        sw.Stop();
                        times.Add(sw.Elapsed.TotalMilliseconds);
                        if (!moving) { sliding = false; break; }
                    }
                }
            }
            slideCacheOff = false;
            DropSlideCache();
            cur = start;
            times.Sort();
            return string.Format(CultureInfo.InvariantCulture,
                "scale {0}, {1}: {2} frames, median {3:0.0} ms, 90 % {4:0.0} ms, max {5:0.0} ms (timer 15 ms)",
                sc, cached ? "prepared pictures" : "full render", times.Count, times[times.Count / 2], times[times.Count * 9 / 10], times[times.Count - 1]);
        }

        // ------------------------------------------------------------------ /snapshot

        /// <summary>Scale for /snapshot (1 = 100 %, 2 = 200 %); set by /scale=.</summary>
        public float SnapshotScale = 1f;

        /// <summary>Renders every page as PNG (window content only, no Windows frame) in controller view.</summary>
        public void Snapshot(string folder)
        {
            renderScale = SnapshotScale;
            Directory.CreateDirectory(folder);
            snapshotMode = true;
            sounds.Enabled = false;
            activePadKind = PadKind.Xbox;
            updateChecked = true;
            updateText = T.Get("i_upd_latest");
            for (int i = 0; i < pages.Count; i++)
            {
                cur = i;
                for (int k = 0; k < pages.Count; k++) edgeX[k] = TargetEdge(k);
                focus = pages[i].Rows.Count > 1 ? 1 : 0;
                pages[i].Scroll = 0;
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
                if (labsLogo != null) labsLogo.Dispose();
                if (backBuffer != null) backBuffer.Dispose();
                if (canvas.Backdrop != null) canvas.Backdrop.Dispose();
                canvas.DropPreparedBackdrop();
                DropSlideCache();
                DropStripCache();
            }
            base.Dispose(disposing);
        }
    }
}
