using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CoCHD
{
    /// <summary>
    /// "Abyss Gel": a 2005-style skin under water - deep sea-green glass, gel buttons with a hard gloss line
    /// across the middle, brass rims. Shared by launcher and setup.
    /// </summary>
    static class Theme
    {
        public static readonly Color Back = Color.FromArgb(7, 21, 18);
        public static readonly Color Panel = Color.FromArgb(12, 31, 27);
        public static readonly Color PanelLight = Color.FromArgb(20, 45, 39);
        public static readonly Color Border = Color.FromArgb(62, 122, 104);
        public static readonly Color Text = Color.FromArgb(230, 221, 196);
        public static readonly Color TextDim = Color.FromArgb(143, 179, 165);
        public static readonly Color Accent = Color.FromArgb(31, 154, 115);
        public static readonly Color AccentDark = Color.FromArgb(14, 37, 32);
        public static readonly Color AccentLight = Color.FromArgb(143, 240, 203);
        public static readonly Color Brass = Color.FromArgb(226, 194, 126);
        public static readonly Color Glow = Color.FromArgb(111, 209, 176);
        public static readonly Color Good = Color.FromArgb(143, 240, 203);
        public static readonly Color Warn = Color.FromArgb(245, 170, 80);
        public static readonly Color Ink = Color.FromArgb(4, 22, 15);

        public const string Credits = "Made by BockwurstWilly using Claude";

        // the system faces of 2005
        public static readonly Font Body = Pick(9f, FontStyle.Regular, "Verdana", "Tahoma");
        public static readonly Font Small = Pick(8f, FontStyle.Regular, "Verdana", "Tahoma");
        public static readonly Font Bold = Pick(9.5f, FontStyle.Bold, "Trebuchet MS", "Tahoma");
        public static readonly Font Type = Pick(8.5f, FontStyle.Bold, "Tahoma", "Verdana");

        static Font Pick(float size, FontStyle style, params string[] names)
        {
            foreach (var name in names)
            {
                using (var probe = new Font(name, size, style))
                    if (probe.Name == name)
                        return new Font(name, size, style);
            }
            return new Font(FontFamily.GenericSansSerif, size, style);
        }

        /// <summary>Trebuchet MS: navigation, buttons, page titles.</summary>
        public static Font Ui(float size, FontStyle style = FontStyle.Bold) { return Pick(size, style, "Trebuchet MS", "Tahoma"); }

        /// <summary>Serif display face for the game title (the period look of the game's journal).</summary>
        public static Font Display(float size, FontStyle style = FontStyle.Bold)
        {
            foreach (var name in new[] { "Palatino Linotype", "Book Antiqua", "Georgia" })
            {
                using (var probe = new Font(name, size, style))
                    if (probe.Name == name)
                        return new Font(name, size, style);
            }
            return new Font(FontFamily.GenericSerif, size, style);
        }

        public static Label Label(string text, Font font = null, Color? color = null)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Font = font ?? Body,
                ForeColor = color ?? Text,
                BackColor = Color.Transparent,
                UseMnemonic = false,
            };
        }

        public static RetroCombo Combo(int width)
        {
            return new RetroCombo { Width = width };
        }

        /// <summary>Screen DPI / 96: layouts are written for 96 DPI and scaled once after building.</summary>
        public static readonly float Scale = GetScale();

        static float GetScale()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
                return g.DpiX / 96f;
        }

        /// <summary>A size measured on screen (fonts are already DPI-sized) in 96-DPI layout units.</summary>
        public static int Unscaled(int px) { return (int)Math.Ceiling(px / Scale); }

        /// <summary>A 96-DPI layout value in screen pixels, for painting.</summary>
        public static int S(float v) { return (int)Math.Round(v * Scale); }

        public static CheckBox Check(string text)
        {
            return new RetroCheck { Text = text, Font = Body, ForeColor = Text, BackColor = Panel };
        }

        /// <summary>A gel button; primary = the orange one that starts something (SPIELEN, Installieren).</summary>
        public static RetroButton Button(string text, bool primary = false)
        {
            return new RetroButton { Text = text, Play = primary, Font = primary ? Display(12f) : Bold };
        }

        /// <summary>
        /// Layouts are written in 96-DPI pixels. Fonts (in points) already follow the system DPI, so only
        /// bounds need scaling; done once, explicitly, after the form is built.
        /// </summary>
        public static void ScaleToDpi(Form form)
        {
            if (Math.Abs(Scale - 1f) > 0.005f)
                form.Scale(new SizeF(Scale, Scale));
        }

        public static Label CreditsLabel(Point location)
        {
            var l = Label(Credits, Small, TextDim);
            l.Location = location;
            return l;
        }

        /// <summary>A grooved divider: a dark line with a faint lit line under it.</summary>
        public static void Rule(Graphics g, int x0, int x1, int y)
        {
            using (var p = new Pen(Color.FromArgb(200, 0, 0, 0)))
                g.DrawLine(p, x0, y, x1, y);
            using (var b = new LinearGradientBrush(new Rectangle(x0, y + 1, Math.Max(1, x1 - x0), 1), Color.FromArgb(150, Brass), Color.FromArgb(0, Glow), LinearGradientMode.Horizontal))
                g.FillRectangle(b, x0, y + 1, x1 - x0, 1);
        }

        // ---- gel painting ---------------------------------------------------------------------------

        public struct GelColors
        {
            public Color T0, T1, B0, B1, Edge;
            public GelColors(int t0, int t1, int b0, int b1, int edge)
            {
                T0 = Hex(t0); T1 = Hex(t1); B0 = Hex(b0); B1 = Hex(b1); Edge = Hex(edge);
            }
        }

        public static Color Hex(int v) { return Color.FromArgb(255, (v >> 16) & 255, (v >> 8) & 255, v & 255); }

        public static readonly GelColors GelDark = new GelColors(0x2e564c, 0x1a3b33, 0x0e2520, 0x183830, 0x3e7a68);
        public static readonly GelColors GelDarkHot = new GelColors(0x3d6e62, 0x24493f, 0x13302a, 0x21463d, 0x5e9585);
        public static readonly GelColors GelAqua = new GelColors(0xa3f3d6, 0x45c49a, 0x1f9a73, 0x4fd4a6, 0xe2c27e);
        public static readonly GelColors GelOrange = new GelColors(0xffd08a, 0xf59a2a, 0xe07800, 0xffab45, 0x9a4c00);
        public static readonly GelColors GelAmber = new GelColors(0x6a4a1c, 0x55380f, 0x432b08, 0x5c3f14, 0xc9944a);
        public static readonly GelColors GelField = new GelColors(0x24443c, 0x152d27, 0x0a1d19, 0x132b25, 0x4f9c84);
        public static readonly GelColors GelBrass = new GelColors(0xfff2cf, 0xe2c27e, 0xb08a45, 0xe8cf98, 0x5a4316);
        public static readonly GelColors GelPewter = new GelColors(0xcfd6d4, 0x9aa6a3, 0x7e8a87, 0xb4bebb, 0x3b4643);
        public static readonly GelColors GelTitle = new GelColors(0x4a9a83, 0x22604f, 0x123f33, 0x1e5b4b, 0x6fd1b0);
        public static readonly GelColors GelGreen = new GelColors(0xa8f08a, 0x4fbf2e, 0x35a116, 0x6fd84b, 0x1d5e0c);
        public static readonly GelColors GelRed = new GelColors(0xffb3a8, 0xe8462e, 0xc42a12, 0xf06a50, 0x6a1408);
        public static readonly GelColors GelBlue = new GelColors(0xa8d4ff, 0x2f86e8, 0x1666c4, 0x4fa0f0, 0x0c3a78);
        public static readonly GelColors GelYellow = new GelColors(0xfff2a0, 0xf2c500, 0xd6a800, 0xffd84a, 0x6a5200);
        public static readonly GelColors GelGrey = new GelColors(0x9aa5a3, 0x5d6866, 0x434c4a, 0x6b7775, 0x111414);
        public static readonly GelColors GelSony = new GelColors(0x5a6270, 0x2c323c, 0x1a1f27, 0x353c48, 0x0a0c10);

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d < 2)
            {
                p.AddRectangle(r);
                return p;
            }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>Fills a shape with the gel look: two gradients split hard in the middle, edge, light line on top.</summary>
        public static void FillGel(Graphics g, GraphicsPath path, GelColors c, Color? edge = null, bool dim = false)
        {
            var r = path.GetBounds();
            if (r.Width < 1 || r.Height < 1)
                return;
            var sm = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var state = g.Save();
            g.SetClip(path, CombineMode.Intersect);
            float half = r.Height / 2f;
            using (var top = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, half + 2), c.T0, c.T1, LinearGradientMode.Vertical))
                g.FillRectangle(top, r.X - 1, r.Y - 1, r.Width + 2, half + 1);
            using (var bot = new LinearGradientBrush(new RectangleF(r.X, r.Y + half - 1, r.Width, half + 2), c.B0, c.B1, LinearGradientMode.Vertical))
                g.FillRectangle(bot, r.X - 1, r.Y + half, r.Width + 2, half + 1);
            if (dim)
                using (var b = new SolidBrush(Color.FromArgb(150, Back)))
                    g.FillRectangle(b, r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2);
            // the light edge just under the top
            using (var p = new Pen(Color.FromArgb(dim ? 30 : 90, 255, 255, 255), Math.Max(1f, Scale)))
                g.DrawLine(p, r.X + r.Height * 0.4f, r.Y + Math.Max(1.5f, Scale * 1.5f), r.Right - r.Height * 0.4f, r.Y + Math.Max(1.5f, Scale * 1.5f));
            g.Restore(state);
            using (var p = new Pen(edge ?? c.Edge, Math.Max(1f, Scale)))
                g.DrawPath(p, path);
            g.SmoothingMode = sm;
        }

        public static void Gel(Graphics g, RectangleF r, float radius, GelColors c, Color? edge = null, bool dim = false)
        {
            using (var path = Round(r, radius))
                FillGel(g, path, c, edge, dim);
        }

        /// <summary>A pill filling the control (radius = half the height), inset so the edge stays inside.</summary>
        public static RectangleF Inner(Control c, float inset = 1f)
        {
            float i = Math.Max(1f, inset * Scale);
            return new RectangleF(i - 0.5f, i - 0.5f, c.Width - 2 * i, c.Height - 2 * i);
        }

        /// <summary>Text on gel: a 1-px shadow (dark above on dark gel, light below on light gel).</summary>
        public static void GelText(Graphics g, string text, Font f, Rectangle r, Color color, Color shadow, int dy,
                                   TextFormatFlags align = TextFormatFlags.HorizontalCenter)
        {
            var flags = align | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            var sh = r;
            sh.Offset(0, dy);
            TextRenderer.DrawText(g, text, f, sh, shadow, flags);
            TextRenderer.DrawText(g, text, f, r, color, flags);
        }

        /// <summary>An air bubble: glassy ring with a bright spot up left.</summary>
        public static void Bubble(Graphics g, float cx, float cy, float rad)
        {
            var r = new RectangleF(cx - rad, cy - rad, rad * 2, rad * 2);
            var sm = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(r);
                using (var b = new PathGradientBrush(path))
                {
                    b.CenterPoint = new PointF(cx - rad * 0.3f, cy - rad * 0.4f);
                    b.CenterColor = Color.FromArgb(130, 255, 255, 255);
                    b.SurroundColors = new[] { Color.FromArgb(14, 160, 255, 220) };
                    g.FillPath(b, path);
                }
                using (var p = new Pen(Color.FromArgb(80, 180, 255, 225)))
                    g.DrawPath(p, path);
            }
            g.SmoothingMode = sm;
        }
    }

    /// <summary>Gel pill button. Primary = the active page (aqua), Play = the orange start button.</summary>
    class RetroButton : Control
    {
        bool hover, down;
        public bool Primary { get; set; }
        public bool Play { get; set; }

        public RetroButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            Size = new Size(120, 32);
            BackColor = Color.Transparent;
            ForeColor = Theme.Text;
            Font = Theme.Bold;
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public void PerformClick() { if (Enabled) OnClick(EventArgs.Empty); }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
                OnClick(EventArgs.Empty);
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var r = Theme.Inner(this, Focused ? 2f : 1f);
            var c = Play ? Theme.GelOrange : Primary ? Theme.GelAqua : hover || Focused ? Theme.GelDarkHot : Theme.GelDark;
            Color? edge = Focused ? Theme.Brass : (Color?)null;
            if (Focused)
            {
                // a soft brass halo around the button with the focus
                using (var halo = Theme.Round(Theme.Inner(this, 0.5f), Height / 2f))
                using (var p = new Pen(Color.FromArgb(90, Theme.Brass), Math.Max(2f, Theme.Scale * 2)))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.DrawPath(p, halo);
                }
            }
            Theme.Gel(g, r, r.Height / 2f, c, edge, !Enabled);
            var tr = ClientRectangle;
            if (down)
                tr.Offset(0, 1);
            if (!Enabled)
                Theme.GelText(g, Text, Font, tr, Theme.TextDim, Theme.Back, -1);
            else if (Play)
                Theme.GelText(g, Text, Font, tr, Color.White, Color.FromArgb(110, 52, 0), -1);
            else if (Primary)
                Theme.GelText(g, Text, Font, tr, Theme.Ink, Color.FromArgb(200, 247, 228), 1);
            else
                Theme.GelText(g, Text, Font, tr, Theme.Text, Color.Black, -1);
        }
    }

    /// <summary>Image scaled with high-quality bicubic filtering (PictureBox scales crudely).</summary>
    class ImageBox : Control
    {
        readonly Image image;

        public ImageBox(Image image)
        {
            this.image = image;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(BackColor))
                g.FillRectangle(b, ClientRectangle);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float scale = Math.Min((float)Width / image.Width, (float)Height / image.Height);
            float w = image.Width * scale, h = image.Height * scale;
            g.DrawImage(image, (Width - w) / 2, (Height - h) / 2, w, h);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                image.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>Check box with a small gel box (setup).</summary>
    class RetroCheck : CheckBox
    {
        public RetroCheck()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            AutoSize = false;
            Cursor = Cursors.Hand;
        }

        int Box { get { return Font.Height + 2; } }

        protected override void OnParentChanged(EventArgs e) { if (Parent != null) BackColor = Parent.BackColor; base.OnParentChanged(e); }

        // the size follows the (already DPI-sized) font; DPI scaling must only move the box
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            base.ScaleControl(factor, specified & BoundsSpecified.Location);
        }

        protected override void OnTextChanged(EventArgs e) { FitSize(); base.OnTextChanged(e); }
        protected override void OnFontChanged(EventArgs e) { FitSize(); base.OnFontChanged(e); }

        void FitSize()
        {
            var t = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPrefix);
            Size = new Size(Box + 10 + t.Width + 4, Math.Max(Box, t.Height) + 4);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var bg = new SolidBrush(BackColor))
                g.FillRectangle(bg, ClientRectangle);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int y = (Height - Box) / 2;
            var r = new RectangleF(1, y, Box - 2, Box - 2);
            Theme.Gel(g, r, Box / 4f, Checked ? Theme.GelAqua : Theme.GelField, Focused ? Theme.Brass : (Color?)null, !Enabled);
            if (Checked)
            {
                using (var p = new Pen(Theme.Ink, Math.Max(2f, Box / 7f)))
                {
                    p.StartCap = p.EndCap = LineCap.Round;
                    g.DrawLines(p, new[]
                    {
                        new PointF(r.Left + r.Width * 0.24f, r.Top + r.Height * 0.52f),
                        new PointF(r.Left + r.Width * 0.43f, r.Top + r.Height * 0.72f),
                        new PointF(r.Left + r.Width * 0.78f, r.Top + r.Height * 0.30f),
                    });
                }
            }
            TextRenderer.DrawText(g, Text, Font, new Point(Box + 10, (Height - TextRenderer.MeasureText(Text, Font).Height) / 2),
                Enabled ? ForeColor : Theme.TextDim, TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>On / off switch: a gel pill with a knob and the state as a word.</summary>
    class RetroToggle : CheckBox
    {
        public RetroToggle()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.SupportsTransparentBackColor, true);
            // ButtonBase paints "opaque" (no background pass): without this the parent's glass is never
            // painted under the pill and old pixels stay around its corners
            SetStyle(ControlStyles.Opaque, false);
            AutoSize = false;
            BackColor = Color.Transparent;
            Size = new Size(76, 26);
            Cursor = Cursors.Hand;
            Font = Theme.Type;
        }

        protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) Checked = false;
            if (e.KeyCode == Keys.Right) Checked = true;
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = Theme.Inner(this);
            float rad = r.Height / 2f;
            if (Checked)
            {
                Theme.Gel(g, r, rad, Theme.GelAqua, Theme.Glow, !Enabled);
            }
            else
            {
                using (var path = Theme.Round(r, rad))
                {
                    using (var b = new LinearGradientBrush(r, Theme.Hex(0x081512), Theme.Hex(0x10241f), LinearGradientMode.Vertical))
                        g.FillPath(b, path);
                    using (var p = new Pen(Theme.Hex(0x2f5248), Math.Max(1f, Theme.Scale)))
                        g.DrawPath(p, path);
                }
            }
            float k = r.Height - Theme.S(4);
            var knob = new RectangleF(Checked ? r.Right - k - Theme.S(2) : r.X + Theme.S(2), r.Y + Theme.S(2), k, k);
            Theme.Gel(g, knob, k / 2f, Checked ? Theme.GelBrass : Theme.GelPewter, null, !Enabled);
            var word = Checked ? T.Get("tg_on") : T.Get("tg_off");
            var tr = Rectangle.Round(Checked ? new RectangleF(r.X, r.Y, r.Width - k - Theme.S(2), r.Height)
                                             : new RectangleF(knob.Right, r.Y, r.Right - knob.Right, r.Height));
            if (Checked)
                Theme.GelText(g, word, Font, tr, Enabled ? Theme.Ink : Theme.TextDim, Color.FromArgb(180, 240, 215), 1);
            else
                TextRenderer.DrawText(g, word, Font, tr, Theme.TextDim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>
    /// Selection field: a gel pill with an aqua orb; click or Enter opens the list, arrow keys step through it.
    /// (The stock ComboBox keeps a light frame under visual styles.)
    /// </summary>
    class RetroCombo : Control
    {
        public readonly List<object> Items = new List<object>();
        int index = -1;
        bool hover;
        public event EventHandler SelectedIndexChanged;

        public RetroCombo()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
            ForeColor = Theme.Text;
            Font = Theme.Body;
            Size = new Size(300, 28);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public int SelectedIndex
        {
            get { return index; }
            set
            {
                int v = Items.Count == 0 ? -1 : Math.Max(-1, Math.Min(Items.Count - 1, value));
                if (v == index)
                    return;
                index = v;
                Invalidate();
                if (SelectedIndexChanged != null)
                    SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        public object SelectedItem
        {
            get { return index >= 0 && index < Items.Count ? Items[index] : null; }
            set { SelectedIndex = Items.IndexOf(value); }
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override bool IsInputKey(Keys k)
        {
            return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Up) { Step(-1); e.Handled = true; }
            else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Down) { Step(1); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space || e.KeyCode == Keys.F4) { Open(); e.Handled = true; }
            base.OnKeyDown(e);
        }

        public void Step(int d)
        {
            if (Enabled && Items.Count > 0)
                SelectedIndex = Math.Max(0, Math.Min(Items.Count - 1, index + d));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                Focus();
                Open();
            }
            base.OnMouseDown(e);
        }

        public void Open()
        {
            if (!Enabled || Items.Count == 0)
                return;
            var list = new ListBox
            {
                BorderStyle = BorderStyle.None,
                DrawMode = DrawMode.OwnerDrawFixed,
                Font = Font,
                ItemHeight = Font.Height + Theme.S(8),
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                IntegralHeight = false,
            };
            foreach (var item in Items)
                list.Items.Add(item);
            list.SelectedIndex = index;
            list.Size = new Size(Width - 2, Math.Min(Items.Count, 12) * list.ItemHeight);
            list.DrawItem += (o, e) =>
            {
                if (e.Index < 0)
                    return;
                bool sel = (e.State & DrawItemState.Selected) != 0;
                if (sel)
                    Theme.Gel(e.Graphics, new RectangleF(e.Bounds.X + 1, e.Bounds.Y + 1, e.Bounds.Width - 3, e.Bounds.Height - 2), Theme.S(5), Theme.GelAqua, Theme.Glow);
                else
                    using (var b = new SolidBrush(e.Index % 2 == 0 ? Theme.Panel : Theme.PanelLight))
                        e.Graphics.FillRectangle(b, e.Bounds);
                TextRenderer.DrawText(e.Graphics, list.Items[e.Index].ToString(), Font,
                    new Rectangle(e.Bounds.X + Theme.S(10), e.Bounds.Y, e.Bounds.Width - Theme.S(12), e.Bounds.Height),
                    sel ? Theme.Ink : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
            var frame = new Panel { Padding = new Padding(1), BackColor = Theme.Brass, Size = new Size(list.Width + 2, list.Height + 2) };
            list.Dock = DockStyle.Fill;
            frame.Controls.Add(list);
            var host = new ToolStripControlHost(frame) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = frame.Size };
            var drop = new ToolStripDropDown { Padding = Padding.Empty, AutoClose = true };
            drop.Items.Add(host);
            list.MouseMove += (o, e) =>
            {
                int i = list.IndexFromPoint(e.Location);
                if (i >= 0 && i != list.SelectedIndex)
                    list.SelectedIndex = i;
            };
            list.MouseClick += (o, e) =>
            {
                int i = list.IndexFromPoint(e.Location);
                drop.Close();
                if (i >= 0)
                    SelectedIndex = i;
            };
            list.KeyDown += (o, e) =>
            {
                if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
                {
                    int i = list.SelectedIndex;
                    drop.Close();
                    if (i >= 0)
                        SelectedIndex = i;
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    drop.Close();
                    e.Handled = true;
                }
            };
            drop.Closed += (o, e) => BeginInvoke(new Action(() => { drop.Dispose(); if (!IsDisposed) Focus(); }));
            drop.Show(this, new Point(1, Height));
            list.Focus();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var r = Theme.Inner(this);
            Theme.Gel(g, r, r.Height / 2f, Theme.GelField, Focused ? Theme.Brass : hover ? Theme.Glow : (Color?)null, !Enabled);
            // the orb on the right with a chevron
            float d = r.Height - Theme.S(6);
            var orb = new RectangleF(r.Right - d - Theme.S(3), r.Y + Theme.S(3), d, d);
            Theme.Gel(g, orb, d / 2f, Theme.GelAqua, Theme.Brass, !Enabled);
            using (var p = new Pen(Theme.Ink, Math.Max(1.6f, Theme.Scale * 1.8f)))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                float cx = orb.X + d / 2f, cy = orb.Y + d / 2f + d * 0.06f, w = d * 0.2f;
                g.DrawLines(p, new[] { new PointF(cx - w, cy - w / 2), new PointF(cx, cy + w / 2), new PointF(cx + w, cy - w / 2) });
            }
            var item = SelectedItem;
            if (item != null)
                TextRenderer.DrawText(g, item.ToString(), Font,
                    new Rectangle((int)r.X + Theme.S(12), 0, (int)(orb.X - r.X - Theme.S(16)), Height),
                    Enabled ? Theme.Text : Theme.TextDim, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>Horizontal value slider: a dark groove, an aqua gel fill and a brass knob.</summary>
    class RetroSlider : Control
    {
        int value, minimum, maximum = 100;
        bool dragging;
        public event EventHandler ValueChanged;

        public RetroSlider()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            Size = new Size(260, 26);
            BackColor = Color.Transparent;
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        public int Minimum { get { return minimum; } set { minimum = value; Value = this.value; } }
        public int Maximum { get { return maximum; } set { maximum = value; Value = this.value; } }

        public int Value
        {
            get { return value; }
            set
            {
                int v = Math.Max(minimum, Math.Min(maximum, value));
                if (v == this.value)
                    return;
                this.value = v;
                Invalidate();
                if (ValueChanged != null)
                    ValueChanged(this, EventArgs.Empty);
            }
        }

        int Track0 { get { return Height / 2; } }
        int Track1 { get { return Width - Height / 2 - 1; } }

        void SetFromX(int x)
        {
            float t = (float)(x - Track0) / (Track1 - Track0);
            Value = minimum + (int)Math.Round(t * (maximum - minimum));
        }

        protected override void OnMouseDown(MouseEventArgs e) { Focus(); dragging = true; SetFromX(e.X); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (dragging) SetFromX(e.X); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { dragging = false; base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override bool IsInputKey(Keys k)
        {
            return k == Keys.Left || k == Keys.Right || base.IsInputKey(k);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) Value--;
            if (e.KeyCode == Keys.Right) Value++;
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float cy = Height / 2f, th = Theme.S(8);
            float t = maximum == minimum ? 0 : (float)(value - minimum) / (maximum - minimum);
            float x = Track0 + t * (Track1 - Track0);
            var groove = new RectangleF(Track0 - th / 2, cy - th / 2, Track1 - Track0 + th, th);
            using (var path = Theme.Round(groove, th / 2))
            {
                using (var b = new LinearGradientBrush(groove, Theme.Hex(0x050f0d), Theme.Hex(0x10241f), LinearGradientMode.Vertical))
                    g.FillPath(b, path);
                using (var p = new Pen(Theme.Hex(0x2f5248)))
                    g.DrawPath(p, path);
            }
            if (x - groove.X > th)
                Theme.Gel(g, new RectangleF(groove.X, groove.Y, x - groove.X, th), th / 2, Theme.GelAqua, Theme.Glow, !Enabled);
            float k = Height - Theme.S(4);
            Theme.Gel(g, new RectangleF(x - k / 2, cy - k / 2, k, k), k / 2, Theme.GelBrass, Focused ? Theme.Text : (Color?)null, !Enabled);
        }
    }

    /// <summary>A panel of frosted sea glass; paints over whatever lies behind it (transparent background).</summary>
    class GlassPanel : Panel
    {
        public Action<Graphics, GlassPanel> Extra { get; set; }

        public GlassPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Theme.Round(r, Theme.S(12)))
            {
                using (var b = new LinearGradientBrush(new RectangleF(0, 0, Width + 1, Height + 1), Color.FromArgb(28, 130, 240, 200), Color.FromArgb(6, 130, 240, 200), LinearGradientMode.ForwardDiagonal))
                    g.FillPath(b, path);
                var state = g.Save();
                g.SetClip(path, CombineMode.Intersect);
                int hh = Theme.S(56);
                using (var b = new LinearGradientBrush(new Rectangle(0, 0, Width, hh + 1), Color.FromArgb(16, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Vertical))
                    g.FillRectangle(b, 0, 0, Width, hh);
                if (Extra != null)
                    Extra(g, this);
                g.Restore(state);
                using (var p = new Pen(Color.FromArgb(72, 140, 240, 200)))
                    g.DrawPath(p, path);
                using (var p = new Pen(Color.FromArgb(34, 255, 255, 255)))
                    g.DrawLine(p, Theme.S(12), 1.5f, Width - Theme.S(12), 1.5f);
            }
        }
    }

    /// <summary>One setting: a transparent row that lights up in amber gel while it holds the focus.</summary>
    class RowPanel : Panel
    {
        bool lit;

        public RowPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
        }

        public bool Lit
        {
            get { return lit; }
            set
            {
                if (lit == value)
                    return;
                lit = value;
                foreach (Control c in Controls)
                    if (c is Label && c.Tag == null)
                        c.ForeColor = lit ? Color.FromArgb(255, 243, 220) : Theme.Text;
                Invalidate(true);
            }
        }

        protected override void OnEnter(EventArgs e) { Lit = true; base.OnEnter(e); }
        protected override void OnLeave(EventArgs e) { Lit = false; base.OnLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (!lit)
                return;
            var g = e.Graphics;
            Theme.Gel(g, Theme.Inner(this), Theme.S(8), Theme.GelAmber);
            Theme.Gel(g, new RectangleF(Theme.S(1), Theme.S(6), Theme.S(5), Height - Theme.S(12)), Theme.S(2.5f), Theme.GelAqua, Theme.Glow);
        }
    }

    /// <summary>Controller button symbols, drawn: Xbox 360 gel buttons or PlayStation symbols, following the pad.</summary>
    class GlyphIcon : Control
    {
        string[] keys = new string[0];
        string kind = "xbox";

        public GlyphIcon()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        public string[] Keys { get { return keys; } set { keys = value ?? new string[0]; FitWidth(); Invalidate(); } }
        public string Kind { get { return kind; } set { if (kind != value) { kind = value; FitWidth(); Invalidate(); } } }

        static readonly Dictionary<string, string[]> Words = new Dictionary<string, string[]>
        {
            // key: xbox word, playstation word
            { "lb", new[] { "LB", "L1" } }, { "rb", new[] { "RB", "R1" } },
            { "start", new[] { "START", "OPTIONS" } }, { "back", new[] { "BACK", "SHARE" } },
        };

        static bool Round(string key) { return key == "a" || key == "b" || key == "x" || key == "y"; }

        Font WordFont(float h) { return new Font("Tahoma", Math.Max(6f, h * 0.42f), FontStyle.Bold, GraphicsUnit.Pixel); }

        float KeyWidth(string key, float h)
        {
            if (Round(key))
                return h;
            using (var f = WordFont(h))
                return TextRenderer.MeasureText(Words[key][kind == "ps" ? 1 : 0], f).Width + h * 0.5f;
        }

        void FitWidth()
        {
            if (Height <= 0)
                return;
            float w = 0, gap = Height * 0.18f;
            foreach (var k in keys)
                w += KeyWidth(k, Height) + gap;
            Width = Math.Max(1, (int)Math.Ceiling(w - gap) + 1);
        }

        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); }

        public void Refit() { FitWidth(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float h = Height - 1, x = 0, gap = Height * 0.18f;
            foreach (var key in keys)
            {
                float w = KeyWidth(key, h);
                Draw(g, key, new RectangleF(x, 0, w, h));
                x += w + gap;
            }
        }

        void Draw(Graphics g, string key, RectangleF r)
        {
            bool ps = kind == "ps";
            if (!Round(key))
            {
                var pill = new RectangleF(r.X, r.Y + r.Height * 0.14f, r.Width, r.Height * 0.72f);
                Theme.Gel(g, pill, pill.Height / 2f, ps ? Theme.GelSony : Theme.GelGrey);
                using (var f = WordFont(r.Height))
                    Theme.GelText(g, Words[key][ps ? 1 : 0], f, Rectangle.Round(pill), Color.White, Color.Black, -1);
                return;
            }
            if (!ps)
            {
                var c = key == "a" ? Theme.GelGreen : key == "b" ? Theme.GelRed : key == "x" ? Theme.GelBlue : Theme.GelYellow;
                Theme.Gel(g, r, r.Height / 2f, c);
                using (var f = new Font("Tahoma", r.Height * 0.52f, FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    var tr = Rectangle.Round(r);
                    if (key == "y")
                        Theme.GelText(g, "Y", f, tr, Color.FromArgb(58, 42, 0), Color.FromArgb(255, 245, 190), 1);
                    else
                        Theme.GelText(g, key.ToUpperInvariant(), f, tr, Color.White, Color.FromArgb(40, 40, 40), -1);
                }
                return;
            }
            Theme.Gel(g, r, r.Height / 2f, Theme.GelSony);
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, s = r.Height * 0.2f;
            using (var p = new Pen(Color.White, Math.Max(1.4f, r.Height * 0.09f)))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                if (key == "a") { p.Color = Color.FromArgb(150, 190, 255); g.DrawLine(p, cx - s, cy - s, cx + s, cy + s); g.DrawLine(p, cx - s, cy + s, cx + s, cy - s); }
                else if (key == "b") { p.Color = Color.FromArgb(255, 110, 110); g.DrawEllipse(p, cx - s, cy - s, 2 * s, 2 * s); }
                else if (key == "x") { p.Color = Color.FromArgb(255, 150, 215); g.DrawRectangle(p, cx - s, cy - s, 2 * s, 2 * s); }
                else { p.Color = Color.FromArgb(80, 230, 180); g.DrawPolygon(p, new[] { new PointF(cx, cy - s * 1.1f), new PointF(cx + s * 1.1f, cy + s * 0.8f), new PointF(cx - s * 1.1f, cy + s * 0.8f) }); }
            }
        }
    }
}
