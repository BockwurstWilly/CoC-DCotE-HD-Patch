using System.Collections.Generic;
using System.Drawing;
using System.Globalization;

namespace CoCHD
{
    /// <summary>Shared, cached fonts for the blade UI (launcher and setup). Never dispose a font returned here.</summary>
    static class Theme
    {
        static readonly Dictionary<string, Font> cache = new Dictionary<string, Font>();

        static Font Cached(string family, float size, FontStyle style)
        {
            var key = family + "|" + size.ToString(CultureInfo.InvariantCulture) + "|" + (int)style;
            lock (cache)
            {
                Font f;
                if (!cache.TryGetValue(key, out f))
                    cache[key] = f = new Font(family, size, style, GraphicsUnit.Point);
                return f;
            }
        }

        public static Font Display(float size, FontStyle style = FontStyle.Bold) { return Cached("Segoe UI", size, style); }
        public static Font Mono(float size, FontStyle style = FontStyle.Regular) { return Cached("Consolas", size, style); }
    }
}
