using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CoCHD
{
    partial class LauncherForm : Form
    {
        readonly string dir;
        readonly PatchSettings s;
        readonly GameCheck check;
        Bitmap banner;

        readonly GlassPanel content = new GlassPanel();
        readonly List<RetroButton> navButtons = new List<RetroButton>();
        readonly List<Control> pages = new List<Control>();
        readonly Label status = Theme.Label("", Theme.Small, Theme.TextDim);
        readonly Timer statusTimer = new Timer { Interval = 4000 };
        readonly Panel bottom = new Panel();
        readonly Panel padHints = new Panel();
        readonly List<GlyphIcon> glyphs = new List<GlyphIcon>();
        readonly Pads pads = new Pads();
        readonly Timer padTimer = new Timer { Interval = 50 };
        PadState lastPad;
        int page;
        bool snapshot;

        // graphics
        RetroCombo cbResolution, cbMode, cbMsaa, cbAniso;
        TextBox tbResolution;
        Label lblResolution;
        const string CustomRes = "custom";
        CheckBox chkVSync, chkStretch, chkGrain;
        // sound
        CheckBox chkSubtitles;
        // mouse & keyboard
        readonly GameOptions options = GameOptions.Load();
        CheckBox chkModernMouse, chkInvert;
        RetroSlider slSens;
        Label lblSens;
        DataGridView grid;
        // controller
        CheckBox chkPad, chkPadInvert;
        RetroSlider slPadLook;
        Label lblPadLook, lblPadStatus;
        // game
        RetroCombo cbLanguage;
        CheckBox chkSkipIntro, chkSaveTime;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public LauncherForm(string dir)
        {
            this.dir = dir;
            check = Game.Check(dir);
            s = PatchSettings.Load(dir);
            banner = Banner.Load(dir);

            Text = "Call of Cthulhu: Dark Corners of the Earth - HD Launcher";
            // own gel title bar: no Windows frame (minimize / close / move are handled below)
            FormBorderStyle = FormBorderStyle.None;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            Font = Theme.Body;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(W, H);
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Path.Combine(dir, Game.Exe)); } catch (Exception) { }

            BuildLayout();
            LoadValues();
            ShowPage(0);
            UpdateStatus();
            Theme.ScaleToDpi(this);
            padTimer.Tick += (o, e) => PollPad();
            padTimer.Start();
        }

        // ---- window frame ------------------------------------------------------------------------

        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.Style |= 0x00020000 | 0x00080000;    // WS_MINIMIZEBOX | WS_SYSMENU: taskbar click minimizes, Alt+Space menu
                cp.ClassStyle |= 0x00020000;            // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                // Windows 11: rounded corners and a brass hairline around the borderless window (ignored elsewhere)
                int round = 2;
                DwmSetWindowAttribute(Handle, 33, ref round, 4);
                int brass = 0x58 << 16 | 0x96 << 8 | 0xBA;    // COLORREF 0x00BBGGRR
                DwmSetWindowAttribute(Handle, 34, ref brass, 4);
            }
            catch (Exception) { }
        }

        void DragWindow(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
                return;
            ReleaseCapture();
            SendMessage(Handle, 0xA1 /* WM_NCLBUTTONDOWN */, (IntPtr)2 /* HTCAPTION */, IntPtr.Zero);
        }

        // ---- layout ------------------------------------------------------------------------------

        const int W = 880, H = 752, TitleH = 28, BannerH = 150, BottomH = 68;
        const int NavX = 12, NavW = 176, GlassY = 12;
        const int RowX = 12, RowH = 36, ValueX = 236, FieldW = 300;
        int RowW { get { return content.Width - 2 * RowX; } }

        void BuildLayout()
        {
            var title = new Panel { Bounds = new Rectangle(0, 0, W, TitleH) };
            title.Paint += PaintTitle;
            title.MouseDown += DragWindow;
            Controls.Add(title);
            var close = new TitleDot { Colors = Theme.GelRed, Symbol = "x", Bounds = new Rectangle(W - 30, 5, 18, 18) };
            close.Click += (o, e) => Close();
            var min = new TitleDot { Colors = Theme.GelYellow, Symbol = "-", Bounds = new Rectangle(W - 54, 5, 18, 18) };
            min.Click += (o, e) => WindowState = FormWindowState.Minimized;
            title.Controls.AddRange(new Control[] { close, min });

            var head = new Panel { Bounds = new Rectangle(0, TitleH, W, BannerH) };
            head.Paint += PaintBanner;
            head.MouseDown += DragWindow;
            Controls.Add(head);

            int mainY = TitleH + BannerH, mainH = H - mainY - BottomH;
            var main = new DoubleBufferedPanel { Bounds = new Rectangle(0, mainY, W, mainH) };
            main.Paint += PaintDeep;
            Controls.Add(main);

            var nav = new GlassPanel { Bounds = new Rectangle(NavX, GlassY, NavW, mainH - 2 * GlassY) };
            main.Controls.Add(nav);
            string[] names = { T.Get("nav_gfx"), T.Get("nav_audio"), T.Get("nav_mouse"), T.Get("nav_pad"), T.Get("nav_game"), T.Get("nav_mods"), T.Get("nav_info") };
            for (int i = 0; i < names.Length; i++)
            {
                int index = i;
                var b = new RetroButton { Text = names[i], Font = Theme.Ui(11f) };
                b.Bounds = new Rectangle(12, 16 + i * 44, NavW - 24, 36);
                b.Click += (o, e) => ShowPage(index);
                nav.Controls.Add(b);
                navButtons.Add(b);
            }
            var motto = Theme.Label(T.Get("motto"), Theme.Display(9f, FontStyle.Italic), Theme.TextDim);
            motto.MaximumSize = new Size(NavW - 28, 0);
            motto.Location = new Point(16, nav.Height - 58);
            nav.Controls.Add(motto);

            content.Bounds = new Rectangle(NavX + NavW + 8, GlassY, W - (NavX + NavW + 8) - 12, mainH - 2 * GlassY);
            content.Extra = PaintBubbles;
            main.Controls.Add(content);

            pages.Add(BuildGraphicsPage());
            pages.Add(BuildAudioPage());
            pages.Add(BuildMousePage());
            pages.Add(BuildPadPage());
            pages.Add(BuildGamePage());
            pages.Add(BuildModsPage());
            pages.Add(BuildInfoPage());
            foreach (var p in pages)
            {
                p.Bounds = content.ClientRectangle;
                p.Visible = false;
                content.Controls.Add(p);
            }

            bottom.Bounds = new Rectangle(0, H - BottomH, W, BottomH);
            bottom.Paint += PaintBottom;
            Controls.Add(bottom);
            status.AutoSize = false;
            status.AutoEllipsis = true;
            // both end left of the Schließen button: a transparent panel over a button would wipe out part of it
            status.Bounds = new Rectangle(18, 12, 418, 20);
            bottom.Controls.Add(status);
            statusTimer.Tick += (o, e) => ShowWarning();
            bottom.Controls.Add(Theme.CreditsLabel(new Point(18, 42)));
            BuildPadHints();

            var play = Theme.Button(T.Get("btn_play"), true);
            play.Bounds = new Rectangle(W - 178, 13, 162, 42);
            play.Click += (o, e) => Play();
            var apply = new RetroButton { Text = T.Get("btn_apply") };
            apply.Bounds = new Rectangle(W - 306, 17, 120, 34);
            apply.Click += (o, e) => { if (SaveAll()) SetStatus(T.Get("st_saved"), Theme.Good); };
            var closeButton = new RetroButton { Text = T.Get("btn_close") };
            closeButton.Bounds = new Rectangle(W - 434, 17, 120, 34);
            closeButton.Click += (o, e) => Close();
            bottom.Controls.AddRange(new Control[] { play, apply, closeButton });
        }

        void PaintTitle(object sender, PaintEventArgs e)
        {
            var p = (Panel)sender;
            var g = e.Graphics;
            using (var path = new GraphicsPath())
            {
                path.AddRectangle(new RectangleF(-2, -2, p.Width + 4, p.Height + 1));
                Theme.FillGel(g, path, Theme.GelTitle, Theme.Glow);
            }
            using (var b = new SolidBrush(Theme.Glow))
                g.FillRectangle(b, 0, p.Height - Math.Max(1, Theme.S(1)), p.Width, Math.Max(1, Theme.S(1)));
            int x = Theme.S(10);
            if (Icon != null)
            {
                int sz = Theme.S(16);
                using (var ic = new Icon(Icon, sz, sz))
                    g.DrawIcon(ic, new Rectangle(x, (p.Height - sz) / 2, sz, sz));
                x += sz + Theme.S(8);
            }
            Theme.GelText(g, Text, Theme.Bold, new Rectangle(x, 0, p.Width - x - Theme.S(70), p.Height), Color.FromArgb(238, 248, 243), Color.FromArgb(0, 30, 22), -1, TextFormatFlags.Left);
        }

        void PaintBanner(object sender, PaintEventArgs e)
        {
            Banner.Paint(e.Graphics, ((Panel)sender).ClientRectangle, banner, "HD LAUNCHER  ·  v" + Version.Text);
        }

        // the sea behind the glass: dark green, light falling in from above in slanted rays
        void PaintDeep(object sender, PaintEventArgs e)
        {
            var p = (Control)sender;
            var g = e.Graphics;
            using (var b = new LinearGradientBrush(p.ClientRectangle, Theme.Hex(0x0c2722), Theme.Hex(0x04110f), LinearGradientMode.Vertical))
                g.FillRectangle(b, p.ClientRectangle);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var ray = new SolidBrush(Color.FromArgb(9, 140, 255, 210)))
            {
                foreach (var x0 in new[] { 0.30f, 0.46f, 0.70f, 0.86f })
                {
                    float x = p.Width * x0, w = Theme.S(46), dx = p.Height * 0.18f;
                    g.FillPolygon(ray, new[] { new PointF(x, 0), new PointF(x + w, 0), new PointF(x + w - dx, p.Height), new PointF(x - dx * 1.4f, p.Height) });
                }
            }
        }

        // a few air bubbles rising at the right edge of the page glass
        static readonly float[][] BubbleSpots =
        {
            new[] { 0.94f, 0.12f, 6f }, new[] { 0.90f, 0.27f, 4f }, new[] { 0.96f, 0.40f, 9f }, new[] { 0.92f, 0.55f, 3.5f },
            new[] { 0.88f, 0.70f, 11f }, new[] { 0.84f, 0.93f, 4f }, new[] { 0.97f, 0.95f, 13f },
        };

        void PaintBubbles(Graphics g, GlassPanel p)
        {
            foreach (var b in BubbleSpots)
                Theme.Bubble(g, p.Width * b[0], p.Height * b[1], Theme.S(b[2]));
        }

        void PaintBottom(object sender, PaintEventArgs e)
        {
            var p = (Panel)sender;
            var g = e.Graphics;
            using (var b = new LinearGradientBrush(p.ClientRectangle, Theme.Hex(0x123a31), Theme.Hex(0x071a16), LinearGradientMode.Vertical))
                g.FillRectangle(b, p.ClientRectangle);
            using (var b = new SolidBrush(Theme.Glow))
                g.FillRectangle(b, 0, 0, p.Width, Math.Max(1, Theme.S(1)));
            using (var pen = new Pen(Color.FromArgb(26, 255, 255, 255)))
                g.DrawLine(pen, 0, Math.Max(1, Theme.S(1)), p.Width, Math.Max(1, Theme.S(1)));
        }

        // controller hints at the bottom left, only while a pad is connected: [LB][RB] Seite · [A] Wählen · ...
        void BuildPadHints()
        {
            padHints.Bounds = new Rectangle(18, 10, 418, 24);
            padHints.BackColor = Color.Transparent;
            padHints.Visible = false;
            var items = new[]
            {
                new[] { "lb", "rb" }, new[] { T.Get("hint_page") },
                new[] { "a" }, new[] { T.Get("hint_select") },
                new[] { "y" }, new[] { T.Get("hint_apply") },
                new[] { "start" }, new[] { T.Get("hint_play") },
            };
            for (int i = 0; i < items.Length; i += 2)
            {
                var icon = new GlyphIcon { Height = 20, Top = 2, Keys = items[i] };
                glyphs.Add(icon);
                padHints.Controls.Add(icon);
                var l = Theme.Label(items[i + 1][0], HintFont, Theme.Text);
                padHints.Controls.Add(l);
            }
            bottom.Controls.Add(padHints);
            padHints.BringToFront();
        }

        static readonly Font HintFont = new Font(Theme.Type.FontFamily, 8f, FontStyle.Bold);

        // after DPI scaling and whenever the glyph kind changes: line the icons and words up again
        void LayoutPadHints()
        {
            int x = 0, gap = Theme.S(4);
            foreach (Control c in padHints.Controls)
            {
                var icon = c as GlyphIcon;
                if (icon != null)
                    icon.Refit();
                c.Left = x;
                if (c is Label)
                    c.Top = (padHints.Height - c.Height) / 2;
                x += c.Width + (c is Label ? gap * 2 : gap);
            }
        }

        PadKind shownKind = (PadKind)(-1);

        void ShowPadHints(PadKind k)
        {
            bool show = k != PadKind.None && status.Text == "";
            if (k != PadKind.None && k != shownKind)
            {
                shownKind = k;
                foreach (var g in glyphs)
                    g.Kind = k == PadKind.PlayStation ? "ps" : "xbox";
                LayoutPadHints();
            }
            if (padHints.Visible != show)
                padHints.Visible = show;
            status.Visible = !show;
        }

        void ShowPage(int index)
        {
            page = index;
            for (int i = 0; i < pages.Count; i++)
            {
                pages[i].Visible = i == index;
                navButtons[i].Primary = i == index;
                navButtons[i].Invalidate();
            }
        }

        Panel NewPage(string title, out int y)
        {
            var p = new DoubleBufferedPanel { BackColor = Color.Transparent };
            var head = Theme.Label(title, Theme.Ui(17f), Theme.Brass);
            head.Location = new Point(22, 12);
            p.Controls.Add(head);
            p.Paint += (o, e) => Theme.Rule(e.Graphics, Theme.S(20), p.Width - Theme.S(20), Theme.S(50));
            y = 62;
            return p;
        }

        // every setting is one row: label left, control from ValueX; the row with the focus lights up
        RowPanel NewRow(Panel p, ref int y, string label, Control control)
        {
            var row = new RowPanel { Bounds = new Rectangle(RowX, y, RowW, RowH) };
            if (label != null)
            {
                var l = Theme.Label(label);
                l.Location = new Point(14, (RowH - 16) / 2);
                row.Controls.Add(l);
            }
            if (control != null)
            {
                control.Location = new Point(ValueX, (RowH - control.Height) / 2);
                row.Controls.Add(control);
            }
            p.Controls.Add(row);
            y += RowH + 3;
            return row;
        }

        CheckBox Toggle(Panel p, ref int y, string label)
        {
            var t = new RetroToggle();
            NewRow(p, ref y, label, t);
            return t;
        }

        RetroCombo ComboRow(Panel p, ref int y, string label, RetroCombo cb)
        {
            NewRow(p, ref y, label, cb);
            return cb;
        }

        // one short line under a row (the detected monitor resolution)
        void Hint(Panel p, ref int y, string text)
        {
            var h = Theme.Label(text, Theme.Small, Theme.AccentLight);
            h.Location = new Point(RowX + ValueX + 4, y - 1);
            p.Controls.Add(h);
            y += 20;
        }

        Label Note(Panel p, ref int y, string text)
        {
            var info = Theme.Label(text, Theme.Small, Theme.TextDim);
            info.MaximumSize = new Size(RowW - 8, 0);
            info.Location = new Point(RowX + 8, y);
            p.Controls.Add(info);
            y += Theme.Unscaled(info.PreferredHeight) + 8;
            return info;
        }

        // a sub heading inside a page (Tastenbelegung, Belegung) with an optional dim note right of it
        void SubHead(Panel p, ref int y, string text, string note, Color? noteColor = null)
        {
            var l = Theme.Label(text, Theme.Ui(11.5f), Theme.Brass);
            l.Location = new Point(RowX + 8, y + 2);
            p.Controls.Add(l);
            if (note != null)
            {
                var h = Theme.Label(note, Theme.Small, noteColor ?? Theme.TextDim);
                h.Location = new Point(RowX + ValueX + 4, y + 6);
                p.Controls.Add(h);
            }
            y += 28;
        }

        // value slider with its value right of it
        RetroSlider Slider(Panel p, ref int y, string label, int min, int max, out Label value)
        {
            var sl = new RetroSlider { Minimum = min, Maximum = max, Width = 240, Height = 22 };
            var row = NewRow(p, ref y, label, sl);
            value = Theme.Label("", Theme.Bold, Theme.AccentLight);
            value.Tag = "value";
            value.Location = new Point(ValueX + 254, (RowH - 18) / 2);
            row.Controls.Add(value);
            return sl;
        }

        static DataGridView Table(int columns, int rows, bool selectable, int nameWeight = 30, int valueWeight = 20)
        {
            var g = new DataGridView
            {
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                AllowUserToResizeColumns = false,
                ReadOnly = true,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.CellSelect,
                ScrollBars = ScrollBars.None,
                RowHeadersVisible = false,
                ColumnHeadersVisible = false,
                BackgroundColor = Theme.Panel,
                BorderStyle = BorderStyle.FixedSingle,
                GridColor = Theme.Hex(0x1e4038),
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            };
            g.DefaultCellStyle.BackColor = Theme.Panel;
            g.DefaultCellStyle.ForeColor = Theme.Text;
            g.DefaultCellStyle.Font = Theme.Body;
            g.DefaultCellStyle.SelectionBackColor = selectable ? Theme.Accent : Theme.Panel;
            g.DefaultCellStyle.SelectionForeColor = selectable ? Theme.Ink : Theme.Text;
            g.AlternatingRowsDefaultCellStyle.BackColor = Theme.PanelLight;
            g.AlternatingRowsDefaultCellStyle.SelectionBackColor = selectable ? Theme.Accent : Theme.PanelLight;
            g.RowTemplate.Height = TextRenderer.MeasureText("Ag", Theme.Body).Height + 6;
            // two entries per line: name, value, name, value
            for (int c = 0; c < columns; c++)
            {
                g.Columns.Add("c" + c, "");
                g.Columns[c].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
                g.Columns[c].FillWeight = c % 2 == 0 ? nameWeight : valueWeight;
                g.Columns[c].SortMode = DataGridViewColumnSortMode.NotSortable;
                if (c % 2 == 1)
                    g.Columns[c].DefaultCellStyle.ForeColor = Theme.AccentLight;
            }
            g.Height = Theme.Unscaled(g.RowTemplate.Height) * rows + 2;
            return g;
        }

        static RetroCombo Options(params string[] pairs)
        {
            var cb = Theme.Combo(FieldW);
            for (int i = 0; i + 1 < pairs.Length; i += 2)
                cb.Items.Add(new Choice(pairs[i], pairs[i + 1]));
            return cb;
        }

        static void Select(RetroCombo cb, string value)
        {
            foreach (Choice c in cb.Items)
            {
                if (string.Equals(c.Value, value, StringComparison.OrdinalIgnoreCase))
                {
                    cb.SelectedItem = c;
                    return;
                }
            }
            // value set by hand in the ini: show it rather than silently replacing it
            var custom = new Choice(value, T.Get("opt_custom", value));
            cb.Items.Add(custom);
            cb.SelectedItem = custom;
        }

        static string Value(RetroCombo cb) { return ((Choice)cb.SelectedItem).Value; }

        // ---- pages -------------------------------------------------------------------------------

        Control BuildGraphicsPage()
        {
            int y;
            var p = NewPage(T.Get("nav_gfx"), out y);
            // the list offers the widest 16:9 size the HUD can handle and the monitor's modes up to that width; "custom" takes any WxH
            var auto = Display.Auto();
            var cur = Display.Current();
            cbResolution = Options("auto", T.Get("gfx_res_auto", auto.Width, auto.Height));
            foreach (var m in Display.Modes())
                cbResolution.Items.Add(new Choice(m.Width + "x" + m.Height, m.ToString()));
            cbResolution.Items.Add(new Choice(CustomRes, T.Get("gfx_res_custom")));
            ComboRow(p, ref y, T.Get("gfx_res"), cbResolution);
            Hint(p, ref y, T.Get("gfx_res_hint", cur.Width, cur.Height));
            tbResolution = new TextBox
            {
                Width = 120,
                Font = Theme.Body,
                BackColor = Theme.PanelLight,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.FixedSingle,
            };
            var resRow = NewRow(p, ref y, T.Get("gfx_res_custom_row"), tbResolution);
            lblResolution = Theme.Label("", Theme.Small, Theme.TextDim);
            lblResolution.Tag = "hint"; // keeps its colour when the row lights up
            lblResolution.Location = new Point(ValueX + tbResolution.Width + 10, (RowH - 14) / 2);
            resRow.Controls.Add(lblResolution);
            // typing a resolution selects "custom"
            tbResolution.TextChanged += (o, e) =>
            {
                if (tbResolution.Focused && cbResolution.SelectedItem != null && Value(cbResolution) != CustomRes)
                    Select(cbResolution, CustomRes);
                UpdateResolutionUi();
            };
            cbResolution.SelectedIndexChanged += (o, e) => UpdateResolutionUi();
            cbMode = ComboRow(p, ref y, T.Get("gfx_mode"), Options("fullscreen", T.Get("gfx_mode_fs"), "borderless", T.Get("gfx_mode_bl"), "windowed", T.Get("gfx_mode_win")));
            cbMsaa = ComboRow(p, ref y, T.Get("gfx_aa"), Options("0", T.Get("gfx_off"), "2", "2x MSAA", "4", "4x MSAA", "8", "8x MSAA"));
            cbAniso = ComboRow(p, ref y, T.Get("gfx_af"), Options("0", T.Get("gfx_af_off"), "4", T.Get("gfx_af_x", 4), "8", T.Get("gfx_af_x", 8), "16", T.Get("gfx_af_x", 16)));
            chkVSync = Toggle(p, ref y, T.Get("gfx_vsync"));
            chkStretch = Toggle(p, ref y, T.Get("gfx_stretch"));
            chkGrain = Toggle(p, ref y, T.Get("gfx_grain"));
            return p;
        }

        void UpdateResolutionUi()
        {
            DisplayMode m;
            bool ok = PatchSettings.TryParseCustom(tbResolution.Text, out m);
            var sel = cbResolution.SelectedItem as Choice;
            bool custom = sel != null && sel.Value == CustomRes;
            lblResolution.Text = ok ? T.Get("gfx_res_custom_ok", m.Width, m.Height) : T.Get("gfx_res_custom_bad");
            lblResolution.ForeColor = custom && !ok ? Theme.Warn : ok && m.Width > Display.HudMaxWidth ? Theme.Warn : Theme.TextDim;
        }

        Control BuildAudioPage()
        {
            int y;
            var p = NewPage(T.Get("nav_audio"), out y);
            var spk = Speakers.Config();
            var v = Theme.Label(spk == null ? T.Get("spk_unknown") : T.Get(spk), Theme.Bold, Theme.AccentLight);
            v.Tag = "value";
            var row = NewRow(p, ref y, T.Get("au_windows"), v);
            var open = new RetroButton { Text = T.Get("au_open") };
            open.Bounds = new Rectangle(RowW - 206, (RowH - 30) / 2, 196, 30);
            open.Click += (o, e) => { try { Process.Start("control.exe", "mmsys.cpl"); } catch (Exception) { } };
            row.Controls.Add(open);
            chkSubtitles = Toggle(p, ref y, T.Get("au_subtitles"));
            return p;
        }

        Control BuildMousePage()
        {
            int y;
            var p = NewPage(T.Get("nav_mouse"), out y);
            chkModernMouse = Toggle(p, ref y, T.Get("mo_modern"));
            chkModernMouse.CheckedChanged += (o, e) => UpdateMouseUi();
            slSens = Slider(p, ref y, T.Get("mo_sens"), 1, 100, out lblSens);
            slSens.ValueChanged += (o, e) => UpdateMouseUi();
            chkInvert = Toggle(p, ref y, T.Get("mo_invert"));
            chkInvert.Enabled = options.Loaded;
            y += 4;

            SubHead(p, ref y, T.Get("keys_title"), options.Loaded ? T.Get("keys_hint") : T.Get("keys_nofile"), options.Loaded ? (Color?)null : Theme.Warn);
            grid = Table(4, Half, true);
            grid.Location = new Point(RowX + 4, y);
            grid.Width = RowW - 8;
            grid.Enabled = options.Loaded;
            grid.CellDoubleClick += (o, e) => EditKey(ActionAt(e.RowIndex, e.ColumnIndex));
            grid.KeyDown += (o, e) =>
            {
                if (e.KeyCode == Keys.Enter && grid.CurrentCell != null) { EditKey(ActionAt(grid.CurrentCell.RowIndex, grid.CurrentCell.ColumnIndex)); e.Handled = true; }
            };
            p.Controls.Add(grid);

            int by = grid.Bottom + 8;
            var edit = new RetroButton { Text = T.Get("keys_edit") };
            edit.Bounds = new Rectangle(RowX + 4, by, 140, 30);
            edit.Click += (o, e) => { if (grid.CurrentCell != null) EditKey(ActionAt(grid.CurrentCell.RowIndex, grid.CurrentCell.ColumnIndex)); };
            var original = new RetroButton { Text = T.Get("keys_original") };
            original.Bounds = new Rectangle(RowX + RowW - 4 - 150, by, 150, 30);
            original.Click += (o, e) => { options.Apply(GameOptions.OriginalLayout()); FillKeys(); };
            var modern = new RetroButton { Text = T.Get("keys_modern") };
            modern.Bounds = new Rectangle(original.Left - 8 - 160, by, 160, 30);
            modern.Click += (o, e) => { options.Apply(GameOptions.ModernLayout()); FillKeys(); };
            foreach (var b in new[] { edit, modern, original })
                b.Enabled = options.Loaded;
            p.Controls.AddRange(new Control[] { edit, modern, original });
            return p;
        }

        Control BuildPadPage()
        {
            int y;
            var p = NewPage(T.Get("nav_pad"), out y);
            chkPad = new RetroToggle();
            var row = NewRow(p, ref y, T.Get("pad_enable"), chkPad);
            chkPad.CheckedChanged += (o, e) => UpdatePadUi();
            lblPadStatus = Theme.Label("", Theme.Bold, Theme.TextDim);
            lblPadStatus.Tag = "value";
            lblPadStatus.Location = new Point(ValueX + 92, (RowH - 18) / 2);
            row.Controls.Add(lblPadStatus);

            slPadLook = Slider(p, ref y, T.Get("pad_look"), 60, 400, out lblPadLook);
            slPadLook.ValueChanged += (o, e) => UpdatePadUi();
            chkPadInvert = Toggle(p, ref y, T.Get("pad_invert"));
            y += 4;

            SubHead(p, ref y, T.Get("pad_layout"), T.Get("pad_layout_hint"));
            Func<string, string> act = id => GameOptions.Action(id).Name;
            var rows = new[]
            {
                // the Xbox version's default layout (manual: Controller Configuration 1)
                new[] { T.Get("pad_lstick"), T.Get("pad_move"), "LB / L1", act("heal") },
                new[] { T.Get("pad_rstick"), T.Get("pad_lookaround"), "RB / R1", act("inv") },
                new[] { "RT / R2", act("fire"), T.Get("pad_r3"), act("sneak") },
                new[] { "LT / L2", act("aim"), T.Get("pad_view"), act("skip") },
                new[] { T.Get("pad_a"), act("action"), "Start / Options", T.Get("pad_menu") },
                new[] { T.Get("pad_b"), act("crouch"), T.Get("pad_dup"), T.Get("pad_nextweapon") },
                new[] { T.Get("pad_x"), act("jump"), T.Get("pad_ddown"), act("weapon") },
                new[] { T.Get("pad_y"), act("reload"), T.Get("pad_dleft"), act("leanl") },
                new[] { "", "", T.Get("pad_dright"), act("leanr") },
            };
            var layout = Table(4, rows.Length, false, 24, 26);
            layout.Location = new Point(RowX + 4, y);
            layout.Width = RowW - 8;
            foreach (var r in rows)
                layout.Rows.Add(r[0], r[1], r[2], r[3]);
            layout.TabStop = false;
            p.Controls.Add(layout);
            y = layout.Bottom + 8;
            Note(p, ref y, T.Get("pad_menus"));
            return p;
        }

        Control BuildGamePage()
        {
            int y;
            var p = NewPage(T.Get("nav_game"), out y);
            cbLanguage = ComboRow(p, ref y, T.Get("ga_lang"), Options("English", "English", "Deutsch", "Deutsch", "Francais", "Français"));
            chkSkipIntro = Toggle(p, ref y, T.Get("ga_intro"));
            chkSaveTime = Toggle(p, ref y, T.Get("ga_savetime"));
            Note(p, ref y, T.Get("ga_savetime_note"));
            y += 4;
            var saves = new RetroButton { Text = T.Get("ga_saves") };
            saves.Bounds = new Rectangle(RowX + 8, y, 240, 32);
            saves.Click += (o, e) =>
            {
                var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"Bethesda\Call of Cthulhu");
                if (Directory.Exists(d))
                    Process.Start("explorer.exe", "\"" + d + "\"");
            };
            p.Controls.Add(saves);
            return p;
        }

        Control BuildInfoPage()
        {
            int y;
            var p = NewPage(T.Get("nav_info"), out y);
            var lines = new List<string>();
            lines.Add(T.Get("info_game", dir));
            lines.Add(check.Version + (check.LargeAddressAware ? "  ·  Large Address Aware" : ""));
            if (!check.Ok)
                lines.Add(T.Get("info_problems") + " " + string.Join(" | ", check.Problems));
            else
                lines.Add(check.Tested ? T.Get("info_tested") : T.Get("info_untested"));
            lines.Add("");
            lines.Add(T.Get("info_components"));
            var text = Theme.Label(string.Join("\n", lines));
            text.MaximumSize = new Size(RowW - 16, 0);
            text.Location = new Point(RowX + 8, y);
            p.Controls.Add(text);
            y += Theme.Unscaled(text.PreferredHeight) + 14;
            // language: the window is rebuilt in the new language (settings are saved first)
            var cbLang = ComboRow(p, ref y, T.Get("info_lang"), Options("auto", T.Get("lang_auto"), "en", "English", "de", "Deutsch"));
            Select(cbLang, T.Language);
            cbLang.SelectedIndexChanged += (o, e) =>
            {
                var lang = Value(cbLang);
                if (lang == T.Language)
                    return;
                if (!Game.IsRunning())
                    SaveAll();
                try { T.SaveLanguage(dir, lang); } catch (Exception) { }
                Application.Restart();
            };
            y += 12;
            int bw = (RowW - 16 - 24) / 4;
            var open = new RetroButton { Text = T.Get("info_open") };
            open.Bounds = new Rectangle(RowX + 8, y, bw, 32);
            open.Click += (o, e) => Process.Start("explorer.exe", "\"" + dir + "\"");
            var readme = new RetroButton { Text = T.Get("info_readme") };
            readme.Bounds = new Rectangle(open.Right + 8, y, bw, 32);
            readme.Click += (o, e) =>
            {
                var r = Path.Combine(dir, @"_HDPatch\README.txt");
                if (File.Exists(r)) Process.Start("notepad.exe", "\"" + r + "\"");
            };
            var manual = new RetroButton { Text = T.Get("info_manual") };
            manual.Bounds = new Rectangle(readme.Right + 8, y, bw, 32);
            manual.Click += (o, e) => OpenManual();
            var remove = new RetroButton { Text = T.Get("info_uninstall") };
            remove.Bounds = new Rectangle(manual.Right + 8, y, bw, 32);
            remove.Click += (o, e) =>
            {
                // the uninstaller replaces this launcher with the original: start it, then get out of its way
                var u = Path.Combine(dir, @"_HDPatch\CoCHD_Setup.exe");
                if (!File.Exists(u))
                    return;
                Process.Start(new ProcessStartInfo(u, "/uninstall") { WorkingDirectory = dir });
                Close();
            };
            p.Controls.AddRange(new Control[] { open, readme, manual, remove });
            return p;
        }

        /// <summary>Opens the player's own copy of the game manual (a PDF that GOG gives owners as a separate
        /// download; the patch does not ship it). Looks where it was found last time, in the game folder and in
        /// Downloads, and otherwise asks for the file once.</summary>
        void OpenManual()
        {
            string ini = Path.Combine(dir, PatchSettings.CocHdIni);
            string found = null;
            try { found = IniDoc.Load(ini).Get("Launcher", "Manual", ""); } catch (Exception) { }
            if (string.IsNullOrEmpty(found) || !File.Exists(found))
            {
                found = null;
                var places = new List<string> { dir, Path.Combine(dir, "_HDPatch") };
                string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                places.Add(downloads);
                foreach (var place in places.Where(Directory.Exists))
                {
                    try
                    {
                        found = Directory.GetFiles(place, "*.pdf").FirstOrDefault(f =>
                        {
                            string n = Path.GetFileName(f).ToLowerInvariant();
                            return n.Contains("manual") && (place != downloads || n.Contains("cthulhu"));
                        });
                    }
                    catch (Exception) { }
                    if (found != null)
                        break;
                }
            }
            if (found == null)
            {
                using (var fd = new OpenFileDialog { Title = T.Get("manual_pick"), Filter = "PDF (*.pdf)|*.pdf" })
                {
                    if (fd.ShowDialog(this) != DialogResult.OK)
                        return;
                    found = fd.FileName;
                }
            }
            try
            {
                var doc = IniDoc.Load(ini);
                doc.Set("Launcher", "Manual", found);
                doc.Save();
            }
            catch (Exception) { }
            try { Process.Start(new ProcessStartInfo(found) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, T.Get("info_manual")); }
        }

        // ---- values --------------------------------------------------------------------------------

        void LoadValues()
        {
            // an explicit resolution that is not in the list goes into the custom field
            bool listed = false;
            foreach (Choice c in cbResolution.Items)
                listed |= string.Equals(c.Value, s.Resolution, StringComparison.OrdinalIgnoreCase);
            DisplayMode res;
            if (!listed && PatchSettings.TryParseCustom(s.Resolution, out res))
            {
                tbResolution.Text = res.Width + "x" + res.Height;
                Select(cbResolution, CustomRes);
            }
            else
                Select(cbResolution, s.Resolution);
            UpdateResolutionUi();
            Select(cbMode, s.Mode);
            Select(cbMsaa, s.Msaa.ToString(Inv));
            Select(cbAniso, s.Anisotropy <= 1 ? "0" : s.Anisotropy.ToString(Inv));
            chkVSync.Checked = s.VSync;
            chkStretch.Checked = s.StretchFullscreenImages;
            chkGrain.Checked = s.FilmGrain;

            chkSubtitles.Checked = s.Subtitles;

            chkModernMouse.Checked = s.ModernMouse;
            slSens.Value = (int)Math.Round(s.Sens * 10);
            chkInvert.Checked = options.InvertMouse;
            FillKeys();

            chkPad.Checked = s.Pad;
            slPadLook.Value = (int)Math.Round(s.PadLook);
            chkPadInvert.Checked = s.PadInvert;

            Select(cbLanguage, s.Language);
            chkSkipIntro.Checked = s.SkipIntro;
            chkSaveTime.Checked = s.SaveTime24h;
            UpdateMouseUi();
            UpdatePadUi();
        }

        void TakeValues()
        {
            s.Resolution = Value(cbResolution);
            if (s.Resolution == CustomRes)
            {
                DisplayMode res;
                // an unreadable custom value falls back to auto rather than writing garbage into the ini
                s.Resolution = PatchSettings.TryParseCustom(tbResolution.Text, out res) ? res.Width + "x" + res.Height : "auto";
            }
            s.Mode = Value(cbMode);
            s.Msaa = int.Parse(Value(cbMsaa), Inv);
            s.Anisotropy = int.Parse(Value(cbAniso), Inv);
            s.VSync = chkVSync.Checked;
            s.StretchFullscreenImages = chkStretch.Checked;
            s.FilmGrain = chkGrain.Checked;

            s.Subtitles = chkSubtitles.Checked;

            s.ModernMouse = chkModernMouse.Checked;
            s.Sens = slSens.Value / 10.0;
            options.InvertMouse = chkInvert.Checked;

            s.Pad = chkPad.Checked;
            s.PadLook = slPadLook.Value;
            s.PadInvert = chkPadInvert.Checked;

            s.Language = Value(cbLanguage);
            s.SkipIntro = chkSkipIntro.Checked;
            s.SaveTime24h = chkSaveTime.Checked;
        }

        void UpdateMouseUi()
        {
            slSens.Enabled = chkModernMouse.Checked;
            lblSens.Text = chkModernMouse.Checked ? (slSens.Value / 10.0).ToString("0.0", Inv) : T.Get("mo_sens_game");
        }

        void UpdatePadUi()
        {
            slPadLook.Enabled = chkPadInvert.Enabled = chkPad.Checked;
            lblPadLook.Text = slPadLook.Value + " °/s";
        }

        void UpdatePadStatus(PadKind kind)
        {
            bool on = kind != PadKind.None;
            var text = kind == PadKind.PlayStation ? T.Get("pad_on_ps") : on ? T.Get("pad_on") : T.Get("pad_off");
            if (lblPadStatus.Text != text)
                lblPadStatus.Text = text;
            lblPadStatus.ForeColor = on ? Theme.Good : Theme.TextDim;
        }

        int Half { get { return (GameOptions.Actions.Length + 1) / 2; } }

        int ActionAt(int row, int col)
        {
            if (row < 0 || col < 0)
                return -1;
            int i = row + (col >= 2 ? Half : 0);
            return i < GameOptions.Actions.Length ? i : -1;
        }

        static string KeyText(GameAction a, GameOptions o)
        {
            var k = o.Get(a);
            if (!k.HasValue)
                return "—";
            // Windows names some keys in capitals ("UMSCHALT"): write them like the others
            var s = k.Value.ToString();
            return s.Length > 1 && s == s.ToUpperInvariant() && s.Any(char.IsLetter) ? s.Substring(0, 1) + s.Substring(1).ToLowerInvariant() : s;
        }

        void FillKeys()
        {
            var keep = grid.CurrentCell != null ? new Point(grid.CurrentCell.ColumnIndex, grid.CurrentCell.RowIndex) : Point.Empty;
            grid.Rows.Clear();
            var all = GameOptions.Actions;
            for (int r = 0; r < Half; r++)
            {
                var b = r + Half < all.Length ? all[r + Half] : null;
                grid.Rows.Add(all[r].Name, KeyText(all[r], options), b != null ? b.Name : "", b != null ? KeyText(b, options) : "");
            }
            if (grid.Rows.Count > 0)
                grid.CurrentCell = grid.Rows[Math.Min(keep.Y, grid.Rows.Count - 1)].Cells[keep.X];
        }

        void EditKey(int index)
        {
            if (index < 0 || !options.Loaded)
                return;
            var a = GameOptions.Actions[index];
            using (var dlg = new KeyBindDialog(a))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK && dlg.Result.HasValue)
                {
                    options.Assign(a, dlg.Result.Value);
                    FillKeys();
                }
            }
        }

        // ---- controller ----------------------------------------------------------------------------

        // The launcher with a controller: d-pad / left stick up-down moves through the page (and the buttons at
        // the bottom), left-right changes a list, slider or switch, A presses / switches, LB / RB change pages,
        // Y applies, Start plays.
        int repeatDir;
        DateTime repeatAt;

        void PollPad()
        {
            if (snapshot || !Visible)
                return;
            var p = pads.Poll();
            var k = pads.Kind;
            ShowPadHints(k);
            UpdatePadStatus(k);
            var last = lastPad;
            lastPad = p;
            if (!ContainsFocus || Form.ActiveForm != this || k == PadKind.None)
                return;

            Func<ushort, bool> pressed = b => p.Has(b) && !last.Has(b);
            if (pressed(Pads.Start)) { Play(); return; }
            if (pressed(Pads.LB)) { ShowPage((page + pages.Count - 1) % pages.Count); FocusFirst(); return; }
            if (pressed(Pads.RB)) { ShowPage((page + 1) % pages.Count); FocusFirst(); return; }
            if (pressed(Pads.Y)) { if (SaveAll()) SetStatus(T.Get("st_saved"), Theme.Good); return; }
            if (pressed(Pads.A)) { Activate(ActiveLeaf()); return; }

            // directions with key repeat (first after 400 ms, then every 110 ms)
            int dir = 0;
            const int dz = 16000;
            if (p.Has(Pads.DPadUp) || p.LY > dz) dir = 1;
            else if (p.Has(Pads.DPadDown) || p.LY < -dz) dir = 2;
            else if (p.Has(Pads.DPadLeft) || p.LX < -dz) dir = 3;
            else if (p.Has(Pads.DPadRight) || p.LX > dz) dir = 4;
            if (dir == 0)
            {
                repeatDir = 0;
                return;
            }
            var now = DateTime.UtcNow;
            if (dir == repeatDir && now < repeatAt)
                return;
            repeatAt = now.AddMilliseconds(dir == repeatDir ? 110 : 400);
            repeatDir = dir;
            if (dir <= 2)
                MoveFocus(dir == 2);
            else
                Adjust(ActiveLeaf(), dir == 4 ? 1 : -1);
        }

        /// <summary>The control that really holds the focus (ActiveControl stops at nested containers).</summary>
        Control ActiveLeaf()
        {
            Control c = ActiveControl;
            var container = c as ContainerControl;
            while (container != null && container.ActiveControl != null)
            {
                c = container.ActiveControl;
                container = c as ContainerControl;
            }
            return c;
        }

        /// <summary>Selectable controls of the visible page, top to bottom, then the buttons at the bottom.</summary>
        List<Control> FocusRing()
        {
            var list = new List<Control>();
            Collect(pages[page], list);
            // rows are nested panels: order by the position on screen
            list.Sort((a, b) =>
            {
                var pa = a.PointToScreen(Point.Empty);
                var pb = b.PointToScreen(Point.Empty);
                return pa.Y != pb.Y ? pa.Y.CompareTo(pb.Y) : pa.X.CompareTo(pb.X);
            });
            var buttons = new List<Control>();
            Collect(bottom, buttons);
            buttons.Sort((a, b) => a.Left.CompareTo(b.Left));
            list.AddRange(buttons);
            return list;
        }

        static void Collect(Control parent, List<Control> list)
        {
            foreach (Control c in parent.Controls)
            {
                if (!c.Visible || !c.Enabled)
                    continue;
                if (c is RetroButton || c is CheckBox || c is RetroCombo || c is RetroSlider)
                    list.Add(c);
                else if (c.HasChildren)
                    Collect(c, list);
            }
        }

        void FocusFirst()
        {
            var ring = FocusRing();
            if (ring.Count > 0)
                ring[0].Focus();
        }

        void MoveFocus(bool down)
        {
            var ring = FocusRing();
            if (ring.Count == 0)
                return;
            int i = ring.IndexOf(ActiveLeaf());
            if (i < 0)
                i = down ? -1 : 0;
            i = (i + (down ? 1 : -1) + ring.Count) % ring.Count;
            ring[i].Focus();
        }

        void Activate(Control c)
        {
            var box = c as CheckBox;
            if (box != null) { box.Checked = !box.Checked; return; }
            var button = c as RetroButton;
            if (button != null && button.Parent != null && navButtons.Contains(button)) { button.PerformClick(); FocusFirst(); return; }
            if (button != null) { button.PerformClick(); return; }
            var combo = c as RetroCombo;
            if (combo != null && combo.Items.Count > 0) { combo.SelectedIndex = (combo.SelectedIndex + 1) % combo.Items.Count; return; }
            if (c == null || !FocusRing().Contains(c))
                FocusFirst();
        }

        void Adjust(Control c, int step)
        {
            var toggle = c as CheckBox;
            if (toggle != null)
            {
                toggle.Checked = step > 0;
                return;
            }
            var combo = c as RetroCombo;
            if (combo != null)
            {
                combo.Step(step);
                return;
            }
            var slider = c as RetroSlider;
            if (slider != null)
            {
                slider.Value += step * Math.Max(1, (slider.Maximum - slider.Minimum) / 30);
                return;
            }
            // in the bottom row: left / right moves between the buttons
            if (c is RetroButton && c.Parent == bottom)
                MoveFocus(step > 0);
        }

        // ---- actions -------------------------------------------------------------------------------

        bool SaveAll()
        {
            if (Game.IsRunning())
            {
                MessageBox.Show(this, T.Get("err_running"), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            try
            {
                TakeValues();
                s.Save();
                options.Save();
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, T.Get("err_save", ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        void Play()
        {
            if (!SaveAll() || !ApplyMods())
                return;
            try
            {
                padTimer.Stop();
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
                    System.Threading.Thread.Sleep(100);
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

        // a warning about the installation stays; everything else is a short confirmation
        string warning = "";

        void UpdateStatus()
        {
            if (!check.Ok)
                warning = T.Get("st_problem");
            else if (!File.Exists(Path.Combine(dir, @"Engine\dinput8.dll")) || !File.Exists(Path.Combine(dir, @"Engine\scripts\CoCHD.asi")))
                warning = T.Get("st_notinstalled");
            else
                warning = "";
            ShowWarning();
        }

        void ShowWarning()
        {
            statusTimer.Stop();
            status.Text = warning;
            status.ForeColor = Theme.Warn;
        }

        void SetStatus(string text, Color color)
        {
            status.Text = text;
            status.ForeColor = color;
            statusTimer.Stop();
            statusTimer.Start();
        }

        /// <summary>
        /// Renders every page to PNG files - the window content only, and as seen with a controller:
        /// button hints at the bottom, the second row of each page lit.
        /// </summary>
        public void Snapshot(string folder)
        {
            snapshot = true;
            padTimer.Stop();
            Directory.CreateDirectory(folder);
            status.Text = "";
            ActiveControl = null;
            ShowPadHints(PadKind.Xbox);
            UpdatePadStatus(PadKind.Xbox);
            for (int i = 0; i < pages.Count; i++)
            {
                ShowPage(i);
                var rows = new List<RowPanel>();
                foreach (Control c in pages[i].Controls)
                    if (c is RowPanel)
                        rows.Add((RowPanel)c);
                rows.Sort((a, b) => a.Top.CompareTo(b.Top));
                foreach (var r in rows)
                    r.Lit = false;
                if (rows.Count > 1)
                    rows[1].Lit = true;
                Refresh();
                using (var bmp = new Bitmap(Width, Height))
                {
                    DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                    bmp.Save(Path.Combine(folder, "launcher_" + i + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                }
                if (rows.Count > 1)
                    rows[1].Lit = false;
            }
            Close();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            padTimer.Stop();
            pads.Dispose();
            if (banner != null)
                banner.Dispose();
            base.OnFormClosed(e);
        }
    }

    /// <summary>Panel that paints without flicker (the page backgrounds are gradients and glass).</summary>
    class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
        }
    }

    /// <summary>A round gel button of the title bar (minimize, close) with its symbol; darker under the mouse.</summary>
    class TitleDot : Control
    {
        public Theme.GelColors Colors;
        public string Symbol;
        bool hover;

        public TitleDot()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = false;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var r = Theme.Inner(this);
            Theme.Gel(g, r, r.Height / 2f, Colors, Color.FromArgb(120, 0, 0, 0));
            using (var p = new Pen(hover ? Color.FromArgb(240, 30, 12, 0) : Color.FromArgb(170, 50, 25, 0), Math.Max(1.5f, Theme.Scale * 1.6f)))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, s = r.Width * 0.22f;
                if (Symbol == "x")
                {
                    g.DrawLine(p, cx - s, cy - s, cx + s, cy + s);
                    g.DrawLine(p, cx - s, cy + s, cx + s, cy - s);
                }
                else
                    g.DrawLine(p, cx - s, cy, cx + s, cy);
            }
        }
    }

    class Choice
    {
        public readonly string Value, Label;
        public Choice(string value, string label) { Value = value; Label = label; }
        public override string ToString() { return Label; }
    }
}
