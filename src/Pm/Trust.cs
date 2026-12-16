using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace HaetaePm
{
    /// <summary>
    /// Which repository each package was first installed from. VCC takes a name from whichever repository lists it,
    /// so a repository added later could hand out its own package under a name you already use. Here a package keeps
    /// coming from its first repository while that one still offers it; another source needs the user's say.
    /// </summary>
    public sealed class Origins
    {
        readonly string file;
        readonly Dictionary<string, (string key, string name)> map = new Dictionary<string, (string, string)>(StringComparer.Ordinal);

        Origins(string file) { this.file = file; }

        public static string FileOf(AppPaths paths) => Path.Combine(paths.DataFolder, "origins.tsv");

        public static Origins Load(AppPaths paths)
        {
            var o = new Origins(paths != null ? FileOf(paths) : null);
            try
            {
                if (o.file != null && File.Exists(o.file))
                    foreach (var line in File.ReadAllLines(o.file, Encoding.UTF8))
                    {
                        var c = line.Split('\t');
                        if (c.Length >= 3 && c[0].Length > 0 && c[1].Length > 0) o.map[c[0]] = (c[1], c[2]);
                    }
            }
            catch (Exception) { }
            return o;
        }

        public bool TryGet(string package, out string key, out string name)
        {
            (string key, string name) v;
            if (map.TryGetValue(package, out v)) { key = v.key; name = v.name; return true; }
            key = name = null;
            return false;
        }

        /// <summary>After an install: the repository it came from is now its origin (a change the user accepted moves it).</summary>
        public void Record(string package, Repository repo)
        {
            if (file == null || repo?.Key == null) return;
            map[package] = (repo.Key, Clean(repo.ToString()));
            Save();
        }

        /// <summary>
        /// Packages already in projects (installed by VCC, or before this app kept records) get an origin when it is
        /// plain: exactly one repository offers the name, and it lists the installed version. Several offering it: no guess.
        /// </summary>
        public void Infer(Catalog cat, IEnumerable<ProjectState> projects)
        {
            bool changed = false;
            foreach (var p in projects)
                foreach (var ip in p.Installed.Values)
                {
                    if (ip.MissingFolder || ip.Version == null || map.ContainsKey(ip.Name)) continue;
                    var versions = cat.Versions(ip.Name);
                    var repos = versions.Select(v => v.Repo).Where(r => r?.Key != null).Distinct().ToList();
                    if (repos.Count != 1 || !versions.Any(v => v.Version.Equals(ip.Version))) continue;
                    map[ip.Name] = (repos[0].Key, Clean(repos[0].ToString()));
                    changed = true;
                }
            if (changed && file != null) try { Save(); } catch (Exception) { }
        }

        void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllLines(file, map.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "\t" + kv.Value.key + "\t" + kv.Value.name), new UTF8Encoding(false));
        }

        static string Clean(string s) => (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }

    /// <summary>What changed in one repository's list since it was last seen, worth a person's look.</summary>
    public sealed class RepoChange
    {
        public Repository Repo;
        /// <summary>Same name and version, but a different file, address or dependencies: a release replaced in place.</summary>
        public readonly List<string> Rewritten = new List<string>();
        /// <summary>Names new to this repository that another repository already offers.</summary>
        public readonly List<string> SameName = new List<string>();
        /// <summary>Versions no longer listed, of packages installed from this repository (others leave lists all the time).</summary>
        public readonly List<string> Gone = new List<string>();
        public int NewVersions;
        public bool Notable => Rewritten.Count + SameName.Count + Gone.Count > 0;
    }

    /// <summary>
    /// A digest of every repository's list as last seen (in our folder), compared with the list now, whoever refreshed it
    /// (this app or VCC). New versions are routine and pass quietly; a version whose file changed, a name another
    /// repository already uses, or versions taken away wait for the user to look.
    /// </summary>
    public static class ListingWatch
    {
        static string Folder(AppPaths paths) => Path.Combine(paths.DataFolder, "seen");
        static string FileFor(AppPaths paths, Repository r) => Path.Combine(Folder(paths), Listings.FileFor(r.Key).Replace(".json", ".tsv"));

        static string Digest(PackageVersion p) =>
            (p.Sha ?? "").Trim().ToLowerInvariant() + " | " + (p.Zip ?? "").Trim() + " | " +
            string.Join(",", p.Deps.OrderBy(d => d.Key, StringComparer.Ordinal).Select(d => d.Key + "=" + d.Value));

        static Dictionary<string, (PackageVersion pv, string digest)> Now(Catalog cat, Repository r)
        {
            var d = new Dictionary<string, (PackageVersion, string)>(StringComparer.Ordinal);
            foreach (var n in cat.Names)
                foreach (var v in cat.Versions(n))
                    if (v.Repo == r) d[v.Name + "\t" + v.Version] = (v, Digest(v));
            return d;
        }

        static Dictionary<string, string> Seen(string file)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var line in File.ReadAllLines(file, Encoding.UTF8))
            {
                var c = line.Split('\t');
                if (c.Length >= 3) d[c[0] + "\t" + c[1]] = c[2];
            }
            return d;
        }

        static void Save(string file, Dictionary<string, (PackageVersion pv, string digest)> now)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllLines(file, now.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "\t" + kv.Value.digest), new UTF8Encoding(false));
        }

        /// <summary>
        /// The changes that need a look. A repository seen for the first time, or with only new versions, is
        /// recorded at once; the others stay as they were until Accept.
        /// </summary>
        public static List<RepoChange> Changes(AppPaths paths, Catalog cat)
        {
            var list = new List<RepoChange>();
            foreach (var r in cat.Repos)
            {
                if (r.Key == null || r.Count == 0 || r.Local) continue;
                try
                {
                    var file = FileFor(paths, r);
                    var now = Now(cat, r);
                    if (!File.Exists(file)) { Save(file, now); continue; }
                    var seen = Seen(file);
                    var seenNames = new HashSet<string>(seen.Keys.Select(k => k.Split('\t')[0]), StringComparer.Ordinal);
                    var c = new RepoChange { Repo = r };
                    foreach (var kv in now)
                    {
                        string was;
                        if (!seen.TryGetValue(kv.Key, out was)) { c.NewVersions++; continue; }
                        if (was != kv.Value.digest) c.Rewritten.Add(kv.Value.pv.Title + " " + kv.Value.pv.Version);
                    }
                    foreach (var name in now.Values.Select(v => v.pv.Name).Distinct())
                        if (!seenNames.Contains(name) && cat.SharedNames.ContainsKey(name))
                            c.SameName.Add(name + " (" + string.Join(", ", cat.SharedNames[name].Where(x => x != r)) + ")");
                    int gone = 0;
                    foreach (var k in seen.Keys)
                    {
                        if (now.ContainsKey(k)) continue;
                        gone++;
                        string okey, oname;
                        if (cat.Origins != null && cat.Origins.TryGet(k.Split('\t')[0], out okey, out oname) && okey == r.Key) c.Gone.Add(k.Replace('\t', ' '));
                    }
                    if (c.Notable) list.Add(c);
                    else if (c.NewVersions > 0 || gone > 0) Save(file, now);
                }
                catch (Exception) { }
            }
            return list;
        }

        /// <summary>The user looked: the lists as they are now become the ones seen.</summary>
        public static void Accept(AppPaths paths, Catalog cat, IEnumerable<Repository> repos)
        {
            foreach (var r in repos)
                try { if (r.Key != null) Save(FileFor(paths, r), Now(cat, r)); } catch (Exception) { }
        }
    }
}
