using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace CoCHD
{
    /// <summary>
    /// The HD icon, after the game's own look: the Deep One portrait of the GOG icon in a round, dark bronze frame
    /// and, from <see cref="TextFrom"/> px on, gold "CALL of CTHULHU" lettering across the lower part with a small
    /// superscript "HD" (drawn here, after the box logo). The setup builds it at install time from the player's own
    /// game (goggame-1189711155.ico, else the painting of the original launcher), so no game artwork is part of
    /// this project. Smaller sizes show the portrait alone.
    /// </summary>
    static class IconArt
    {
        public const int TextFrom = 96;
        public const string IconFile = "coc-hd.ico";
        const string LogoFont = "Palatino Linotype";
        static readonly int[] Sizes = { 16, 24, 32, 48, 64, 96, 128, 256 };

        // picture area of the GOG portrait (256 px): centre and radius inside its white ring
        const float GogCentre = 128f, GogRadius = 104f;
        // the face in the original launcher's painting (525 × 385), used when the GOG icon is missing
        const float PaintX = 166f, PaintY = 196f, PaintR = 92f;

        /// <summary>Writes _HDPatch\coc-hd.ico from the player's game. False if no picture was found.</summary>
        public static bool CreateFromGame(string gameDir, string icoPath)
        {
            using (var portrait = Portrait(gameDir, 768))
            {
                if (portrait == null) return false;
                const int n = 768;
                using (var logo = Compose(portrait, n, true))
                using (var plain = Compose(portrait, n, false))
                {
                    var frames = new Bitmap[Sizes.Length];
                    try
                    {
                        for (int i = 0; i < Sizes.Length; i++)
                            frames[i] = Scale(Sizes[i] >= TextFrom ? logo : plain, Sizes[i]);
                        Directory.CreateDirectory(Path.GetDirectoryName(icoPath));
                        WriteIco(icoPath, frames);
                    }
                    finally
                    {
                        foreach (var f in frames) if (f != null) f.Dispose();
                    }
                }
            }
            return true;
        }

        /// <summary>Round portrait (n × n, transparent outside the circle) from the GOG icon or the painting.</summary>
        public static Bitmap Portrait(string gameDir, int n)
        {
            RectangleF src;
            Bitmap pic = GameArt.GogPortrait(gameDir);
            if (pic != null) src = new RectangleF(GogCentre - GogRadius, GogCentre - GogRadius, GogRadius * 2, GogRadius * 2);
            else
            {
                pic = GameArt.Painting(gameDir);
                if (pic == null) return null;
                src = new RectangleF(PaintX - PaintR, PaintY - PaintR, PaintR * 2, PaintR * 2);
            }
            using (pic)
            {
                var bmp = new Bitmap(n, n, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                using (var clip = new GraphicsPath())
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    clip.AddEllipse(0, 0, n, n);
                    g.SetClip(clip);
                    g.DrawImage(pic, new RectangleF(0, 0, n, n), src, GraphicsUnit.Pixel);
                }
                return bmp;
            }
        }

        /// <summary>Square n × n icon picture: bronze-framed portrait, with or without the lettering.</summary>
        public static Bitmap Compose(Bitmap portrait, int n, bool withText)
        {
            var bmp = new Bitmap(n, n, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float rim = n * 0.045f, d = n - 2;
                var outer = new RectangleF(1, 1, d, d);
                var inner = RectangleF.Inflate(outer, -rim, -rim);
                g.DrawImage(portrait, inner);
                // a dark vignette inside the frame
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(inner);
                    using (var pg = new PathGradientBrush(path))
                    {
                        pg.CenterColor = Color.FromArgb(0, 0, 0, 0);
                        pg.SurroundColors = new[] { Color.FromArgb(150, 0, 0, 0) };
                        pg.FocusScales = new PointF(0.72f, 0.72f);
                        g.FillPath(pg, path);
                    }
                }
                // tarnished bronze frame with a thin highlight
                using (var ring = new GraphicsPath(FillMode.Alternate))
                {
                    ring.AddEllipse(outer);
                    ring.AddEllipse(inner);
                    using (var br = new LinearGradientBrush(new PointF(0, 0), new PointF(0, n), Color.White, Color.White))
                    {
                        br.InterpolationColors = new ColorBlend
                        {
                            Colors = new[] { Color.FromArgb(214, 176, 104), Color.FromArgb(126, 88, 38), Color.FromArgb(58, 38, 16), Color.FromArgb(150, 110, 52) },
                            Positions = new[] { 0f, 0.4f, 0.75f, 1f },
                        };
                        g.FillPath(br, ring);
                    }
                    using (var pen = new Pen(Color.FromArgb(200, 20, 12, 4), Math.Max(1, n / 256f)))
                    {
                        g.DrawEllipse(pen, outer);
                        g.DrawEllipse(pen, inner);
                    }
                }
                if (withText) DrawLogo(g, n);
            }
            return bmp;
        }

        /// <summary>"CALL of" over "CTHULHU" in gold with a dark edge, and a small "HD" up right.</summary>
        public static void DrawLogo(Graphics g, int n)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            FontFamily fam;
            try { fam = new FontFamily(LogoFont); }
            catch (ArgumentException) { fam = new FontFamily(System.Drawing.Text.GenericFontFamilies.Serif); }
            using (fam)
            using (var title = Line(fam, "CTHULHU", 100f, 1f, true))
            using (var call = Line(fam, "CALL", 100f, 2f, true))
            using (var of = Line(fam, "of", 100f, 1f, true))
            using (var hd = Line(fam, "HD", 100f, 2f, true))
            {
                float margin = n * 0.035f;
                var bt = title.GetBounds(); var bh = hd.GetBounds();
                float hdScale = 0.36f, hdGap = 0.05f * bt.Height;
                float usable = n - 2 * margin;
                float k = usable / (bt.Width + hdGap + bh.Width * hdScale);
                float titleTop = n * 0.60f;
                Fit(title, k, margin - bt.X * k, titleTop - bt.Y * k);
                bt = title.GetBounds();
                Fit(hd, k * hdScale, 0, 0);
                bh = hd.GetBounds();
                Fit(hd, 1, bt.Right + hdGap * k - bh.X, bt.Top - bh.Y - bt.Height * 0.04f);

                // "CALL of": smaller, left-aligned with the title, just above it ("of" lower-case and smaller still)
                var bc = call.GetBounds();
                float kc = bt.Height * 0.52f / bc.Height;
                Fit(call, kc, bt.Left - bc.X * kc, bt.Top - bt.Height * 0.66f - bc.Y * kc);
                bc = call.GetBounds();
                var bo = of.GetBounds();
                float ko = bt.Height * 0.40f / bo.Height;
                Fit(of, ko, bc.Right + bt.Height * 0.10f - bo.X * ko, bc.Bottom - bo.Height * ko - bo.Y * ko);

                // dark band behind the lettering so it reads on the portrait
                var band = RectangleF.Union(bt, call.GetBounds());
                band.Inflate(n * 0.03f, n * 0.03f);
                using (var bb = new LinearGradientBrush(new PointF(0, band.Top - n * 0.08f), new PointF(0, band.Bottom), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(170, 0, 0, 0)))
                using (var clip = new GraphicsPath())
                {
                    clip.AddEllipse(n * 0.045f, n * 0.045f, n * 0.91f, n * 0.91f);
                    var st = g.Save();
                    g.SetClip(clip);
                    g.FillRectangle(bb, 0, band.Top - n * 0.08f, n, n);
                    g.Restore(st);
                }
                foreach (var p in new[] { title, call, of, hd }) Edge(g, p, n);
                Gold(g, title); Gold(g, call); Gold(g, of);
                Gold(g, hd);
            }
        }

        static GraphicsPath Line(FontFamily fam, string text, float em, float tracking, bool bold)
        {
            var path = new GraphicsPath();
            float x = 0;
            using (var fmt = StringFormat.GenericTypographic)
                foreach (char ch in text)
                {
                    using (var gp = new GraphicsPath())
                    {
                        gp.AddString(ch.ToString(), fam, (int)(bold ? FontStyle.Bold : FontStyle.Regular), em, new PointF(0, 0), fmt);
                        var b = gp.GetBounds();
                        using (var m = new Matrix(1, 0, 0, 1, x - b.X, 0)) gp.Transform(m);
                        path.AddPath(gp, false);
                        x += b.Width + tracking;
                    }
                }
            return path;
        }

        static void Fit(GraphicsPath p, float k, float dx, float dy)
        {
            using (var m = new Matrix(k, 0, 0, k, dx, dy)) p.Transform(m);
        }

        /// <summary>Soft drop shadow and a dark brown outline, like the inked edge of the box lettering.</summary>
        static void Edge(Graphics g, GraphicsPath p, int n)
        {
            using (var sp = (GraphicsPath)p.Clone())
            {
                using (var m = new Matrix(1, 0, 0, 1, n * 0.004f, n * 0.008f)) sp.Transform(m);
                for (int i = 4; i >= 1; i--)
                    using (var pen = new Pen(Color.FromArgb(40, 0, 0, 0), n * 0.008f * i) { LineJoin = LineJoin.Round })
                        g.DrawPath(pen, sp);
            }
            using (var pen = new Pen(Color.FromArgb(255, 28, 16, 4), n * 0.012f) { LineJoin = LineJoin.Round })
                g.DrawPath(pen, p);
        }

        static void Gold(Graphics g, GraphicsPath p)
        {
            var r = p.GetBounds();
            using (var br = new LinearGradientBrush(new PointF(0, r.Top - 1), new PointF(0, r.Bottom + 1), Color.White, Color.White))
            {
                br.InterpolationColors = new ColorBlend
                {
                    Positions = new[] { 0f, 0.42f, 0.58f, 0.8f, 1f },
                    Colors = new[] { Color.FromArgb(252, 236, 170), Color.FromArgb(222, 170, 70), Color.FromArgb(150, 98, 28), Color.FromArgb(196, 146, 60), Color.FromArgb(236, 196, 110) },
                };
                g.FillPath(br, p);
            }
        }

        public static Bitmap Scale(Bitmap src, int size)
        {
            var dst = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(dst))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (var ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(src, new Rectangle(0, 0, size, size), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                }
            }
            return dst;
        }

        /// <summary>ICO with 32-bit BMP entries, 256 px as PNG (as Windows expects).</summary>
        public static void WriteIco(string path, Bitmap[] imgs)
        {
            var blobs = new byte[imgs.Length][];
            for (int i = 0; i < imgs.Length; i++)
                blobs[i] = imgs[i].Width >= 256 ? Png(imgs[i]) : Dib(imgs[i]);
            using (var ms = new MemoryStream())
            {
                using (var w = new BinaryWriter(ms, System.Text.Encoding.ASCII, true))
                {
                    w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)imgs.Length);
                    int off = 6 + 16 * imgs.Length;
                    for (int i = 0; i < imgs.Length; i++)
                    {
                        int s = imgs[i].Width;
                        w.Write((byte)(s >= 256 ? 0 : s)); w.Write((byte)(s >= 256 ? 0 : s));
                        w.Write((byte)0); w.Write((byte)0);
                        w.Write((ushort)1); w.Write((ushort)32);
                        w.Write(blobs[i].Length); w.Write(off);
                        off += blobs[i].Length;
                    }
                    foreach (var b in blobs) w.Write(b);
                }
                File.WriteAllBytes(path, ms.ToArray());
            }
        }

        static byte[] Png(Bitmap b) { using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); return ms.ToArray(); } }

        static byte[] Dib(Bitmap b)
        {
            int s = b.Width;
            int maskRow = ((s + 31) / 32) * 4;
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(40); w.Write(s); w.Write(s * 2); w.Write((ushort)1); w.Write((ushort)32);
                w.Write(0); w.Write(s * s * 4 + maskRow * s); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
                for (int y = s - 1; y >= 0; y--)
                    for (int x = 0; x < s; x++)
                    {
                        var c = b.GetPixel(x, y);
                        w.Write(c.B); w.Write(c.G); w.Write(c.R); w.Write(c.A);
                    }
                for (int y = s - 1; y >= 0; y--)
                {
                    var row = new byte[maskRow];
                    for (int x = 0; x < s; x++)
                        if (b.GetPixel(x, y).A == 0) row[x / 8] |= (byte)(0x80 >> (x % 8));
                    w.Write(row);
                }
                return ms.ToArray();
            }
        }
    }
}
