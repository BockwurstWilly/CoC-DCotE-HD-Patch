using System;
using System.Windows.Forms;

namespace CoCHD
{
    static class Program
    {
        /// <summary>
        /// CoCDCoTELauncher.exe [/dir=&lt;game&gt;] [/lang=de|en] [/play] [/snapshot=&lt;folder&gt; [/scale=2]] [/sounds=&lt;folder&gt;] [/keys=modern|original] [/bench=&lt;file&gt;]
        /// </summary>
        [STAThread]
        static int Main(string[] args)
        {
            // without this Windows renders at 96 dpi and stretches the bitmap (blurry at 150 / 200 %)
            BladeDpi.Enable();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string explicitDir = null;
            foreach (var a in args)
                if (a.StartsWith("/dir=", StringComparison.OrdinalIgnoreCase))
                    explicitDir = a.Substring(5).Trim('"');
            var dir = Game.FindInstallDir(explicitDir);
            if (dir == null)
            {
                MessageBox.Show(T.Get("err_nogame"), "Call of Cthulhu - HD Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            T.LoadLanguage(dir);
            foreach (var a in args)
                if (a.StartsWith("/lang=", StringComparison.OrdinalIgnoreCase))     // tests / screenshots
                    T.SetLanguage(a.Substring(6));

            foreach (var a in args)
            {
                if (a.StartsWith("/sounds=", StringComparison.OrdinalIgnoreCase))
                {
                    MenuSounds.Export(a.Substring(8).Trim('"'));
                    return 0;
                }
                // /keys=modern|original: apply a key layout to the game's options without opening the window (tests)
                if (a.StartsWith("/keys=", StringComparison.OrdinalIgnoreCase))
                {
                    var o = GameOptions.Load();
                    if (!o.Loaded)
                        return 2;
                    o.Apply(a.Substring(6).Equals("modern", StringComparison.OrdinalIgnoreCase) ? GameOptions.ModernLayout() : GameOptions.OriginalLayout());
                    o.Save();
                    return 0;
                }
            }

            foreach (var a in args)
                if (string.Equals(a, "/nobackdrop", StringComparison.OrdinalIgnoreCase)) LauncherForm.NoBackdrop = true;
            var form = new LauncherForm(dir);
            foreach (var a in args)
            {
                if (string.Equals(a, "/play", StringComparison.OrdinalIgnoreCase))
                {
                    form.Opacity = 0;
                    form.ShowInTaskbar = false;
                    form.Shown += (o, e) => form.BeginInvoke(new Action(form.PlayNow));
                }
                float sc;
                if (a.StartsWith("/scale=", StringComparison.OrdinalIgnoreCase) &&
                    float.TryParse(a.Substring(7), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out sc))
                    form.SnapshotScale = Math.Max(0.5f, Math.Min(4f, sc));
                if (a.StartsWith("/bench=", StringComparison.OrdinalIgnoreCase))
                {
                    // test switch: time per frame while the blades slide, written to the given file
                    var file = a.Substring(7).Trim('"');
                    form.Opacity = 0;
                    form.ShowInTaskbar = false;
                    form.Shown += (o, e) => form.BeginInvoke(new Action(() =>
                    {
                        float big = form.SnapshotScale > 1 ? form.SnapshotScale : 2f;
                        System.IO.File.WriteAllText(file, string.Join(Environment.NewLine, form.Bench(1f, false), form.Bench(1f, true),
                            form.Bench(big, false), form.Bench(big, true)) + Environment.NewLine);
                        form.Close();
                    }));
                }
                // /snapshot=<folder>: render every page invisibly to PNG files (documentation, tests)
                if (a.StartsWith("/snapshot=", StringComparison.OrdinalIgnoreCase))
                {
                    var folder = a.Substring(10).Trim('"');
                    form.Opacity = 0;
                    form.ShowInTaskbar = false;
                    form.Shown += (o, e) => form.BeginInvoke(new Action(() => form.Snapshot(folder)));
                }
            }
            Application.Run(form);
            return 0;
        }
    }
}
