using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

namespace CoCHD
{
    /// <summary>The title banner of launcher and setup: game title in brass with a wet-floor reflection, an "HD"
    /// starburst, and a moonlit photo from the main menu (taken from the installed game, never shipped).</summary>
    static class Banner
    {
        /// <summary>One of the main menu's "engaging screens" (from the installed game), sea-green toned; null if none.</summary>
        public static Bitmap Load(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir))
                    return null;
                var screens = Directory.GetFiles(Path.Combine(dir, @"MainMenu\ENGAGINGSCREENS"), "*.dds");
                if (screens.Length == 0)
                    return null;
                var bmp = Dds.Load(screens[new Random().Next(screens.Length)]);
                if (bmp != null)
                    Dds.Tone(bmp);
                return bmp;
            }
            catch (Exception)
            {
                return null;
            }
        }

        static readonly Color Deep = Color.FromArgb(4, 21, 19);

        public static void Paint(Graphics g, Rectangle r, Bitmap photo, string tag)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (var b = new LinearGradientBrush(r, Color.FromArgb(17, 62, 52), Deep, LinearGradientMode.Vertical))
                g.FillRectangle(b, r);
            if (photo != null)
            {
                // the photograph on the right, faded into the sea on the left and at the bottom
                int w = r.Height * 3;
                var dst = new Rectangle(r.Right - w, r.Top, w, r.Height);
                // (its left half is transparent from Dds.Tone, so it melts into the sea)
                g.DrawImage(photo, dst, new Rectangle(0, photo.Height / 4, photo.Width, photo.Height / 2), GraphicsUnit.Pixel);
            }
            int fh = Theme.S(34);
            using (var fade = new LinearGradientBrush(new Rectangle(r.Left, r.Bottom - fh - 1, r.Width, fh + 2), Color.FromArgb(0, Deep), Color.FromArgb(220, Deep), LinearGradientMode.Vertical))
                g.FillRectangle(fade, r.Left, r.Bottom - fh, r.Width, fh);
            // gloss over the upper half
            using (var gloss = new LinearGradientBrush(new Rectangle(r.Left, r.Top, r.Width, r.Height / 2 + 1), Color.FromArgb(30, 255, 255, 255), Color.FromArgb(8, 255, 255, 255), LinearGradientMode.Vertical))
                g.FillRectangle(gloss, r.Left, r.Top, r.Width, r.Height / 2);

            // the title block is laid out for a 150-unit banner and shrinks with smaller ones
            float k = r.Height / (float)Theme.S(150);
            Func<float, float> s = v => Theme.S(v * k);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (var small = Theme.Display(11f * k, FontStyle.Regular))
            using (var big = Theme.Display(31f * k))
            using (var sub = Theme.Display(13f * k, FontStyle.Italic))
            using (var type = new Font("Tahoma", 9f * Math.Max(k, 0.85f), FontStyle.Bold))
            using (var brass = new SolidBrush(Theme.Brass))
            using (var aqua = new SolidBrush(Theme.AccentLight))
            using (var title = new GraphicsPath())
            {
                g.DrawString("C A L L   O F", small, brass, s(26), r.Top + s(12));

                float em = big.SizeInPoints * g.DpiY / 72f;
                title.AddString("CTHULHU", big.FontFamily, (int)FontStyle.Bold, em, new PointF(s(22), r.Top + s(22)), StringFormat.GenericTypographic);
                var tb = title.GetBounds();
                // reflection: the title mirrored under its baseline, fading out
                float axis = tb.Bottom + s(3);
                using (var mirror = (GraphicsPath)title.Clone())
                using (var flip = new Matrix(1, 0, 0, -1, 0, 2 * axis))
                {
                    mirror.Transform(flip);
                    var mb = mirror.GetBounds();
                    using (var fadeOut = new LinearGradientBrush(new RectangleF(mb.X, mb.Y - 1, mb.Width, mb.Height * 0.62f + 2), Color.FromArgb(95, 226, 194, 126), Color.FromArgb(0, 226, 194, 126), LinearGradientMode.Vertical))
                    {
                        var state = g.Save();
                        g.SetClip(new RectangleF(mb.X - 2, mb.Y, mb.Width + 4, mb.Height * 0.62f));
                        g.FillPath(fadeOut, mirror);
                        g.Restore(state);
                    }
                }
                using (var shadow = (GraphicsPath)title.Clone())
                using (var move = new Matrix(1, 0, 0, 1, Theme.S(1), Theme.S(2)))
                using (var dark = new SolidBrush(Color.FromArgb(200, 20, 12, 2)))
                {
                    shadow.Transform(move);
                    g.FillPath(dark, shadow);
                }
                using (var metal = new LinearGradientBrush(new RectangleF(tb.X, tb.Y - 1, tb.Width, tb.Height + 2), Color.White, Color.White, LinearGradientMode.Vertical))
                {
                    metal.InterpolationColors = new ColorBlend
                    {
                        Colors = new[] { Theme.Hex(0xfff6dc), Theme.Hex(0xe8cf98), Theme.Hex(0x8e6a2e), Theme.Hex(0xe2c27e), Theme.Hex(0xfff2cf) },
                        Positions = new[] { 0f, 0.42f, 0.52f, 0.74f, 1f },
                    };
                    g.FillPath(metal, title);
                }

                // "HD" starburst next to the title
                float cx = tb.Right + s(40), cy = tb.Top + s(6), ro = s(30), ri = s(23);
                using (var star = new GraphicsPath())
                {
                    var pts = new PointF[32];
                    for (int i = 0; i < pts.Length; i++)
                    {
                        double a = Math.PI * i / 16 - 12 * Math.PI / 180;
                        float rr = i % 2 == 0 ? ro : ri;
                        pts[i] = new PointF(cx + (float)Math.Cos(a) * rr, cy + (float)Math.Sin(a) * rr);
                    }
                    star.AddPolygon(pts);
                    using (var drop = (GraphicsPath)star.Clone())
                    using (var move = new Matrix(1, 0, 0, 1, Theme.S(1), Theme.S(3)))
                    using (var dark = new SolidBrush(Color.FromArgb(150, 0, 0, 0)))
                    {
                        drop.Transform(move);
                        g.FillPath(dark, drop);
                    }
                    Theme.FillGel(g, star, Theme.GelOrange, Color.FromArgb(90, 44, 0));
                }
                var st = g.Save();
                g.TranslateTransform(cx, cy);
                g.RotateTransform(-12);
                using (var hd = Theme.Ui(15f * k))
                using (var hdPath = new GraphicsPath())
                using (var white = new SolidBrush(Color.White))
                using (var edge = new Pen(Color.FromArgb(150, 70, 0), Math.Max(1f, Theme.Scale)))
                {
                    var fmt = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    hdPath.AddString("HD", hd.FontFamily, (int)FontStyle.Bold, hd.SizeInPoints * g.DpiY / 72f, new PointF(0, 0), fmt);
                    g.DrawPath(edge, hdPath);
                    g.FillPath(white, hdPath);
                }
                g.Restore(st);

                float subY = axis + tb.Height * 0.34f;
                g.DrawString("Dark Corners of the Earth", sub, brass, s(24), subY);
                float tx = s(24) + g.MeasureString("Dark Corners of the Earth", sub).Width + s(14);
                g.DrawString(tag, type, aqua, tx, subY + (sub.GetHeight(g) - type.GetHeight(g)) * 0.62f);
            }

            // glowing seam at the bottom: aqua - brass - aqua
            var seam = new Rectangle(r.Left, r.Bottom - Theme.S(2), r.Width, Theme.S(2));
            using (var b = new LinearGradientBrush(seam, Color.Black, Color.Black, LinearGradientMode.Horizontal))
            {
                b.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Color.FromArgb(0, Theme.Glow), Theme.Glow, Theme.Brass, Theme.Glow, Color.FromArgb(0, Theme.Glow) },
                    Positions = new[] { 0f, 0.2f, 0.5f, 0.8f, 1f },
                };
                g.FillRectangle(b, seam);
            }
            using (var b = new LinearGradientBrush(new Rectangle(r.Left, r.Bottom - Theme.S(12), r.Width, Theme.S(10) + 1), Color.FromArgb(0, Theme.Glow), Color.FromArgb(40, Theme.Glow), LinearGradientMode.Vertical))
                g.FillRectangle(b, r.Left, r.Bottom - Theme.S(12), r.Width, Theme.S(10));
        }
    }
}
