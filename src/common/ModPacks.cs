// DCoTE-mods - mod packs: reading them, turning them on and off, and applying the enabled ones.
// Shared by dcotemod.exe and the HD Patch launcher (C# 7.3 on .NET Framework 4: nothing newer here).
// Format: docs/mod-packs.md. MIT License - see LICENSE in the DCoTE-mods repository.
//
//   <game>\mods\                        the game reads <game>\mods\X instead of <game>\X through the
//                                       CreateFileA hook in CoCHD.asi, or sucklead's DCoTEHook, which uses the
//                                       same folder; it is also where Vortex installs this game's mods.
//                                       mods\Settings\<Name>.xml replaces a settings XML built into the exe.
//   <game>\mods\ModPacks\<id>\modpack.json   one pack (files\ next to it holds files that override the game's)
//   <game>\mods\ModPacks\modpacks.json       which packs are on, and their order (later packs win)
//   <game>\mods\.modpacks.txt           the files Apply wrote, so Clear removes only those
//   <game>\ModPacks\                    where packs were kept before; moved into mods\ModPacks when read
// Format 2 adds new scripts ("new": true), moved props ("levels") and changed text ("text"); a pack that uses none of
// them is still written as format 1, so older launchers read it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace DCoTEMods.Packs
{
    public sealed class ModPackException : Exception
    {
        public ModPackException(string message) : base(message) { }
    }

    /// <summary>One change to a text file: replace, insert_after, insert_before or append.</summary>
    public sealed class TextEdit
    {
        public string Op = "replace";
        public string Find;
        public string Text = "";
        /// <summary>How many times Find must occur; 0 = at least once (all are changed).</summary>
        public int Count = 1;

        public static TextEdit FromJson(IDictionary<string, object> o)
        {
            var e = new TextEdit
            {
                Op = MiniJson.Str(o, "op", "replace"),
                Find = MiniJson.Text(o, "find"),
                Text = MiniJson.Text(o, "text") ?? MiniJson.Text(o, "replace") ?? "",
                Count = MiniJson.Int(o, "count", 1),
            };
            if (e.Op != "append" && string.IsNullOrEmpty(e.Find))
                throw new ModPackException("a script edit (" + e.Op + ") has no \"find\" text");
            if (e.Op != "replace" && e.Op != "insert_after" && e.Op != "insert_before" && e.Op != "append")
                throw new ModPackException("unknown script edit op '" + e.Op + "' (replace, insert_after, insert_before, append)");
            return e;
        }

        public Dictionary<string, object> ToJson()
        {
            var o = new Dictionary<string, object>();
            o["op"] = Op;
            if (Op != "append") o["find"] = Find;
            o["text"] = Text;
            if (Count != 1) o["count"] = (double)Count;
            return o;
        }

        /// <summary>Applies the edit; line endings in the file are kept. Throws if Find is not there Count times.</summary>
        public string Apply(string source)
        {
            bool crlf = source.Contains("\r\n");
            string s = source.Replace("\r\n", "\n");
            string text = (Text ?? "").Replace("\r\n", "\n");
            string result;
            if (Op == "append")
                result = s + (s.EndsWith("\n") || s.Length == 0 ? "" : "\n") + text;
            else
            {
                string find = Find.Replace("\r\n", "\n");
                int n = Occurrences(s, find);
                if (n == 0)
                    throw new ModPackException("text not found: " + Short(find));
                if (Count > 0 && n != Count)
                    throw new ModPackException("expected " + Count + " match(es), found " + n + ": " + Short(find));
                string with = Op == "replace" ? text : Op == "insert_after" ? find + text : text + find;
                result = s.Replace(find, with);
            }
            return crlf ? result.Replace("\n", "\r\n") : result;
        }

        static int Occurrences(string s, string find)
        {
            int n = 0;
            for (int i = s.IndexOf(find, StringComparison.Ordinal); i >= 0; i = s.IndexOf(find, i + find.Length, StringComparison.Ordinal))
                n++;
            return n;
        }

        static string Short(string s)
        {
            s = s.Replace("\n", " / ");
            return "\"" + (s.Length > 60 ? s.Substring(0, 57) + "..." : s) + "\"";
        }
    }

    /// <summary>Edits to one level script, by its path under the decompiled src (e.g. scripts/general/x.hfs).</summary>
    public sealed class ScriptPatch
    {
        public string File;
        /// <summary>A script the game doesn't have (made in the Mod Studio): its whole text is one append edit, and
        /// it goes into the bundle of the level whose scripts share its folder.</summary>
        public bool New;
        public List<TextEdit> Edits = new List<TextEdit>();
    }

    /// <summary>Builds the level archives (Resources\Xbox\LEVEL.xbd, and what moved pieces and rooms need) with
    /// moved props and changed text. dcotemod.exe does it; the launcher runs dcotemod.exe instead.</summary>
    public interface ILevelBuilder
    {
        /// <summary>moves: level -> prop id -> [x, y, z, turn(, scale(, tilt, roll))] in game units and degrees,
        /// as dcotemod model moves --json gives them; text: line id -> text. Writes the changed archives under
        /// outDir at their paths in the game folder and returns those paths, relative to outDir.</summary>
        IList<string> BuildLevels(IDictionary<string, IDictionary<string, double[]>> moves, IDictionary<int, string> text,
                                  string outDir, Action<string> log);
    }

    /// <summary>One value in one of the game's settings XMLs (path below the root element; [n] picks the n-th of a name, from 1).</summary>
    public sealed class SettingEdit
    {
        public string Xml;
        public string Path;
        public string Value;
    }

    public sealed class ModPack
    {
        public const string FileName = "modpack.json";
        public const int Format = 2;

        public string Id, Name, Version, Author, Description, Folder;
        /// <summary>Credits: whose work the mod uses or builds on, written by the mod's author.</summary>
        public string Attribution = "";
        /// <summary>What the mod changes, one line each; made by the tool that exported it.</summary>
        public List<string> Changes = new List<string>();
        /// <summary>The tool that made the pack, e.g. "DCoTE Mod Studio 0.2.0", and when (yyyy-MM-dd).</summary>
        public string MadeWith = "", Updated = "";
        /// <summary>Changes that only take effect when a new game is started (scripts that run once per level, etc.).</summary>
        public bool NewGame;
        public List<string> Tags = new List<string>();
        public List<ScriptPatch> Scripts = new List<ScriptPatch>();
        public List<SettingEdit> Settings = new List<SettingEdit>();
        /// <summary>Moved props: level -> prop id -> [x, y, z, turn(, scale(, tilt, roll))] (dcotemod model move).</summary>
        public Dictionary<string, Dictionary<string, double[]>> Levels = new Dictionary<string, Dictionary<string, double[]>>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Changed on-screen text: line id -> text (dcotemod text set).</summary>
        public Dictionary<int, string> Text = new Dictionary<int, string>();

        public string FilesDir { get { return System.IO.Path.Combine(Folder, "files"); } }

        public static ModPack Load(string folder)
        {
            string file = System.IO.Path.Combine(folder, FileName);
            var o = MiniJson.Parse(File.ReadAllText(file, Encoding.UTF8)) as Dictionary<string, object>;
            if (o == null)
                throw new ModPackException(file + ": not a JSON object");
            int format = MiniJson.Int(o, "format", Format);
            if (format > Format)
                throw new ModPackException(file + ": made for a newer version (format " + format + ")");
            var p = new ModPack
            {
                Folder = System.IO.Path.GetFullPath(folder),
                Id = MiniJson.Str(o, "id", System.IO.Path.GetFileName(folder.TrimEnd('\\', '/'))),
                Version = MiniJson.Str(o, "version", "1.0"),
                Author = MiniJson.Str(o, "author", ""),
                Description = MiniJson.Text(o, "description") ?? "",
                NewGame = MiniJson.Bool(o, "new_game"),
                Attribution = MiniJson.Text(o, "attribution") ?? "",
                MadeWith = MiniJson.Str(o, "made_with", ""),
                Updated = MiniJson.Str(o, "updated", ""),
            };
            foreach (object c in MiniJson.List(o, "changes"))
                if (c != null) p.Changes.Add(c.ToString());
            p.Name = MiniJson.Str(o, "name", p.Id);
            foreach (object t in MiniJson.List(o, "tags"))
                if (t != null) p.Tags.Add(t.ToString());
            foreach (object so in MiniJson.List(o, "scripts"))
            {
                var d = so as Dictionary<string, object>;
                if (d == null) continue;
                var sp = new ScriptPatch { File = NormalizeScript(MiniJson.Str(d, "file", "")), New = MiniJson.Bool(d, "new") };
                if (sp.File.Length == 0)
                    throw new ModPackException(file + ": a script entry has no \"file\"");
                foreach (object eo in MiniJson.List(d, "edits"))
                {
                    var ed = eo as Dictionary<string, object>;
                    if (ed != null)
                    {
                        try { sp.Edits.Add(TextEdit.FromJson(ed)); }
                        catch (ModPackException ex) { throw new ModPackException(file + ", " + sp.File + ": " + ex.Message); }
                    }
                }
                p.Scripts.Add(sp);
            }
            var levels = o.ContainsKey("levels") ? o["levels"] as Dictionary<string, object> : null;
            if (levels != null)
                foreach (var lv in levels)
                {
                    var props = lv.Value as Dictionary<string, object>;
                    if (props == null) continue;
                    var m = new Dictionary<string, double[]>(StringComparer.Ordinal);
                    foreach (var kv in props)
                    {
                        var a = kv.Value as List<object>;
                        if (a == null || a.Count < 4 || a.Count > 7 || a.Count == 6 || !a.All(v => v is double))
                            throw new ModPackException(file + ": " + lv.Key + " " + kv.Key + ": a move is 4, 5 or 7 numbers");
                        m[kv.Key] = a.Select(v => (double)v).ToArray();
                    }
                    if (m.Count > 0) p.Levels[lv.Key.ToUpperInvariant()] = m;
                }
            var text = o.ContainsKey("text") ? o["text"] as Dictionary<string, object> : null;
            if (text != null)
                foreach (var kv in text)
                {
                    int id;
                    if (!int.TryParse(kv.Key, out id) || kv.Value == null)
                        throw new ModPackException(file + ": text \"" + kv.Key + "\" is not a line id with its text");
                    p.Text[id] = kv.Value.ToString();
                }
            foreach (object xo in MiniJson.List(o, "settings"))
            {
                var d = xo as Dictionary<string, object>;
                if (d == null) continue;
                string xml = SettingsXml.Normalize(MiniJson.Str(d, "xml", "settings"));
                if (SettingsXml.Find(xml) == null)
                    throw new ModPackException(file + ": unknown settings XML '" + xml + "' (see 'dcotemod xml list')");
                var values = d.ContainsKey("values") ? d["values"] as Dictionary<string, object> : null;
                if (values != null)
                {
                    foreach (var kv in values)
                        p.Settings.Add(new SettingEdit { Xml = xml, Path = kv.Key, Value = MiniJson.Str(values, kv.Key, "") });
                }
                else
                    p.Settings.Add(new SettingEdit { Xml = xml, Path = MiniJson.Str(d, "path", ""), Value = MiniJson.Str(d, "value", "") });
            }
            return p;
        }

        public void Save()
        {
            var o = new Dictionary<string, object>();
            o["format"] = (double)(HasLevels || HasText || Scripts.Any(x => x.New) ? Format : 1);
            o["id"] = Id;
            o["name"] = Name;
            o["version"] = Version;
            o["author"] = Author ?? "";
            o["description"] = Description ?? "";
            if (!string.IsNullOrEmpty(Attribution)) o["attribution"] = Attribution;
            if (Changes.Count > 0) o["changes"] = Changes.Cast<object>().ToList();
            if (!string.IsNullOrEmpty(MadeWith)) o["made_with"] = MadeWith;
            if (!string.IsNullOrEmpty(Updated)) o["updated"] = Updated;
            o["new_game"] = NewGame;
            o["tags"] = Tags.Cast<object>().ToList();
            var scripts = new List<object>();
            foreach (var s in Scripts)
            {
                var so = new Dictionary<string, object>();
                so["file"] = s.File;
                if (s.New) so["new"] = true;
                so["edits"] = s.Edits.Select(e => (object)e.ToJson()).ToList();
                scripts.Add(so);
            }
            if (scripts.Count > 0) o["scripts"] = scripts;
            var settings = new List<object>();
            foreach (var g in Settings.GroupBy(e => e.Xml))
            {
                var so = new Dictionary<string, object>();
                so["xml"] = g.Key;
                var values = new Dictionary<string, object>();
                foreach (var e in g) values[e.Path] = e.Value;
                so["values"] = values;
                settings.Add(so);
            }
            if (settings.Count > 0) o["settings"] = settings;
            if (HasLevels)
            {
                var lv = new Dictionary<string, object>();
                foreach (var l in Levels.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                {
                    var m = new Dictionary<string, object>();
                    foreach (var kv in l.Value.OrderBy(k => k.Key, StringComparer.Ordinal))
                        m[kv.Key] = kv.Value.Select(v => (object)v).ToList();
                    lv[l.Key] = m;
                }
                o["levels"] = lv;
            }
            if (HasText)
            {
                var t = new Dictionary<string, object>();
                foreach (var kv in Text.OrderBy(k => k.Key)) t[kv.Key.ToString()] = kv.Value;
                o["text"] = t;
            }
            Directory.CreateDirectory(Folder);
            File.WriteAllText(System.IO.Path.Combine(Folder, FileName), MiniJson.Write(o), new UTF8Encoding(false));
        }

        /// <summary>Files under files\, relative to it (backslashes).</summary>
        public List<string> OverrideFiles()
        {
            var list = new List<string>();
            if (Directory.Exists(FilesDir))
                foreach (string f in Directory.GetFiles(FilesDir, "*", SearchOption.AllDirectories))
                    list.Add(Paths.Relative(FilesDir, f));
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        public bool HasScripts { get { return Scripts.Count > 0; } }
        public bool HasLevels { get { return Levels.Count > 0; } }
        public bool HasText { get { return Text.Count > 0; } }
        /// <summary>Applying it needs dcotemod.exe: it edits or adds scripts, moves props or changes text.</summary>
        public bool NeedsTool { get { return HasScripts || HasLevels || HasText; } }

        public static string NormalizeScript(string rel)
        {
            rel = rel.Replace('\\', '/').TrimStart('/');
            if (rel.StartsWith("src/", StringComparison.OrdinalIgnoreCase)) rel = rel.Substring(4);
            return rel;
        }

        /// <summary>A folder-safe id from a name: lower case letters, digits and dashes.</summary>
        public static string MakeId(string name)
        {
            var b = new StringBuilder();
            foreach (char c in (name ?? "").ToLowerInvariant())
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) b.Append(c);
                else if (b.Length > 0 && b[b.Length - 1] != '-') b.Append('-');
            }
            string id = b.ToString().Trim('-');
            return id.Length == 0 ? "my-mod" : id;
        }
    }

    /// <summary>Builds level script bundles from edited sources. dcotemod.exe has the script compiler;
    /// the launcher, which has none, runs dcotemod.exe instead.</summary>
    public interface IScriptBuilder
    {
        /// <summary>The decompiled source of a script (path under src, forward slashes) in each script tree
        /// that has it: tree name ("" for the shared tree, else a bundle with its own tree) -> text.</summary>
        IDictionary<string, string> Sources(string script);

        /// <summary>Compiles the changed sources (tree -> script -> text) and writes every bundle that holds
        /// one of them to outDir as &lt;bundle&gt;.bat. Returns the bundle files written.</summary>
        IList<string> Build(IDictionary<string, IDictionary<string, string>> changed, string outDir, Action<string> log);
    }

    public sealed class ApplyResult
    {
        public readonly List<string> Applied = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public readonly List<string> Errors = new List<string>();
        public int Files;
        public bool NewGame;
    }

    /// <summary>The ModPacks folder of one game install.</summary>
    public sealed class ModLibrary
    {
        /// <summary>Inside the mods folder, which other tools (Vortex, DCoTEHook) use too.</summary>
        public const string PacksFolder = @"mods\ModPacks";
        /// <summary>Where packs were kept before; moved into PacksFolder by Reload.</summary>
        public const string OldPacksFolder = "ModPacks";
        public const string StateFile = "modpacks.json";
        public const string OverlayFolder = "mods";
        public const string Manifest = ".modpacks.txt";

        public readonly string Game;
        public readonly List<ModPack> Packs = new List<ModPack>();
        /// <summary>Folders that hold a modpack.json that could not be read: folder -> error.</summary>
        public readonly Dictionary<string, string> Broken = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Enabled = new List<string>();
        /// <summary>dcotemod.exe, as last recorded by dcotemod itself (the launcher uses it for script packs).</summary>
        public string Tool;

        public ModLibrary(string game)
        {
            Game = Path.GetFullPath(game);
            Reload();
        }

        public string Root { get { return Path.Combine(Game, PacksFolder); } }
        public string Overlay { get { return Path.Combine(Game, OverlayFolder); } }
        public string CacheDir { get { return Path.Combine(Root, ".cache"); } }

        public ModPack Get(string id)
        {
            return Packs.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        public bool IsEnabled(string id)
        {
            return Enabled.Any(e => string.Equals(e, id, StringComparison.OrdinalIgnoreCase));
        }

        public void Reload()
        {
            Packs.Clear();
            Broken.Clear();
            Enabled.Clear();
            MoveOldPacks();
            var order = new List<string>();
            string state = Path.Combine(Root, StateFile);
            if (File.Exists(state))
            {
                try
                {
                    var o = MiniJson.Parse(File.ReadAllText(state, Encoding.UTF8)) as Dictionary<string, object>;
                    foreach (object e in MiniJson.List(o, "enabled")) if (e != null) Enabled.Add(e.ToString());
                    foreach (object e in MiniJson.List(o, "order")) if (e != null) order.Add(e.ToString());
                    Tool = MiniJson.Str(o, "tool");
                }
                catch (FormatException) { /* a broken state file: start with nothing enabled */ }
            }
            if (!Directory.Exists(Root))
                return;
            var found = new List<ModPack>();
            foreach (string dir in Directory.GetDirectories(Root))
            {
                if (Path.GetFileName(dir).StartsWith(".") || !File.Exists(Path.Combine(dir, ModPack.FileName)))
                    continue;
                try { found.Add(ModPack.Load(dir)); }
                catch (Exception ex) { Broken[dir] = ex.Message; }
            }
            // known order first, then new packs by name
            Func<ModPack, int> rank = p =>
            {
                int i = order.FindIndex(x => string.Equals(x, p.Id, StringComparison.OrdinalIgnoreCase));
                return i < 0 ? int.MaxValue : i;
            };
            Packs.AddRange(found.OrderBy(rank).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase));
            Enabled.RemoveAll(e => Get(e) == null);
        }

        /// <summary>Moves packs (and the on/off state) from the old ModPacks folder into mods\ModPacks. When a pack
        /// id is in both, the newer copy is kept. The old folder is removed once it is empty.</summary>
        private void MoveOldPacks()
        {
            string old = Path.Combine(Game, OldPacksFolder);
            if (!Directory.Exists(old))
                return;
            try
            {
                Directory.CreateDirectory(Root);
                foreach (string entry in Directory.GetFileSystemEntries(old))
                {
                    string dest = Path.Combine(Root, Path.GetFileName(entry));
                    bool isDir = Directory.Exists(entry);
                    // in both places (an older tool wrote to the old folder after the move): the newer copy wins
                    if (isDir ? Directory.Exists(dest) : File.Exists(dest))
                    {
                        if (Stamp(entry) <= Stamp(dest))
                        {
                            if (isDir) Directory.Delete(entry, true); else File.Delete(entry);
                            continue;
                        }
                        if (isDir) Directory.Delete(dest, true); else File.Delete(dest);
                    }
                    if (isDir) Directory.Move(entry, dest); else File.Move(entry, dest);
                }
                if (!Directory.EnumerateFileSystemEntries(old).Any())
                    Directory.Delete(old);
            }
            catch (IOException) { /* in use or not allowed: read them next time */ }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>When a pack (its modpack.json) or a file was last changed.</summary>
        private static DateTime Stamp(string path)
        {
            if (File.Exists(path)) return File.GetLastWriteTimeUtc(path);
            string json = Path.Combine(path, ModPack.FileName);
            return File.Exists(json) ? File.GetLastWriteTimeUtc(json) : Directory.GetLastWriteTimeUtc(path);
        }

        public void Save()
        {
            Directory.CreateDirectory(Root);
            var o = new Dictionary<string, object>();
            o["format"] = (double)ModPack.Format;
            o["enabled"] = Packs.Where(p => IsEnabled(p.Id)).Select(p => (object)p.Id).ToList();
            o["order"] = Packs.Select(p => (object)p.Id).ToList();
            if (!string.IsNullOrEmpty(Tool)) o["tool"] = Tool;
            File.WriteAllText(Path.Combine(Root, StateFile), MiniJson.Write(o), new UTF8Encoding(false));
        }

        public void SetEnabled(string id, bool on)
        {
            var p = Get(id);
            if (p == null)
                throw new ModPackException("no mod pack '" + id + "' in " + Root);
            Enabled.RemoveAll(e => string.Equals(e, id, StringComparison.OrdinalIgnoreCase));
            if (on) Enabled.Add(p.Id);
        }

        /// <summary>Moves a pack up (-1) or down (+1) in the load order; later packs win.</summary>
        public void Move(string id, int by)
        {
            int i = Packs.FindIndex(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
            if (i < 0) return;
            int j = Math.Max(0, Math.Min(Packs.Count - 1, i + by));
            var p0 = Packs[i];
            Packs.RemoveAt(i);
            Packs.Insert(j, p0);
        }

        public List<ModPack> EnabledPacks()
        {
            return Packs.Where(p => IsEnabled(p.Id)).ToList();
        }

        // ---- applying -------------------------------------------------------------------------

        /// <summary>Removes the files the last Apply wrote to the mods folder (and nothing else).</summary>
        public int Clear()
        {
            string manifest = Path.Combine(Overlay, Manifest);
            if (!File.Exists(manifest))
                return 0;
            int n = 0;
            var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in File.ReadAllLines(manifest))
            {
                string rel = line.Trim();
                if (rel.Length == 0 || rel.Contains("..")) continue;
                string f = Path.Combine(Overlay, rel);
                if (File.Exists(f)) { File.Delete(f); n++; }
                for (string d = Path.GetDirectoryName(f); d != null && d.Length > Overlay.Length; d = Path.GetDirectoryName(d))
                    dirs.Add(d);
            }
            foreach (string d in dirs.OrderByDescending(x => x.Length))
                if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any())
                    Directory.Delete(d);
            File.Delete(manifest);
            if (Directory.Exists(Overlay) && !Directory.EnumerateFileSystemEntries(Overlay).Any())
                Directory.Delete(Overlay);
            return n;
        }

        /// <summary>Writes the enabled packs into the mods folder. A pack with an error is left out (see the
        /// result's Errors); builder may be null when no enabled pack edits scripts.</summary>
        public ApplyResult Apply(IScriptBuilder builder, Action<string> log)
        {
            if (log == null) log = s => { };
            var r = new ApplyResult();
            Clear();
            var written = new List<string>();
            var owner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // mods-relative -> pack

            // 1. files\ of each pack, in order (a later pack replaces an earlier one's file)
            var copies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in EnabledPacks())
                foreach (string rel in p.OverrideFiles())
                {
                    string prev;
                    if (owner.TryGetValue(rel, out prev))
                        r.Warnings.Add(p.Name + " replaces " + rel + " from " + prev);
                    owner[rel] = p.Name;
                    copies[rel] = Path.Combine(p.FilesDir, rel);
                }

            // 2. settings edits, applied to the pack's own copy of the XML if one has it, else to the exe's
            var xmlText = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string exe = Path.Combine(Game, "Engine", "CoCMainWin32.exe");
            foreach (var p in EnabledPacks())
            {
                if (p.Settings.Count == 0) continue;
                var backup = new Dictionary<string, string>(xmlText, StringComparer.OrdinalIgnoreCase);
                try
                {
                    foreach (var e in p.Settings)
                    {
                        string cur;
                        if (!xmlText.TryGetValue(e.Xml, out cur))
                        {
                            string fromPack;
                            string rel = SettingsXml.OverlayPath(e.Xml);
                            cur = copies.TryGetValue(rel, out fromPack)
                                ? File.ReadAllText(fromPack, SettingsXml.Encoding)
                                : SettingsXml.ReadFromExe(exe, e.Xml);
                        }
                        xmlText[e.Xml] = SettingsXml.Set(cur, e.Path, e.Value);
                    }
                }
                catch (Exception ex)
                {
                    xmlText = backup;
                    Fail(r, p, ex.Message);
                }
            }
            foreach (var kv in xmlText)
            {
                string rel = SettingsXml.OverlayPath(kv.Key);
                try
                {
                    int capacity = SettingsXml.Encoding.GetByteCount(SettingsXml.ReadFromExe(exe, kv.Key));
                    string text = SettingsXml.Fit(kv.Key, kv.Value, capacity);
                    if (!text.Contains("<!--") && kv.Value.Contains("<!--"))
                        r.Warnings.Add(kv.Key + ".xml: comments removed to fit the space the game has for it");
                    copies.Remove(rel);
                    Write(Path.Combine(Overlay, rel), SettingsXml.Encoding.GetBytes(text), r, written, rel);
                }
                catch (ModPackException ex) { r.Errors.Add(ex.Message); }
            }

            // 3. script edits, in pack order, per script tree
            var changed = new Dictionary<string, IDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            var scriptPacks = EnabledPacks().Where(p => p.HasScripts).ToList();
            if (scriptPacks.Count > 0 && builder == null)
            {
                foreach (var p in scriptPacks)
                    Fail(r, p, "it edits level scripts, which needs dcotemod.exe (DCoTE-mods) to rebuild them");
                scriptPacks.Clear();
            }
            var originals = new Dictionary<string, IDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // new scripts, from any pack
            foreach (var p in scriptPacks)
            {
                var snapshot = Copy(changed);
                try
                {
                    foreach (var sp in p.Scripts)
                    {
                        IDictionary<string, string> trees;
                        if (!originals.TryGetValue(sp.File, out trees))
                            originals[sp.File] = trees = builder.Sources(sp.File);
                        if (sp.New)
                        {
                            if (trees.Count > 0 && !added.Contains(sp.File))
                                throw new ModPackException("adds " + sp.File + ", which the game already has");
                            originals[sp.File] = trees = new Dictionary<string, string> { { "", "" } };   // added by a pack
                            added.Add(sp.File);
                        }
                        if (trees.Count == 0)
                            throw new ModPackException("no level script " + sp.File);
                        foreach (var t in trees)
                        {
                            IDictionary<string, string> inTree;
                            if (!changed.TryGetValue(t.Key, out inTree))
                                changed[t.Key] = inTree = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                            string text;
                            if (sp.New || !inTree.TryGetValue(sp.File, out text)) text = t.Value;   // a later pack's new script replaces
                            try
                            {
                                foreach (var e in sp.Edits) text = e.Apply(text);
                                inTree[sp.File] = text;
                            }
                            catch (ModPackException ex)
                            {
                                if (t.Key.Length == 0) throw new ModPackException(sp.File + ": " + ex.Message);
                                // a bundle with its own (older) copy of the script: leave it as it is
                                r.Warnings.Add(p.Name + ": " + sp.File + " in " + t.Key + " left unchanged (" + ex.Message + ")");
                            }
                        }
                    }
                }
                catch (ModPackException ex)
                {
                    changed = snapshot;
                    Fail(r, p, ex.Message);
                }
            }
            foreach (var t in changed.Keys.ToList())
                if (changed[t].Count == 0) changed.Remove(t);
            if (changed.Count > 0)
            {
                string tmp = Path.Combine(CacheDir, "out");
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                try
                {
                    foreach (string bat in builder.Build(changed, tmp, log))
                    {
                        string rel = Path.Combine("Scripts", Path.GetFileName(bat));
                        if (copies.Remove(rel))
                            r.Warnings.Add(rel + " from a pack's files is replaced by the script edits");
                        Write(Path.Combine(Overlay, rel), File.ReadAllBytes(bat), r, written, rel);
                    }
                }
                catch (Exception ex)
                {
                    foreach (var p in scriptPacks)
                        Fail(r, p, "building the level scripts failed: " + ex.Message);
                }
                finally
                {
                    if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                }
            }

            // 4. moved props and changed text, in pack order (a later pack's move of the same prop or line wins)
            var levelPacks = EnabledPacks().Where(p => p.HasLevels || p.HasText).ToList();
            var levelBuilder = builder as ILevelBuilder;
            if (levelPacks.Count > 0 && levelBuilder == null)
            {
                foreach (var p in levelPacks)
                    Fail(r, p, "it moves props or changes text, which needs dcotemod.exe (DCoTE-mods) to rebuild the levels");
                levelPacks.Clear();
            }
            if (levelPacks.Count > 0)
            {
                var moves = new Dictionary<string, IDictionary<string, double[]>>(StringComparer.OrdinalIgnoreCase);
                var text = new Dictionary<int, string>();
                foreach (var p in levelPacks)
                {
                    foreach (var l in p.Levels)
                    {
                        IDictionary<string, double[]> m;
                        if (!moves.TryGetValue(l.Key, out m)) moves[l.Key] = m = new Dictionary<string, double[]>(StringComparer.Ordinal);
                        foreach (var kv in l.Value) m[kv.Key] = kv.Value;
                    }
                    foreach (var kv in p.Text) text[kv.Key] = kv.Value;
                }
                string tmp = Path.Combine(CacheDir, "levels-out");
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                try
                {
                    foreach (string rel in levelBuilder.BuildLevels(moves, text, tmp, log))
                    {
                        if (copies.Remove(rel))
                            r.Warnings.Add(rel + " from a pack's files is replaced by the moved props and text");
                        Write(Path.Combine(Overlay, rel), File.ReadAllBytes(Path.Combine(tmp, rel)), r, written, rel);
                    }
                }
                catch (Exception ex)
                {
                    foreach (var p in levelPacks)
                        Fail(r, p, "building the levels failed: " + ex.Message);
                }
                finally
                {
                    if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                }
            }

            foreach (var kv in copies)
                Write(Path.Combine(Overlay, kv.Key), File.ReadAllBytes(kv.Value), r, written, kv.Key);

            if (written.Count > 0)
            {
                Directory.CreateDirectory(Overlay);
                File.WriteAllLines(Path.Combine(Overlay, Manifest), written.ToArray());
            }
            foreach (var p in EnabledPacks())
                if (!r.Errors.Any(e => e.StartsWith(p.Name + ": ", StringComparison.Ordinal)))
                {
                    r.Applied.Add(p.Name);
                    r.NewGame |= p.NewGame;
                }
            r.Files = written.Count;
            return r;
        }

        static void Fail(ApplyResult r, ModPack p, string why)
        {
            r.Errors.Add(p.Name + ": " + why + ". The pack was left out.");
        }

        void Write(string path, byte[] data, ApplyResult r, List<string> written, string rel)
        {
            if (File.Exists(path) && !written.Contains(rel, StringComparer.OrdinalIgnoreCase))
            {
                // not ours (Clear removed ours): another mod put it there by hand
                r.Warnings.Add("mods\\" + rel + " was already there (not from a mod pack) and was kept");
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, data);
            if (!written.Contains(rel, StringComparer.OrdinalIgnoreCase))
                written.Add(rel);
        }

        static Dictionary<string, IDictionary<string, string>> Copy(Dictionary<string, IDictionary<string, string>> d)
        {
            var c = new Dictionary<string, IDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in d)
                c[kv.Key] = new Dictionary<string, string>(kv.Value, StringComparer.OrdinalIgnoreCase);
            return c;
        }
    }

    /// <summary>The settings XMLs built into CoCMainWin32.exe (1.0.2 / GOG and Steam), as listed by sucklead's
    /// DCoTEHook (MIT): name, root element, and the range of the exe they live in (relative to 0x400000).</summary>
    public static class SettingsXml
    {
        public sealed class Entry
        {
            public string Name, Root;
            public int Start, End;
            /// <summary>Bytes of the game's text before Start (a comment header DCoTEHook's range leaves out).</summary>
            public int Lead;
            /// <summary>The most bytes the game's text can have here (DCoTEHook's range, End included).</summary>
            public int Range { get { return End - Start + 1; } }
        }

        public const uint ImageBase = 0x400000;
        public static readonly Encoding Encoding = Encoding.GetEncoding(28591); // Latin-1: bytes pass through unchanged

        public static readonly Entry[] Table =
        {
            E("settings", "DCoTESettings", 2369008, 2388297),
            E("LanguageRemap", "LangRemap", 2395928, 2396562),
            E("Weapons", "WeaponAndDamageData", 2396568, 2400578),
            E("SoundData", "SoundData", 2400584, 2401924),
            E("PoolSizes", "PoolSizes", 2401936, 2419349),
            E("MythosRanking", "MythosRanking", 2419360, 2423708),
            E("MusicData", "SoundData", 2423720, 2440279),
            E("MemoryLayout", "MemoryLayout", 2440288, 2466408),
            E("Materials", "Materials", 2466416, 2483354),
            E("Levels", "LevelSettings", 2483360, 2517592),
            E("Journal", "Journal", 2517600, 2518100),
            E("Inventory", "Inventory", 2518112, 2530049),
            E("DebugUser", "DebugSettings", 2530056, 2530130),
            E("DebugScripts", "DebugScripts", 2530136, 2537597),
            E("DebugCulling", "DebugCulling", 2537608, 2537830),
            E("Cinematics", "Cinematics", 2537840, 2538508),
            E("Category0", "Category", 2538520, 2543333),
            E("Category1", "Category", 2543344, 2562311),
            E("Category2", "Category", 2562320, 2576933),
            E("BonusItem", "BonusItems", 2576944, 2578223),
            E("BloodSettings", "BloodData", 2578232, 2578340),
            E("AnimSettings", "Anim_Settings", 2578352, 2595597),
            E("AITacticsSettings", "Tactics_Settings", 2595608, 2600487),
            E("AISpeedSettings", "AI_Speed_Settings", 2600496, 2618971),
            E("AICharacterTypeSettings", "AI_Settings", 2620320, 2661040, 1344),
        };

        static Entry E(string n, string r, int s, int e, int lead = 0) { return new Entry { Name = n, Root = r, Start = s, End = e, Lead = lead }; }

        public static Entry Find(string name)
        {
            name = Normalize(name);
            return Table.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        public static string Normalize(string name)
        {
            name = (name ?? "").Trim();
            if (name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            var e = Table.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            return e != null ? e.Name : name;
        }

        public static string OverlayPath(string name) { return Path.Combine("Settings", Normalize(name) + ".xml"); }

        /// <summary>Reads one XML from the game's exe (mapping the address through the PE section table).</summary>
        public static string ReadFromExe(string exe, string name)
        {
            var e = Find(name);
            if (e == null) throw new ModPackException("unknown settings XML '" + name + "'");
            if (!File.Exists(exe)) throw new ModPackException("game exe not found: " + exe);
            byte[] d = File.ReadAllBytes(exe);
            long off = FileOffset(d, ImageBase + (uint)e.Start);
            if (off < 0 || off + e.Range + 8 > d.Length)
                throw new ModPackException("this CoCMainWin32.exe is not the version the settings table is for");
            // The game keeps each XML's length in the 4 bytes after it (at the next multiple of 4), and parses
            // that many bytes: when the length is a multiple of 4 there is no zero after the text at all.
            int z = 0;
            while (z < e.Range + 8 && d[off + z] != 0) z++;
            int len = -1;
            for (int l = z; l >= Math.Max(0, z - 4) && len < 0; l--)
                if (BitConverter.ToInt32(d, (int)off + ((l + e.Lead + 3) & ~3) - e.Lead) == l + e.Lead) len = l;
            if (len < 0)
                throw new ModPackException("this CoCMainWin32.exe is not the version the settings table is for (" + e.Name + " has no length)");
            string text = Encoding.GetString(d, (int)off, len);
            if (RootName(text) != e.Root)
                throw new ModPackException("this CoCMainWin32.exe is not the version the settings table is for (" + e.Name + " not found)");
            return text;
        }

        /// <summary>The name of the first element, after any comments.</summary>
        public static string RootName(string xml)
        {
            int i = 0;
            while (true)
            {
                int lt = xml.IndexOf('<', i);
                if (lt < 0) return null;
                if (string.CompareOrdinal(xml, lt, "<!--", 0, 4) == 0)
                {
                    int end = xml.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                    if (end < 0) return null;
                    i = end + 3;
                    continue;
                }
                if (lt + 1 < xml.Length && (xml[lt + 1] == '?' || xml[lt + 1] == '!')) { i = lt + 1; continue; }
                int stop = lt + 1;
                while (stop < xml.Length && " \t\r\n/>".IndexOf(xml[stop]) < 0) stop++;
                return xml.Substring(lt + 1, stop - lt - 1);
            }
        }

        static long FileOffset(byte[] d, uint va)
        {
            if (d.Length < 0x40 || d[0] != 'M' || d[1] != 'Z') return -1;
            int pe = BitConverter.ToInt32(d, 0x3c);
            int sections = BitConverter.ToUInt16(d, pe + 6);
            int optSize = BitConverter.ToUInt16(d, pe + 20);
            uint imageBase = BitConverter.ToUInt32(d, pe + 24 + 28);
            uint rva = va - imageBase;
            int sec = pe + 24 + optSize;
            for (int i = 0; i < sections; i++)
            {
                int s = sec + 40 * i;
                uint vsize = BitConverter.ToUInt32(d, s + 8), vaddr = BitConverter.ToUInt32(d, s + 12);
                uint rsize = BitConverter.ToUInt32(d, s + 16), raw = BitConverter.ToUInt32(d, s + 20);
                if (rva >= vaddr && rva < vaddr + Math.Max(vsize, rsize))
                    return rva - vaddr < rsize ? (long)(raw + (rva - vaddr)) : -1L;
            }
            return -1;
        }

        /// <summary>The text made exactly capacity bytes long (the length of the game's own text, which the game
        /// stores next to it): padded with spaces, after dropping comments if it is too long.</summary>
        public static string Fit(string name, string text, int capacity)
        {
            text = text.TrimEnd(' ');
            if (Encoding.GetByteCount(text) > capacity)
                text = StripComments(text);
            int over = Encoding.GetByteCount(text) - capacity;
            if (over <= 0) return text + new string(' ', -over);
            throw new ModPackException(Normalize(name) + ".xml is " + over + " bytes too long for the space the game has for it (" + capacity + " bytes)");
        }

        public static string StripComments(string text)
        {
            var b = new StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                int c = text.IndexOf("<!--", i, StringComparison.Ordinal);
                if (c < 0) { b.Append(text, i, text.Length - i); break; }
                b.Append(text, i, c - i);
                int end = text.IndexOf("-->", c + 4, StringComparison.Ordinal);
                i = end < 0 ? text.Length : end + 3;
            }
            // drop the lines the comments leave empty
            var lines = b.ToString().Replace("\r\n", "\n").Split('\n');
            var kept = lines.Where(l => l.Trim().Length > 0 || l.Length == 0).Select(l => l.TrimEnd());
            return string.Join("\r\n", kept.ToArray());
        }

        // ---- reading and setting values ---------------------------------------------------------

        /// <summary>A leaf element: its path (below the root, [n] when a name repeats), value and position.</summary>
        public sealed class Leaf
        {
            public string Path, Value, Comment;
            public int ValueStart, ValueLength;
        }

        /// <summary>All elements that hold a value, in order. Paths give every step an index ("a[1]/b[2]");
        /// Display drops the [1]s. A comment right after a value, on the same line, is kept as Comment.</summary>
        public static List<Leaf> Leaves(string xml)
        {
            var leaves = new List<Leaf>();
            var stack = new List<string>();
            var counts = new List<Dictionary<string, int>>();
            int i = 0, textStart = -1;
            while (i < xml.Length)
            {
                int lt = xml.IndexOf('<', i);
                if (lt < 0) break;
                if (string.CompareOrdinal(xml, lt, "<!--", 0, 4) == 0)
                {
                    int end = xml.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                    i = end < 0 ? xml.Length : end + 3;
                    continue;
                }
                int gt = xml.IndexOf('>', lt);
                if (gt < 0) break;
                string tag = xml.Substring(lt + 1, gt - lt - 1).Trim();
                i = gt + 1;
                if (tag.StartsWith("?") || tag.StartsWith("!"))
                    continue;
                if (tag.StartsWith("/"))
                {
                    if (stack.Count == 0) continue;
                    string path = stack[stack.Count - 1];
                    if (textStart >= 0 && path.Length > 0)
                        leaves.Add(new Leaf
                        {
                            Path = path,
                            Value = xml.Substring(textStart, lt - textStart),
                            ValueStart = textStart,
                            ValueLength = lt - textStart,
                            Comment = TrailingComment(xml, gt + 1),
                        });
                    stack.RemoveAt(stack.Count - 1);
                    counts.RemoveAt(counts.Count - 1);
                    textStart = -1;
                    continue;
                }
                bool selfClosing = tag.EndsWith("/");
                string name = tag.TrimEnd('/').Split(' ', '\t', '\r', '\n')[0];
                string own = "";
                if (stack.Count > 0)
                {
                    var c = counts[counts.Count - 1];
                    int n;
                    c.TryGetValue(name, out n);
                    c[name] = ++n;
                    string parent = stack[stack.Count - 1];
                    own = (parent.Length > 0 ? parent + "/" : "") + name + "[" + n + "]";
                }
                textStart = -1; // the parent has a child, so it is not a leaf
                if (!selfClosing)
                {
                    stack.Add(own);
                    counts.Add(new Dictionary<string, int>(StringComparer.Ordinal));
                    textStart = gt + 1;
                }
            }
            return leaves;
        }

        /// <summary>A path as people write it: "[1]" left out.</summary>
        public static string Display(string path)
        {
            return path.Replace("[1]", "");
        }

        static string TrailingComment(string xml, int from)
        {
            int eol = xml.IndexOf('\n', from);
            string rest = (eol < 0 ? xml.Substring(from) : xml.Substring(from, eol - from)).Trim();
            if (!rest.StartsWith("<!--")) return null;
            int end = rest.IndexOf("-->", StringComparison.Ordinal);
            return (end < 0 ? rest.Substring(4) : rest.Substring(4, end - 4)).Trim();
        }

        /// <summary>Sets one value. The path is below the root element; "Name[2]" is the second Name, and
        /// "Name" alone the first one.</summary>
        public static string Set(string xml, string path, string value)
        {
            var leaf = Resolve(xml, path);
            if (leaf == null)
                throw new ModPackException("no setting '" + path + "'");
            return xml.Substring(0, leaf.ValueStart) + Escape(value) + xml.Substring(leaf.ValueStart + leaf.ValueLength);
        }

        public static string Get(string xml, string path)
        {
            var leaf = Resolve(xml, path);
            return leaf == null ? null : leaf.Value.Trim();
        }

        public static Leaf Resolve(string xml, string path)
        {
            string want = Canonical(path);
            foreach (var l in Leaves(xml))
                if (string.Equals(l.Path, want, StringComparison.OrdinalIgnoreCase))
                    return l;
            return null;
        }

        /// <summary>Path with every step given an index ("a/b" -> "a[1]/b[1]").</summary>
        static string Canonical(string path)
        {
            var parts = path.Replace('\\', '/').Trim('/').Split('/');
            for (int k = 0; k < parts.Length; k++)
                if (!parts[k].EndsWith("]")) parts[k] += "[1]";
            return string.Join("/", parts);
        }

        static string Escape(string v)
        {
            return (v ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }

    public static class Paths
    {
        public static string Relative(string root, string path)
        {
            string r = Path.GetFullPath(root).TrimEnd('\\', '/') + "\\";
            string p = Path.GetFullPath(path);
            if (!p.StartsWith(r, StringComparison.OrdinalIgnoreCase))
                throw new ModPackException(path + " is not under " + root);
            return p.Substring(r.Length);
        }

        public static string Sha256(IEnumerable<string> parts)
        {
            using (var sha = SHA256.Create())
            {
                var b = new StringBuilder();
                foreach (string s in parts) b.Append(s).Append('\0');
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(b.ToString()));
                return BitConverter.ToString(h).Replace("-", "");
            }
        }
    }
}
