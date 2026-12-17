using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace CoCHD
{
    /// <summary>
    /// Setup in the launcher's "blades" look (as Martian Gothic HD): one sea-green blade (install / update / done) and
    /// a quiet "log" blade. The work itself is the Installer; it runs on its own STA thread and reports progress.
    /// </summary>
    sealed class SetupForm : Form
    {
        const int W = 768, H = 432, S = 36, C = 9, TB = 10, TabTop = 62, TabBot = 300, HeadH = 64, FootH = 62;
        const int RowsTop = 82, RowH = 40, RowGap = 6, RowsW = 380, SideX = 400;

        enum Mode { Ready, Busy, Done, Removed, Failed }

        readonly BladeCanvas canvas = new BladeCanvas
        {
            W = W, H = H, S = S, C = C, TB = TB, TabTop = TabTop, TabBot = TabBot, HeadH = HeadH, FootH = FootH,
            TitleY = 14, Logo1Y = 9, Logo2Y = 38, LabelOffset = 70, LabelTop = 12,
            MottoFromBottom = 45, HintsFromBottom = 45, CreditsFromBottom = 21,
            Logo2b = "HD PATCH  ·  v" + Version.Text,
        };
        readonly Pads pads = new Pads();
        readonly MenuSounds sounds = new MenuSounds();
        readonly System.Windows.Forms.Timer padTimer = new System.Windows.Forms.Timer { Interval = 50 };
        readonly System.Windows.Forms.Timer animTimer = new System.Windows.Forms.Timer { Interval = 15 };
        readonly ToolTip tip = new ToolTip { InitialDelay = 300, ReshowDelay = 100 };
        readonly List<string> logLines = new List<string>();
        static readonly Color[] Sea = { BladeCanvas.Rgb(0x22604f), BladeCanvas.Rgb(0x0d2d26), BladeCanvas.Rgb(0x040f0c) };
        static readonly Color[] Slate = { BladeCanvas.Rgb(0x363b3b), BladeCanvas.Rgb(0x1b1e1e), BladeCanvas.Rgb(0x0a0b0b) };

        string dir;
        readonly InstallOptions opts = new InstallOptions();
        Mode mode = Mode.Ready;
        bool lastWasUpdate, removing;
        string stepKey = "su_step_check", errorText;
        float progress;
        int cur, focus;
        readonly float[] edgeX = new float[2];
        float scale = 1f;
        Bitmap backBuffer;
        PadKind activePadKind = PadKind.None;
        ushort prevButtons;
        int prevAxisY;
        DateTime nextRepeat = DateTime.MinValue;
        GameCheck check;
        string checkedDir;

        sealed class Hit { public RectangleF R; public Action OnClick; public string Tip; }
        readonly List<Hit> hits = new List<Hit>();
        string shownTip;

        public SetupForm(string initialDir, InstallOptions preset = null)
        {
            dir = initialDir ?? "";
            if (preset != null)
            {
                opts.DesktopShortcut = preset.DesktopShortcut; opts.StartMenuShortcut = preset.StartMenuShortcut;
                opts.LargeAddressAware = preset.LargeAddressAware; opts.SkipIntro = preset.SkipIntro;
            }
            else if (Installer.IsInstalled(dir))
            {
                opts.SkipIntro = PatchSettings.IntrosHidden(dir);
                opts.LargeAddressAware = Check().LargeAddressAware;
            }
            canvas.Backdrop = GameArt.Backdrop(dir, H);
            Text = T.Get("su_title");
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = BladeCanvas.BgSilver;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            scale = BladeDpi.WindowDpi(this) / 96f;
            ClientSize = new Size((int)Math.Round(W * scale), (int)Math.Round(H * scale));
            var appIcon = BladeDpi.AppIcon();
            if (appIcon != null) Icon = appIcon;
            for (int i = 0; i < 2; i++) edgeX[i] = TargetEdge(i);
            padTimer.Tick += OnPadTick;
            padTimer.Start();
            animTimer.Tick += OnAnimTick;
        }

        // ------------------------------------------------------------------ state

        GameCheck Check()
        {
            if (check == null || checkedDir != dir) { check = Game.Check(dir); checkedDir = dir; }
            return check;
        }

        bool Valid { get { return !string.IsNullOrEmpty(dir) && Check().Ok; } }
        bool Installed { get { return Valid && Installer.IsInstalled(dir); } }

        /// <summary>Row actions in display order.</summary>
        List<Action> RowActions()
        {
            return new List<Action>
            {
                Browse,
                () => { opts.DesktopShortcut = !opts.DesktopShortcut; sounds.Play("toggle"); },
                () => { opts.StartMenuShortcut = !opts.StartMenuShortcut; sounds.Play("toggle"); },
                () => { opts.LargeAddressAware = !opts.LargeAddressAware; sounds.Play("toggle"); },
                () => { opts.SkipIntro = !opts.SkipIntro; sounds.Play("toggle"); },
            };
        }

        int BigIndex { get { return RowActions().Count; } }

        string Title()
        {
            switch (mode)
            {
                case Mode.Done: return T.Get("su_title_done");
                case Mode.Removed: return T.Get("su_title_removed");
                case Mode.Failed: return T.Get("su_title_failed");
                case Mode.Busy: return removing ? T.Get("su_uninstall") : lastWasUpdate ? T.Get("su_update") : T.Get("su_install");
                default: return Installed ? T.Get("su_update") : T.Get("su_install");
            }
        }

        /// <summary>Focusable things on the setup blade, in order: rows, big button, small button.</summary>
        List<Action> Targets()
        {
            var t = new List<Action>();
            if (mode == Mode.Ready)
            {
                t.AddRange(RowActions());
                t.Add(RunInstall);
                if (Installed) t.Add(RunUninstall);
            }
            else if (mode == Mode.Done) { t.Add(OpenLauncher); t.Add(CloseWithSound); }
            else if (mode == Mode.Removed) t.Add(CloseWithSound);
            else if (mode == Mode.Failed) t.Add(() => { mode = Mode.Ready; focus = BigIndex; Invalidate(); });
            return t;
        }

        // ------------------------------------------------------------------ painting

        float TargetEdge(int i) { return i == cur ? cur * S - 3 : i > cur ? W - (2 - i) * S : (i + 1) * S; }

        protected override void OnPaint(PaintEventArgs e)
        {
            hits.Clear();
            BladeDpi.Paint(e, this, scale, ref backBuffer, Render);
        }

        void Render(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (var bg = new SolidBrush(BladeCanvas.BgSilver)) g.FillRectangle(bg, 0, 0, W, H);

            float edge = edgeX[cur];
            using (var shape = canvas.RightShape(edge))
            {
                var saved = g.Save();
                g.SetClip(shape);
                var col = cur == 0 ? Sea : Slate;
                canvas.BackdropRight = W - (1 - cur) * S + 4;
                canvas.FillBlade(g, edge, col[0], col[1], col[2], 300, 520, 330);
                float cl = edge + 3 + TB + 24;
                float cw = (W - (1 - cur) * S - TB - 22) - (cur * S + TB + 24);
                var hints = new List<BladeHint>
                {
                    new BladeHint { Glyphs = new[] { "lb", "rb" }, Text = T.Get("pad_page"), Act = () => SelectPage(1 - cur) },
                    new BladeHint { Glyphs = new[] { "b" }, Text = T.Get("pad_close"), Act = CloseWithSound },
                    new BladeHint { Glyphs = new[] { "a" }, Text = T.Get("pad_select"), Act = ActivateFocus },
                };
                canvas.DrawHeadAndFoot(g, edge, cl, cw, cur == 0 ? Title() : T.Get("su_log"), T.Get("motto"), false, hints, GlyphKind(),
                    (r, act) => hits.Add(new Hit { R = r, OnClick = act }));
                if (cur == 0) DrawSetup(g, cl, cw); else DrawLog(g, cl, cw);
                g.Restore(saved);
            }
            if (cur == 0) Strip(g, 1, false, edgeX[1]); else Strip(g, 0, true, S);
        }

        void Strip(Graphics g, int i, bool left, float edge)
        {
            var r = canvas.DrawStrip(g, i == 0 ? T.Get("su_page") : T.Get("su_log"), left, edge, i);
            int idx = i;
            hits.Add(new Hit { R = r, OnClick = () => SelectPage(idx) });
        }

        sealed class RowSpec { public string Label, Value; public RowKind Kind; public bool On; }

        RowSpec Tog(string key, bool on) { return new RowSpec { Label = T.Get(key), Value = on ? T.Get("on") : T.Get("off"), Kind = RowKind.Toggle, On = on }; }

        void DrawSetup(Graphics g, float cl, float cw)
        {
            var side = new RectangleF(cl + SideX, RowsTop, cw - SideX, 52);
            var small = new RectangleF(side.X, side.Bottom + 10, side.Width, 34);
            var k = GlyphKind();
            var targets = Targets();
            if (focus >= targets.Count) focus = Math.Max(0, targets.Count - 1);

            if (mode == Mode.Ready || mode == Mode.Busy)
            {
                bool busy = mode == Mode.Busy;
                var rows = new List<RowSpec>
                {
                    new RowSpec { Label = T.Get("su_dir"), Value = T.Get("su_change"), Kind = RowKind.Action },
                    Tog("su_desktop", opts.DesktopShortcut), Tog("su_startmenu", opts.StartMenuShortcut),
                    Tog("su_laa_row", opts.LargeAddressAware), Tog("su_intro_row", opts.SkipIntro),
                };
                for (int i = 0; i < rows.Count; i++)
                {
                    var r = new RectangleF(cl, RowsTop + i * (RowH + RowGap), RowsW, RowH);
                    BladeCanvas.DrawRow(g, r, rows[i].Label, rows[i].Value, rows[i].Kind, rows[i].On, !busy && focus == i);
                    if (!busy)
                    {
                        int idx = i;
                        hits.Add(new Hit { R = r, OnClick = () => { SetFocus(idx); targets[idx](); Invalidate(); } });
                    }
                }

                if (busy)
                {
                    BladeCanvas.DrawGlass(g, side, 26);
                    var pf = Theme.Display(13f, FontStyle.Regular);
                    string pct = (int)Math.Round(progress * 100) + " %";
                    var sz = g.MeasureString(pct, pf);
                    BladeCanvas.DrawShadowText(g, pct, pf, Color.White, side.X + (side.Width - sz.Width) / 2, side.Y + (side.Height - sz.Height) / 2);
                    DrawProgress(g, cl, cw);
                }
                else
                {
                    string big = (Installed ? T.Get("su_update") : T.Get("su_install")).ToUpperInvariant();
                    if (Valid) DrawBig(g, side, "a", big, k, BigIndex);
                    else
                    {
                        BladeCanvas.DrawGlass(g, side, 26);
                        DrawCentered(g, side, big, Theme.Display(13f, FontStyle.Regular), Color.FromArgb(120, 255, 255, 255));
                    }
                    if (Installed) DrawSmall(g, small, T.Get("su_remove_btn"), BigIndex + 1);
                    DrawStatus(g, cl, cw);
                }
            }
            else
            {
                string text;
                if (mode == Mode.Done)
                    text = T.Format(lastWasUpdate ? "su_done_update" : "su_done_install", Version.Text) + "\n" + T.Get("su_done_play");
                else if (mode == Mode.Removed) text = T.Get("su_removed");
                else text = errorText ?? "";
                using (var b = new SolidBrush(mode == Mode.Failed ? Color.FromArgb(255, 255, 210, 200) : Color.White))
                using (var sh = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
                {
                    var f = Theme.Display(11f, FontStyle.Regular);
                    var tr = new RectangleF(cl, RowsTop + 6, RowsW, H - FootH - RowsTop - 20);
                    g.DrawString(text, f, sh, new RectangleF(tr.X, tr.Y + 1, tr.Width, tr.Height));
                    g.DrawString(text, f, b, tr);
                }
                if (mode == Mode.Done)
                {
                    DrawBig(g, side, "start", T.Get("su_open_launcher"), k, 0);
                    DrawSmall(g, small, T.Get("btn_close"), 1);
                }
                else if (mode == Mode.Removed) DrawSmall(g, new RectangleF(side.X, side.Y, side.Width, 40), T.Get("btn_close"), 0);
                else DrawBig(g, side, "a", T.Get("su_back"), k, 0);
            }
        }

        void DrawBig(Graphics g, RectangleF r, string glyph, string text, PadKind k, int target)
        {
            if (focus == target) using (var ring = new Pen(Color.FromArgb(150, 255, 255, 255), 2.5f)) BladeCanvas.DrawRound(g, ring, RectangleF.Inflate(r, 3, 3), 29);
            BladeCanvas.DrawBigButton(g, r, glyph, text, k);
            hits.Add(new Hit { R = r, OnClick = () => { SetFocus(target); ActivateFocus(); } });
        }

        void DrawSmall(Graphics g, RectangleF r, string text, int target)
        {
            BladeCanvas.DrawGlass(g, r, r.Height / 2);
            if (focus == target) using (var ring = new Pen(Color.FromArgb(200, 255, 255, 255), 2f)) BladeCanvas.DrawRound(g, ring, r, r.Height / 2);
            DrawCentered(g, r, text, Theme.Display(10f, FontStyle.Regular), Color.White);
            hits.Add(new Hit { R = r, OnClick = () => { SetFocus(target); ActivateFocus(); } });
        }

        static void DrawCentered(Graphics g, RectangleF r, string text, Font f, Color c)
        {
            var sz = g.MeasureString(text, f);
            BladeCanvas.DrawShadowText(g, text, f, c, r.X + (r.Width - sz.Width) / 2, r.Y + (r.Height - sz.Height) / 2);
        }

        /// <summary>Quiet status line above the footer: folder (middle-shortened, tooltip) and what will happen.</summary>
        void DrawStatus(Graphics g, float cl, float cw)
        {
            var f = Theme.Display(9f, FontStyle.Regular);
            float y = H - 72 - 16;
            var dim = Color.FromArgb(168, 255, 255, 255);
            var ok = Color.FromArgb(204, 140, 210, 110);
            var bad = Color.FromArgb(230, 255, 120, 100);
            string second = null;
            if (Valid)
            {
                var iv = Installer.InstalledVersion(dir);
                second = iv == null ? (Installed ? T.Get("su_st_update", "?", Version.Text) : T.Get("su_st_new"))
                    : iv == Version.Text ? T.Format("su_st_same", iv) : T.Format("su_st_update", iv, Version.Text);
            }
            else if (!string.IsNullOrEmpty(dir) && Check().Problems.Count > 0)
                second = Check().Problems[0];
            float x = cl;
            string first = string.IsNullOrEmpty(dir) ? T.Get("su_st_nogame") : Valid ? T.Get("st_found") : T.Get("su_st_invalid");
            BladeCanvas.DrawDot(g, x, y, Valid ? ok : bad);
            using (var b = new SolidBrush(dim)) g.DrawString(first, f, b, x + 13, y);
            x += 13 + g.MeasureString(first + " ", f).Width;
            float wSecond = second != null ? 13 + Math.Min(cw * 0.45f, g.MeasureString(second, f).Width) + 20 : 0;
            if (!string.IsNullOrEmpty(dir))
            {
                var rect = new RectangleF(x, y, Math.Max(20, cl + cw - wSecond - x), 18);
                using (var pb = new SolidBrush(Color.FromArgb(115, 255, 255, 255)))
                using (var fmt = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisPath })
                {
                    var used = g.MeasureString(dir, f, new SizeF(rect.Width, 18), fmt);
                    rect.Width = Math.Min(rect.Width, used.Width + 2);
                    g.DrawString(dir, f, pb, rect, fmt);
                }
                hits.Add(new Hit { R = rect, Tip = T.Get("st_folder") + " " + dir });
                x = rect.Right + 20;
            }
            if (second != null)
            {
                BladeCanvas.DrawDot(g, x, y, Valid ? Color.FromArgb(220, BladeCanvas.Accent) : bad);
                var sr = new RectangleF(x + 13, y, Math.Max(20, cl + cw - x - 13), 18);
                using (var b = new SolidBrush(dim))
                using (var fmt = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter })
                    g.DrawString(second, f, b, sr, fmt);
                hits.Add(new Hit { R = sr, Tip = second });
            }
        }

        void DrawProgress(Graphics g, float cl, float cw)
        {
            var f = Theme.Display(9f, FontStyle.Regular);
            float y = H - 72 - 22;
            using (var b = new SolidBrush(Color.FromArgb(204, 255, 255, 255))) g.DrawString(T.Get(stepKey), f, b, cl, y);
            var track = new RectangleF(cl, y + 19, cw, 6);
            using (var tb = new SolidBrush(Color.FromArgb(64, 0, 0, 0))) BladeCanvas.FillRound(g, tb, track, 3);
            if (progress > 0)
            {
                var fill = new RectangleF(track.X, track.Y, Math.Max(6, track.Width * progress), track.Height);
                using (var fb = new LinearGradientBrush(new PointF(0, fill.Top), new PointF(0, fill.Bottom), Color.FromArgb(246, 226, 170), BladeCanvas.Accent))
                    BladeCanvas.FillRound(g, fb, fill, 3);
            }
        }

        void DrawLog(Graphics g, float cl, float cw)
        {
            var r = new RectangleF(cl, RowsTop, cw, H - FootH - RowsTop - 12);
            using (var bg = new SolidBrush(Color.FromArgb(56, 0, 0, 0))) BladeCanvas.FillRound(g, bg, r, 8);
            using (var pen = new Pen(Color.FromArgb(46, 255, 255, 255))) BladeCanvas.DrawRound(g, pen, r, 8);
            var f = Theme.Mono(8.5f);
            float lh = g.MeasureString("Ag", f).Height;
            int fit = Math.Max(1, (int)((r.Height - 16) / lh));
            List<string> lines;
            lock (logLines) lines = logLines.Count == 0 ? new List<string> { T.Get("su_log_empty") } : new List<string>(logLines);
            int start = Math.Max(0, lines.Count - fit);
            using (var b = new SolidBrush(Color.FromArgb(210, 255, 255, 255)))
            using (var fmt = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter })
                for (int i = start; i < lines.Count; i++)
                    g.DrawString(lines[i], f, b, new RectangleF(r.X + 12, r.Y + 8 + (i - start) * lh, r.Width - 24, lh), fmt);
        }

        // ------------------------------------------------------------------ actions

        void SetFocus(int i) { if (focus != i) { focus = i; sounds.Play("move"); } }

        void ActivateFocus()
        {
            if (cur != 0 || mode == Mode.Busy) return;
            var t = Targets();
            if (focus < t.Count) t[focus]();
            Invalidate();
        }

        void Browse()
        {
            sounds.Play("select");
            using (var dlg = new FolderBrowserDialog { Description = T.Get("su_browse_desc"), SelectedPath = dir })
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    dir = dlg.SelectedPath;
                    if (canvas.Backdrop != null) canvas.Backdrop.Dispose();
                    canvas.Backdrop = GameArt.Backdrop(dir, H);
                }
            Invalidate();
        }

        public void RunInstall()
        {
            if (!Valid) { sounds.Play("back"); return; }
            if (!EnsureWritable("/install")) return;
            lastWasUpdate = Installer.IsInstalled(dir);
            removing = false;
            var o = new InstallOptions { DesktopShortcut = opts.DesktopShortcut, StartMenuShortcut = opts.StartMenuShortcut, LargeAddressAware = opts.LargeAddressAware, SkipIntro = opts.SkipIntro };
            var target = dir;
            Run(inst => inst.Install(target, o), Mode.Done);
        }

        void RunUninstall()
        {
            sounds.Play("select");
            if (MessageBox.Show(this, T.Get("su_uninstall_confirm"), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            if (!EnsureWritable("/uninstall")) return;
            removing = true;
            var target = dir;
            Run(inst => inst.Uninstall(target), Mode.Removed);
        }

        /// <summary>Folders under Program Files need admin rights: restart elevated for that folder.</summary>
        bool EnsureWritable(string verb)
        {
            if (Installer.CanWrite(dir)) return true;
            if (Installer.IsElevated())
            {
                MessageBox.Show(this, T.Get("err_nowrite", dir), Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            var args = verb + " /dir=\"" + dir + "\"" + (verb == "/install" ? Program.OptionArgs(opts) : "") + " /lang=" + (T.German ? "de" : "en");
            try
            {
                Process.Start(new ProcessStartInfo(Application.ExecutablePath, args) { Verb = "runas", UseShellExecute = true });
                Close();
            }
            catch (Exception) { }   // the user declined the UAC prompt
            return false;
        }

        /// <summary>Runs the installer on an STA thread (shortcuts use COM) and reports progress to the blade.</summary>
        void Run(Action<Installer> work, Mode whenDone)
        {
            mode = Mode.Busy;
            progress = 0;
            stepKey = "su_step_check";
            lock (logLines) logLines.Clear();
            Invalidate();
            var inst = new Installer(line => { lock (logLines) logLines.Add(line); RunOnUi(Invalidate); });
            inst.Progress = (key, f) => RunOnUi(() => { stepKey = key; progress = f; Invalidate(); });
            var th = new Thread(() =>
            {
                try
                {
                    work(inst);
                    RunOnUi(() => { mode = whenDone; focus = 0; check = null; sounds.Play("apply"); Invalidate(); });
                }
                catch (Exception ex)
                {
                    lock (logLines) logLines.Add("!! " + ex.Message);
                    RunOnUi(() => { mode = Mode.Failed; errorText = ex.Message; focus = 0; sounds.Play("back"); Invalidate(); });
                }
            });
            th.SetApartmentState(ApartmentState.STA);
            th.IsBackground = true;
            th.Start();
        }

        void RunOnUi(Action a)
        {
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(a); }
            catch (InvalidOperationException) { }
        }

        void OpenLauncher()
        {
            var launcher = Path.Combine(dir, Game.LauncherExe);
            if (File.Exists(launcher))
            {
                sounds.Play("play");
                Thread.Sleep(300);
                Process.Start(new ProcessStartInfo(launcher) { WorkingDirectory = Path.Combine(dir, Game.EngineDir), UseShellExecute = false });
            }
            Close();
        }

        void CloseWithSound()
        {
            if (mode == Mode.Busy) return;   // never close in the middle of an install
            sounds.Play("back");
            Thread.Sleep(120);
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (mode == Mode.Busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
            base.OnFormClosing(e);
        }

        // ------------------------------------------------------------------ navigation

        void SelectPage(int idx)
        {
            idx = Math.Max(0, Math.Min(1, idx));
            if (idx == cur) return;
            int old = cur;
            cur = idx;
            for (int i = 0; i < 2; i++)
                if (i < cur || (i == cur && old > cur)) edgeX[i] = TargetEdge(i);
            sounds.Play("page");
            animTimer.Start();
            Invalidate();
        }

        void OnAnimTick(object sender, EventArgs e)
        {
            bool moving = false;
            for (int i = 0; i < 2; i++)
            {
                float d = TargetEdge(i) - edgeX[i];
                if (Math.Abs(d) < 0.6f) edgeX[i] = TargetEdge(i);
                else { edgeX[i] += d * 0.3f; moving = true; }
            }
            if (!moving) animTimer.Stop();
            Invalidate();
        }

        void MoveFocus(int d)
        {
            if (cur != 0 || mode == Mode.Busy) return;
            int n = Targets().Count;
            int nf = Math.Max(0, Math.Min(n - 1, focus + d));
            if (nf != focus) { focus = nf; sounds.Play("move"); Invalidate(); }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Up: MoveFocus(-1); return true;
                case Keys.Down: MoveFocus(+1); return true;
                case Keys.Left:
                case Keys.Right:
                    if (mode == Mode.Ready && focus > 0 && focus < BigIndex) ActivateFocus();   // switches flip with left / right
                    return true;
                case Keys.Enter:
                case Keys.Space: ActivateFocus(); return true;
                case Keys.PageUp:
                case Keys.Q: SelectPage(0); return true;
                case Keys.PageDown:
                case Keys.E: SelectPage(1); return true;
                case Keys.Escape: CloseWithSound(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        Hit HitAt(Point pt)
        {
            var p = new PointF(pt.X / scale, pt.Y / scale);
            for (int i = hits.Count - 1; i >= 0; i--)
                if (hits[i].R.Contains(p)) return hits[i];
            return null;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            var h = HitAt(e.Location);
            if (h != null && h.OnClick != null) h.OnClick();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var h = HitAt(e.Location);
            Cursor = h != null && h.OnClick != null ? Cursors.Hand : Cursors.Default;
            string t = h != null ? h.Tip : null;
            if (t != shownTip)
            {
                shownTip = t;
                if (t == null) tip.Hide(this); else tip.Show(t, this, e.X + 12, e.Y + 22, 6000);
            }
        }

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
                ClientSize = new Size((int)Math.Round(W * scale), (int)Math.Round(H * scale));
                Invalidate();
                return;
            }
            base.WndProc(ref m);
        }

        void OnPadTick(object sender, EventArgs e)
        {
            var st = pads.Poll();
            if (pads.Kind != activePadKind) { activePadKind = pads.Kind; Invalidate(); }
            if (Form.ActiveForm != this) { prevButtons = st.Buttons; return; }
            ushort pressed = (ushort)(st.Buttons & ~prevButtons);
            prevButtons = st.Buttons;
            int ay = st.Has(Pads.DPadUp) || st.LY > 16000 ? -1 : (st.Has(Pads.DPadDown) || st.LY < -16000 ? 1 : 0);
            bool moveY = (ay != 0 && ay != prevAxisY) || (ay != 0 && DateTime.UtcNow >= nextRepeat);
            if (ay != prevAxisY) nextRepeat = DateTime.UtcNow.AddMilliseconds(400);
            else if (moveY) nextRepeat = DateTime.UtcNow.AddMilliseconds(110);
            prevAxisY = ay;
            if ((pressed & Pads.LB) != 0) SelectPage(0);
            if ((pressed & Pads.RB) != 0) SelectPage(1);
            if ((pressed & Pads.B) != 0) { CloseWithSound(); return; }
            if (moveY) MoveFocus(ay);
            if ((pressed & Pads.A) != 0) ActivateFocus();
        }

        PadKind GlyphKind() { return activePadKind != PadKind.None ? activePadKind : PadKind.Xbox; }

        // ------------------------------------------------------------------ /snapshot

        /// <summary>Test switch: renders every state (both pages) as PNG at the given scale without showing the window.</summary>
        public void SaveSnapshots(string folder, float sc)
        {
            Directory.CreateDirectory(folder);
            sounds.Enabled = false;
            activePadKind = PadKind.Xbox;
            Action<string> shot = name =>
            {
                for (int i = 0; i < 2; i++) edgeX[i] = TargetEdge(i);
                using (var bmp = new Bitmap((int)Math.Round(W * sc), (int)Math.Round(H * sc), PixelFormat.Format32bppArgb))
                {
                    bmp.SetResolution(96, 96);
                    using (var g = Graphics.FromImage(bmp)) { hits.Clear(); g.ScaleTransform(sc, sc); Render(g); }
                    bmp.Save(Path.Combine(folder, name + ".png"), ImageFormat.Png);
                }
            };
            mode = Mode.Ready; focus = 0; shot("setup-ready");
            focus = BigIndex; shot("setup-ready-button");
            mode = Mode.Busy; lastWasUpdate = Installed; progress = 0.45f; stepKey = "su_step_files"; shot("setup-busy");
            mode = Mode.Done; focus = 0; shot("setup-done");
            mode = Mode.Removed; shot("setup-removed");
            mode = Mode.Failed; errorText = T.Get("err_running"); shot("setup-failed");
            lock (logLines) { logLines.Clear(); logLines.AddRange(new[] { T.Get("log_update"), T.Get("log_copy", @"Engine\scripts\CoCHD.asi"), T.Get("log_keep", @"Engine\scripts\CoCHD.ini"), T.Get("log_icon"), T.Get("log_done") }); }
            cur = 1; mode = Mode.Done; shot("setup-log");
            cur = 0;
            var keep = dir;
            dir = @"C:\Games\Call of Cthulhu"; mode = Mode.Ready; focus = 0; check = null; shot("setup-ready-invalid");
            dir = keep; check = null;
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
                if (backBuffer != null) backBuffer.Dispose();
                if (canvas.Backdrop != null) canvas.Backdrop.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
