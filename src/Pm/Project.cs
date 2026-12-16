using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;

namespace HaetaePm
{
    public sealed class InstalledPackage
    {
        public string Name, DisplayName;
        /// <summary>The version on disk (package.json), or the locked one if the folder is missing.</summary>
        public SemVer Version;
        /// <summary>Asked for by the project itself (manifest "dependencies"), not only pulled in by another package.</summary>
        public bool Direct;
        public bool MissingFolder;
        public readonly Dictionary<string, string> Deps = new Dictionary<string, string>(StringComparer.Ordinal);
        public string Title => string.IsNullOrWhiteSpace(DisplayName) ? Name : DisplayName;
    }

    /// <summary>A Unity project as it is on disk. Reading only; Installer does the writing.</summary>
    public sealed class ProjectState
    {
        public string Path, UnityVersion;
        public bool Exists, IsVpm;
        public JsonObject Manifest;
        public readonly Dictionary<string, InstalledPackage> Installed = new Dictionary<string, InstalledPackage>(StringComparer.Ordinal);
        public string Problem;

        public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\', '/'));
        public string PackagesDir => System.IO.Path.Combine(Path, "Packages");
        public string ManifestPath => System.IO.Path.Combine(PackagesDir, "vpm-manifest.json");

        public static ProjectState Load(string path)
        {
            var s = new ProjectState { Path = System.IO.Path.GetFullPath(path) };
            s.Exists = Directory.Exists(System.IO.Path.Combine(s.Path, "Assets")) && Directory.Exists(s.PackagesDir);
            if (!s.Exists) { s.Problem = L.T("Unity 프로젝트 폴더가 아니거나 없습니다."); return s; }
            try
            {
                var pv = System.IO.Path.Combine(s.Path, "ProjectSettings", "ProjectVersion.txt");
                if (File.Exists(pv))
                    foreach (var line in File.ReadLines(pv))
                        if (line.StartsWith("m_EditorVersion:", StringComparison.Ordinal)) s.UnityVersion = line.Substring(16).Trim();
            }
            catch (Exception) { }
            s.IsVpm = File.Exists(s.ManifestPath);
            try
            {
                s.Manifest = s.IsVpm ? JsonNode.Parse(File.ReadAllText(s.ManifestPath, Encoding.UTF8)) as JsonObject : null;
            }
            catch (Exception e) { s.Problem = L.T("vpm-manifest.json을 읽지 못했습니다: ") + e.Message; }
            s.Manifest ??= new JsonObject();
            var direct = s.Manifest["dependencies"] as JsonObject;
            var locked = s.Manifest["locked"] as JsonObject;
            if (locked != null)
                foreach (var kv in locked)
                {
                    if (!Haetae.VpmManifest.NameRx.IsMatch(kv.Key)) continue;
                    var ip = new InstalledPackage { Name = kv.Key, Direct = direct?[kv.Key] != null };
                    SemVer v;
                    if (SemVer.TryParse(Catalog.Str(kv.Value as JsonObject, "version"), out v)) ip.Version = v;
                    s.ReadFolder(ip);
                    s.Installed[ip.Name] = ip;
                }
            if (direct != null)
                foreach (var kv in direct)
                    if (!s.Installed.ContainsKey(kv.Key) && Haetae.VpmManifest.NameRx.IsMatch(kv.Key))
                    {
                        var ip = new InstalledPackage { Name = kv.Key, Direct = true };
                        SemVer v;
                        if (SemVer.TryParse(Catalog.Str(kv.Value as JsonObject, "version"), out v)) ip.Version = v;
                        s.ReadFolder(ip);
                        s.Installed[ip.Name] = ip;
                    }
            return s;
        }

        void ReadFolder(InstalledPackage ip)
        {
            var pj = System.IO.Path.Combine(PackagesDir, ip.Name, "package.json");
            if (!File.Exists(pj)) { ip.MissingFolder = true; return; }
            try
            {
                var o = JsonNode.Parse(File.ReadAllText(pj, Encoding.UTF8)) as JsonObject;
                SemVer v;
                if (SemVer.TryParse(Catalog.Str(o, "version"), out v)) ip.Version = v;
                ip.DisplayName = Catalog.Str(o, "displayName");
                if (o?["vpmDependencies"] is JsonObject deps)
                    foreach (var d in deps) if (d.Value is JsonValue jv && jv.TryGetValue(out string r)) ip.Deps[d.Key] = r;
            }
            catch (Exception) { }
        }

        /// <summary>
        /// Unity has this project open (it holds Temp/UnityLockfile). Changes still go ahead: every move is a rename that
        /// fails whole on a file Unity holds, and the change is then rolled back (see Installer.Explain).
        /// </summary>
        public bool UnityOpen()
        {
            var lockFile = System.IO.Path.Combine(Path, "Temp", "UnityLockfile");
            if (!File.Exists(lockFile)) return false;
            try { using (new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } return false; }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
        }

