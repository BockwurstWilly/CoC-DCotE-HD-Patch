using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using DCoTEMods.Packs;

namespace CoCHD
{
    // The Mods page: the mod packs in <game>\ModPacks (made with DCoTE Mod Studio, or shipped with the patch),
    // ticked on or off and put in order. Play writes the ticked ones into <game>\mods, which CoCHD.asi reads.
    partial class LauncherForm
    {
        ModLibrary mods;
        DataGridView modGrid;
        Label modInfo;
        bool modFilling;

        Control BuildModsPage()
        {
            int y;
            var p = NewPage(T.Get("nav_mods"), out y);
            Note(p, ref y, T.Get("mods_note"));

            modGrid = new DataGridView
            {
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                AllowUserToResizeColumns = false,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                RowHeadersVisible = false,
                ColumnHeadersVisible = false,
                BackgroundColor = Theme.Panel,
                BorderStyle = BorderStyle.FixedSingle,
                GridColor = Theme.Hex(0x1e4038),
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                EditMode = DataGridViewEditMode.EditOnEnter,
                ScrollBars = ScrollBars.Vertical,
            };
            modGrid.DefaultCellStyle.BackColor = Theme.Panel;
            modGrid.DefaultCellStyle.ForeColor = Theme.Text;
            modGrid.DefaultCellStyle.Font = Theme.Body;
            modGrid.DefaultCellStyle.SelectionBackColor = Theme.Accent;
            modGrid.DefaultCellStyle.SelectionForeColor = Theme.Ink;
            modGrid.AlternatingRowsDefaultCellStyle.BackColor = Theme.PanelLight;
            modGrid.RowTemplate.Height = TextRenderer.MeasureText("Ag", Theme.Body).Height + 8;
            var on = new DataGridViewCheckBoxColumn { Width = 34, AutoSizeMode = DataGridViewAutoSizeColumnMode.None, SortMode = DataGridViewColumnSortMode.NotSortable };
            var name = new DataGridViewTextBoxColumn { ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 60, SortMode = DataGridViewColumnSortMode.NotSortable };
            var what = new DataGridViewTextBoxColumn { ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 40, SortMode = DataGridViewColumnSortMode.NotSortable };
            what.DefaultCellStyle.ForeColor = Theme.AccentLight;
            modGrid.Columns.AddRange(new DataGridViewColumn[] { on, name, what });
            modGrid.Bounds = new Rectangle(RowX + 8, y, RowW - 16, 196);
            modGrid.CurrentCellDirtyStateChanged += (o, e) =>
            {
                if (modGrid.IsCurrentCellDirty) modGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            modGrid.CellValueChanged += OnModToggled;
            modGrid.SelectionChanged += (o, e) => ShowModInfo();
            p.Controls.Add(modGrid);
            y += 204;

            modInfo = Theme.Label("", Theme.Small, Theme.TextDim);
            modInfo.AutoSize = false;
            modInfo.Bounds = new Rectangle(RowX + 8, y, RowW - 16, 74);
            p.Controls.Add(modInfo);
            y += 80;

            int bw = (RowW - 16 - 24) / 4;
            var up = new RetroButton { Text = T.Get("mods_up"), Bounds = new Rectangle(RowX + 8, y, bw, 32) };
            up.Click += (o, e) => MoveMod(-1);
            var down = new RetroButton { Text = T.Get("mods_down"), Bounds = new Rectangle(up.Right + 8, y, bw, 32) };
            down.Click += (o, e) => MoveMod(1);
            var folder = new RetroButton { Text = T.Get("mods_folder"), Bounds = new Rectangle(down.Right + 8, y, bw, 32) };
            folder.Click += (o, e) =>
            {
                var d = Path.Combine(dir, ModLibrary.PacksFolder);
                Directory.CreateDirectory(d);
                Process.Start("explorer.exe", "\"" + d + "\"");
            };
            var refresh = new RetroButton { Text = T.Get("mods_refresh"), Bounds = new Rectangle(folder.Right + 8, y, bw, 32) };
            refresh.Click += (o, e) => LoadMods();
            p.Controls.AddRange(new Control[] { up, down, folder, refresh });

            LoadMods();
            return p;
        }

        void LoadMods()
        {
            string keep = SelectedModId();
            try { mods = new ModLibrary(dir); }
            catch (Exception ex)
            {
                mods = null;
                modInfo.Text = ex.Message;
                return;
            }
            modFilling = true;
            modGrid.Rows.Clear();
            foreach (var pack in mods.Packs)
            {
                var parts = new List<string>();
                Count(parts, "mods_script", pack.Scripts.Count);
                Count(parts, "mods_setting", pack.Settings.Count);
                Count(parts, "mods_file", pack.OverrideFiles().Count);
                int r = modGrid.Rows.Add(mods.IsEnabled(pack.Id), pack.Name + "  " + pack.Version, string.Join(", ", parts.ToArray()));
                modGrid.Rows[r].Tag = pack.Id;
                if (string.Equals(pack.Id, keep, StringComparison.OrdinalIgnoreCase))
                    modGrid.CurrentCell = modGrid.Rows[r].Cells[1];
            }
            // packs whose modpack.json can't be read: listed greyed out, so a typo doesn't make a pack vanish
            foreach (var b in mods.Broken)
            {
                int r = modGrid.Rows.Add(false, Path.GetFileName(b.Key.TrimEnd('\\')), T.Get("mods_broken"));
                var row = modGrid.Rows[r];
                row.Tag = "!" + b.Key;
                row.Cells[0].ReadOnly = true;
                row.DefaultCellStyle.ForeColor = Theme.TextDim;
                row.Cells[2].Style.ForeColor = Theme.Warn;
            }
            modFilling = false;
            ShowModInfo();
        }

        static void Count(List<string> parts, string key, int n)
        {
            if (n == 1) parts.Add(T.Get(key));
            else if (n > 1) parts.Add(T.Get(key + "s", n));
        }

        string SelectedModId()
        {
            return modGrid != null && modGrid.CurrentRow != null ? modGrid.CurrentRow.Tag as string : null;
        }

        void ShowModInfo()
        {
            if (mods == null || modFilling)
                return;
            if (mods.Packs.Count == 0 && mods.Broken.Count == 0)
            {
                modInfo.ForeColor = Theme.TextDim;
                modInfo.Text = T.Get("mods_none");
                return;
            }
            string id = SelectedModId();
            if (id != null && id.StartsWith("!"))
            {
                string folder = id.Substring(1), error;
                mods.Broken.TryGetValue(folder, out error);
                modInfo.ForeColor = Theme.Warn;
                modInfo.Text = T.Get("mods_brokeninfo", Path.GetFileName(folder.TrimEnd('\\')), error);
                return;
            }
            var pack = mods.Get(id);
            if (pack == null)
            {
                modInfo.Text = "";
                return;
            }
            var lines = new List<string>();
            lines.Add(pack.Name + " " + pack.Version + (pack.Author.Length > 0 ? "  ·  " + T.Get("mods_by", pack.Author) : ""));
            if (pack.Description.Length > 0)
                lines.Add(pack.Description);
            bool warn = false;
            if (pack.NewGame)
                lines.Add(T.Get("mods_newgame"));
            if (pack.HasScripts && ModTool() == null)
            {
                lines.Add(T.Get("mods_needtool"));
                warn = true;
            }
            modInfo.ForeColor = warn ? Theme.Warn : Theme.TextDim;
            modInfo.Text = string.Join("\n", lines.ToArray());
        }

        void OnModToggled(object sender, DataGridViewCellEventArgs e)
        {
            if (modFilling || mods == null || e.RowIndex < 0 || e.ColumnIndex != 0)
                return;
            var row = modGrid.Rows[e.RowIndex];
            try
            {
                mods.SetEnabled((string)row.Tag, (bool)row.Cells[0].Value);
                mods.Save();
            }
            catch (Exception ex) { SetStatus(ex.Message, Theme.Warn); }
        }

        void MoveMod(int by)
        {
            var id = SelectedModId();
            if (mods == null || id == null || id.StartsWith("!"))
                return;
            mods.Move(id, by);
            try { mods.Save(); }
            catch (Exception ex) { SetStatus(ex.Message, Theme.Warn); }
            LoadMods();
        }

        /// <summary>dcotemod.exe, which builds the level scripts of packs that edit them: the one DCoTE Mod
        /// Studio last recorded, the one the HD Patch installs, or one put next to the game exe or into ModPacks.</summary>
        string ModTool()
        {
            var candidates = new List<string>();
            if (mods != null && !string.IsNullOrEmpty(mods.Tool)) candidates.Add(mods.Tool);
            candidates.Add(Path.Combine(dir, @"_HDPatch\DCoTE-mods\dcotemod.exe"));
            candidates.Add(Path.Combine(dir, @"Engine\dcotemod.exe"));
            candidates.Add(Path.Combine(dir, ModLibrary.PacksFolder, "dcotemod.exe"));
            return candidates.FirstOrDefault(File.Exists);
        }

        /// <summary>Writes the ticked packs into the mods folder before the game starts. False: don't start.</summary>
        bool ApplyMods()
        {
            ModLibrary lib;
            try { lib = new ModLibrary(dir); }
            catch (Exception) { return true; }
            var errors = new List<string>();
            var old = Cursor;
            try
            {
                if (lib.EnabledPacks().Count == 0)
                {
                    lib.Clear();
                    return true;
                }
                Cursor = Cursors.WaitCursor;
                SetStatus(T.Get("st_mods"), Theme.TextDim);
                Application.DoEvents();
                string tool = lib.EnabledPacks().Any(p => p.HasScripts) ? ModTool() : null;
                if (tool != null)
                    errors.AddRange(RunModTool(tool));
                else
                    errors.AddRange(lib.Apply(null, null).Errors);
            }
            catch (Exception ex)
            {
                errors.Add(ex.Message);
            }
            finally
            {
                Cursor = old;
            }
            if (errors.Count == 0)
                return true;
            return MessageBox.Show(this, T.Get("err_mods", string.Join("\n", errors.ToArray())), Text,
                                   MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
        }

        // dcotemod mods apply, without a window; its errors are the lines that start with "ERROR: "
        List<string> RunModTool(string tool)
        {
            var errors = new List<string>();
            var output = new StringBuilder();
            var psi = new ProcessStartInfo(tool, "mods apply --game \"" + dir.TrimEnd('\\') + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using (var proc = new Process { StartInfo = psi })
            {
                string last = null;
                DataReceivedEventHandler collect = (o, e) =>
                {
                    if (e.Data == null) return;
                    lock (output) { output.AppendLine(e.Data); if (e.Data.Trim().Length > 0) last = e.Data.Trim(); }
                };
                proc.OutputDataReceived += collect;
                proc.ErrorDataReceived += collect;
                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                string shown = null;
                while (!proc.WaitForExit(50))
                {
                    // the first apply rebuilds the level scripts (about half a minute): show what it is doing
                    string now;
                    lock (output) now = last;
                    if (now != null && now != shown)
                    {
                        shown = now;
                        SetStatus(T.Get("st_mods") + "  " + (now.Length > 60 ? now.Substring(0, 60) + "..." : now), Theme.TextDim);
                    }
                    Application.DoEvents();
                }
                proc.WaitForExit();
                string text;
                lock (output) text = output.ToString();
                foreach (var line in text.Split('\n'))
                    if (line.StartsWith("ERROR: ")) errors.Add(line.Substring(7).Trim());
                if (proc.ExitCode != 0 && errors.Count == 0)
                    errors.Add(text.Trim());
            }
            return errors;
        }
    }
}
