using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace CoCHD
{
    /// <summary>
    /// Pictures read from the player's own installation at run time, so the patch ships no game artwork:
    /// the painting of the original launcher (bitmap 138 in CoCDCoTELauncher.exe, kept in the backup once the HD
    /// launcher replaces it) and the portrait of the GOG icon (goggame-1189711155.ico).
    /// </summary>
    static class GameArt
    {
        const int PaintingId = 138;
        /// <summary>Part of the 525 × 385 painting that shows the picture (right of it is the original's settings panel).</summary>
        static readonly Rectangle PaintingPart = new Rectangle(0, 0, 258, 385);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryEx(string file, IntPtr reserved, uint flags);
        [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr module);
        [DllImport("kernel32.dll")] static extern IntPtr FindResource(IntPtr module, IntPtr name, IntPtr type);
        [DllImport("kernel32.dll")] static extern IntPtr LoadResource(IntPtr module, IntPtr res);
        [DllImport("kernel32.dll")] static extern IntPtr LockResource(IntPtr data);
        [DllImport("kernel32.dll")] static extern uint SizeofResource(IntPtr module, IntPtr res);

        /// <summary>The original launcher's painting (525 × 385), or null.</summary>
        public static Bitmap Painting(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            foreach (var exe in new[] { Path.Combine(dir, Game.BackupDir, Game.LauncherExe), Path.Combine(dir, Game.LauncherExe) })
            {
                var bmp = ResourceBitmap(exe, PaintingId);
                if (bmp != null) return bmp;
            }
            return null;
        }

        static Bitmap ResourceBitmap(string exe, int id)
        {
            if (!File.Exists(exe)) return null;
            const uint AsDataFile = 0x02, AsImageResource = 0x20;
            var mod = LoadLibraryEx(exe, IntPtr.Zero, AsDataFile | AsImageResource);
            if (mod == IntPtr.Zero) return null;
            try
            {
                var res = FindResource(mod, new IntPtr(id), new IntPtr(2));   // RT_BITMAP
                if (res == IntPtr.Zero) return null;
                uint size = SizeofResource(mod, res);
                var ptr = LockResource(LoadResource(mod, res));
                if (ptr == IntPtr.Zero || size < 40) return null;
                var dib = new byte[size];
                Marshal.Copy(ptr, dib, 0, (int)size);
                // a BMP file is the DIB with a 14-byte file header in front
                int headerSize = BitConverter.ToInt32(dib, 0), bpp = BitConverter.ToInt16(dib, 14), colours = BitConverter.ToInt32(dib, 32);
                if (bpp <= 8 && colours == 0) colours = 1 << bpp;
                int offset = 14 + headerSize + colours * 4;
                var file = new byte[14 + size];
                file[0] = (byte)'B'; file[1] = (byte)'M';
                BitConverter.GetBytes(file.Length).CopyTo(file, 2);
                BitConverter.GetBytes(offset).CopyTo(file, 10);
                Array.Copy(dib, 0, file, 14, size);
                using (var ms = new MemoryStream(file))
                using (var tmp = new Bitmap(ms))
                    return new Bitmap(tmp);
            }
            catch (Exception) { return null; }
            finally { FreeLibrary(mod); }
        }

        /// <summary>The 256 px portrait of the GOG icon (a Deep One in a round frame), or null.</summary>
        public static Bitmap GogPortrait(string dir)
        {
            try
            {
                var ico = Path.Combine(dir ?? "", "goggame-" + Game.GogId + ".ico");
                if (!File.Exists(ico)) return null;
                var b = File.ReadAllBytes(ico);
                int n = BitConverter.ToUInt16(b, 4);
                for (int i = 0; i < n; i++)
                {
                    int e = 6 + 16 * i;
                    if (b[e] != 0) continue;                                   // 0 = 256 px
                    int size = BitConverter.ToInt32(b, e + 8), off = BitConverter.ToInt32(b, e + 12);
                    if (off + size > b.Length || b[off] != 0x89) continue;      // PNG entry only
                    using (var ms = new MemoryStream(b, off, size))
                    using (var tmp = new Bitmap(ms))
                        return new Bitmap(tmp);
                }
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>
        /// Pale backdrop for the blades: the painting's picture part, toned to a faint sepia and faded out to the
        /// left and bottom, so it only hints at the lamp-lit street behind the rows. Null without the painting.
        /// </summary>
        public static Bitmap Backdrop(string dir, int height)
        {
            using (var p = Painting(dir))
            {
                if (p == null) return null;
                int h = height, w = (int)Math.Round(height * PaintingPart.Width / (float)PaintingPart.Height);
                var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(p, new Rectangle(0, 0, w, h), PaintingPart, GraphicsUnit.Pixel);
                }
                var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                try
                {
                    var px = new byte[data.Stride * h];
                    Marshal.Copy(data.Scan0, px, 0, px.Length);
                    for (int y = 0; y < h; y++)
                    {
                        float fy = y > h * 0.62f ? Math.Max(0, 1 - (y - h * 0.62f) / (h * 0.38f)) : 1;
                        for (int x = 0; x < w; x++)
                        {
                            int i = y * data.Stride + x * 4;
                            float lum = (px[i + 2] * 0.30f + px[i + 1] * 0.59f + px[i] * 0.11f) / 255f;
                            float fx = Math.Min(1, x / (w * 0.55f));
                            float a = 0.55f * fx * fy;
                            // light parts glow through, dark parts vanish: alpha follows the brightness
                            a *= 0.15f + 0.85f * Math.Min(1, lum * 3f);
                            px[i + 2] = (byte)Math.Min(255, 60 + lum * 230);
                            px[i + 1] = (byte)Math.Min(255, 50 + lum * 205);
                            px[i] = (byte)Math.Min(255, 35 + lum * 160);
                            px[i + 3] = (byte)(a * 255);
                        }
                    }
                    Marshal.Copy(px, 0, data.Scan0, px.Length);
                }
                finally { bmp.UnlockBits(data); }
                return bmp;
            }
        }
    }
}