        /// <summary>"2022.3.22f1" → (2022, 3); a listing's "unity": "2022.3" is the minimum.</summary>
        public bool UnityAllows(string required)
        {
            if (string.IsNullOrEmpty(required) || string.IsNullOrEmpty(UnityVersion)) return true;
            int[] a = UnityParts(UnityVersion), b = UnityParts(required);
            if (a == null || b == null) return true;
            return a[0] != b[0] ? a[0] > b[0] : a[1] >= b[1];
        }

        static int[] UnityParts(string s)
        {
            var p = s.Split('.');
            int x, y;
            if (p.Length < 2 || !int.TryParse(p[0], out x) || !int.TryParse(new string(p[1].TakeWhile(char.IsDigit).ToArray()), out y)) return null;
            return new[] { x, y };
        }
    }

    /// <summary>Projects to show: VCC's list (read only) plus the ones added here.</summary>
    public static class Projects
    {
        public static List<string> All(AppPaths paths)
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var hidden = new HashSet<string>(Lines(HiddenFile(paths)).Select(Key), StringComparer.OrdinalIgnoreCase);
            foreach (var p in VccSettings.Read(paths).Projects.Concat(Added(paths)))
            {
                string full;
                try { full = Path.GetFullPath(p); } catch (Exception) { continue; }
                if (hidden.Contains(Key(full))) continue;
                if (seen.Add(full.TrimEnd('\\', '/'))) list.Add(full);
            }
            return list;
        }

        /// <summary>VCC's projects taken out of the list here (VCC's own list is never written).</summary>
        static string HiddenFile(AppPaths paths) => Path.Combine(paths.DataFolder, "hidden-projects.txt");

        static string Key(string p) { try { return Path.GetFullPath(p).TrimEnd('\\', '/'); } catch (Exception) { return p.TrimEnd('\\', '/'); } }

        static List<string> Lines(string file)
        {
            try { return File.Exists(file) ? File.ReadAllLines(file).Where(l => l.Trim().Length > 0).ToList() : new List<string>(); }
            catch (Exception) { return new List<string>(); }
        }

        /// <summary>Out of this app's list only; the folder stays as it is.</summary>
        public static void Hide(AppPaths paths, string folder)
        {
            Remove(paths, folder);
            var h = Lines(HiddenFile(paths));
            if (!h.Any(x => string.Equals(Key(x), Key(folder), StringComparison.OrdinalIgnoreCase))) h.Add(folder);
            Directory.CreateDirectory(paths.DataFolder);
            File.WriteAllLines(HiddenFile(paths), h);
        }

        public static List<string> Added(AppPaths paths)
        {
            try { return File.Exists(paths.ProjectsFile) ? File.ReadAllLines(paths.ProjectsFile).Where(l => l.Trim().Length > 0).ToList() : new List<string>(); }
            catch (Exception) { return new List<string>(); }
        }

        public static void Add(AppPaths paths, string folder)
        {
            var l = Added(paths);
            // adding a project taken out before brings it back
            var h = Lines(HiddenFile(paths));
            if (h.RemoveAll(x => string.Equals(Key(x), Key(folder), StringComparison.OrdinalIgnoreCase)) > 0)
            {
                Directory.CreateDirectory(paths.DataFolder);
                File.WriteAllLines(HiddenFile(paths), h);
            }
            if (l.Any(x => string.Equals(x.TrimEnd('\\', '/'), folder.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))) return;
            l.Add(folder);
            Directory.CreateDirectory(paths.DataFolder);
            File.WriteAllLines(paths.ProjectsFile, l);
        }

        public static void Remove(AppPaths paths, string folder)
        {
            var l = Added(paths).Where(x => !string.Equals(x.TrimEnd('\\', '/'), folder.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)).ToList();
            Directory.CreateDirectory(paths.DataFolder);
            File.WriteAllLines(paths.ProjectsFile, l);
        }
    }

    /// <summary>
    /// The hash of every zip installed, by name and version. A version number that later comes with a
    /// different file is the sign of a replaced release (or a server giving different people different files).
    /// </summary>
    public sealed class Pins
    {
        readonly string file;
        readonly Dictionary<string, string> sha = new Dictionary<string, string>(StringComparer.Ordinal);

        Pins(string file) { this.file = file; }

        public static Pins Load(AppPaths paths)
        {
            var p = new Pins(paths.PinsFile);
            try
            {
                if (File.Exists(p.file))
                    foreach (var line in File.ReadAllLines(p.file))
                    {
                        var c = line.Split('\t');
                        if (c.Length >= 3 && c[2].Length == 64) p.sha[c[0] + "@" + c[1]] = c[2];
                    }
            }
            catch (Exception) { }
            return p;
        }

        /// <summary>The hash first seen for this version, or null.</summary>
        public string Known(string name, string version)
        {
            string s;
            return sha.TryGetValue(name + "@" + version, out s) ? s : null;
        }

        public void Record(string name, string version, string hash)
        {
            if (Known(name, version) != null) return;
            sha[name + "@" + version] = hash;
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
            File.AppendAllText(file, name + "\t" + version + "\t" + hash + "\t" + DateTime.UtcNow.ToString("o") + "\n");
        }
    }
}
