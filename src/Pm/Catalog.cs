using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HaetaePm
{
    /// <summary>Where things live. VCC's folder is only read; everything this app writes goes under DataFolder.</summary>
    public sealed class AppPaths
    {
        public string VccFolder = Haetae.VccAudit.DefaultFolder();
        public string DataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HaetaePm");

        public string ListingsFolder => Path.Combine(DataFolder, "listings");
        public string PinsFile => Path.Combine(DataFolder, "pins.tsv");
        public string ProjectsFile => Path.Combine(DataFolder, "projects.txt");
        public string BackupsFolder => Path.Combine(DataFolder, "backups");
        /// <summary>"ko" or "ja", chosen in the app; when missing, Haetae's own choice (HAETAE_LANG, else the Windows display language).</summary>
        public string LanguageFile => Path.Combine(DataFolder, "language.txt");
    }

    public sealed class Repository
    {
        public string Name, Url, Id;
        /// <summary>The listing file this was read from (VCC's cache or ours).</summary>
        public string ListingPath;
        public bool Official;
        /// <summary>VRChat's own SDK listing (vrc-official), not the curated one that carries other people's packages.</summary>
        public bool VrchatOfficial;
        /// <summary>Added in this app (repos.tsv), so it can be taken out here; VCC's are VCC's to change.</summary>
        public bool Own;
        /// <summary>Haetae's own listing, built into this app (unless VCC or the user already added it); not taken out here.</summary>
        public bool Builtin;
        /// <summary>Package folders on this computer, not a listing.</summary>
        public bool Local;
        public DateTime? ListingTime;
        public readonly List<string> Problems = new List<string>();
        public int Count;
        public override string ToString() => Name ?? Url ?? Id ?? "?";
        /// <summary>What names this repository in our records: its address, else its id or name.</summary>
        public string Key => !string.IsNullOrWhiteSpace(Url) ? Url.Trim() : !string.IsNullOrWhiteSpace(Id) ? "id:" + Id : !string.IsNullOrWhiteSpace(Name) ? "name:" + Name : null;
    }

    public sealed class PackageVersion
    {
        public string Name, DisplayName, Description, Author, Zip, Sha, Unity;
        public SemVer Version;
        public Repository Repo;
        /// <summary>A package folder on this computer (no zip, no address).</summary>
        public string LocalFolder;
        /// <summary>vpmDependencies as written: name → range text.</summary>
        public readonly Dictionary<string, string> Deps = new Dictionary<string, string>(StringComparer.Ordinal);
        public readonly List<string> LegacyFolders = new List<string>();
        public readonly List<string> LegacyFiles = new List<string>();

        public string Title => string.IsNullOrWhiteSpace(DisplayName) ? Name : DisplayName;
        public override string ToString() => Name + " " + Version;
        public Haetae.VccPackage ForFetch() => new Haetae.VccPackage { Repo = Repo?.Name, Name = Name, Version = Version.ToString(), Sha = Sha, Zip = Zip };
    }

    /// <summary>Every package version the added repositories list. Built from listing files only; reading never connects anywhere.</summary>
    public sealed class Catalog
    {
        public const long MaxListing = 64L << 20;
        public readonly List<Repository> Repos = new List<Repository>();
        readonly Dictionary<string, List<PackageVersion>> byName = new Dictionary<string, List<PackageVersion>>(StringComparer.Ordinal);
        /// <summary>Names offered by more than one repository, with the repositories.</summary>
        public readonly Dictionary<string, List<Repository>> SharedNames = new Dictionary<string, List<Repository>>(StringComparer.Ordinal);

        public IEnumerable<string> Names => byName.Keys;

        /// <summary>Newest first.</summary>
        public IReadOnlyList<PackageVersion> Versions(string name)
        {
            List<PackageVersion> l;
            return byName.TryGetValue(name, out l) ? l : (IReadOnlyList<PackageVersion>)Array.Empty<PackageVersion>();
        }

        public PackageVersion Find(string name, SemVer v) => Versions(name).FirstOrDefault(p => p.Version.Equals(v));

        /// <summary>Where each installed package first came from; null: no such records (tests).</summary>
        public Origins Origins;

        /// <summary>
        /// The versions an install may take: only those of the repository the package first came from, while that
        /// repository still offers it; when it no longer does, all of them (and the plan asks the user about the move).
        /// </summary>
        public IReadOnlyList<PackageVersion> Candidates(string name, string from = null)
        {
            var all = Versions(name);
            // the repository the user picked, and only that one: nothing else stands in for it
            if (from != null) return all.Where(v => v.Repo?.Key == from).ToList();
            string key, repoName;
            if (Origins == null || !Origins.TryGet(name, out key, out repoName)) return all;
            var mine = all.Where(v => v.Repo?.Key == key).ToList();
            return mine.Count > 0 ? mine : all;
        }

        /// <summary>Every repository that offers this name, in listing order.</summary>
        public List<Repository> Providers(string name) => Versions(name).Select(v => v.Repo).Where(r => r?.Key != null).Distinct().OrderBy(r => Repos.IndexOf(r)).ToList();

        /// <summary>Where an install takes this name from unless the user picks: its origin while that still offers it, else the newest version's.</summary>
        public Repository DefaultProvider(string name)
        {
            var c = Candidates(name);
            return c.Count > 0 ? c[0].Repo : null;
        }

        public PackageVersion Latest(string name, bool prerelease = false) => Versions(name).FirstOrDefault(p => prerelease || !p.Version.IsPrerelease);

        public const string HaetaeRepoName = "Project Haetae";
        /// <summary>The Unity package of Haetae itself.</summary>
        public const string HaetaePackage = "dev.rerac.haetae";

        public static Catalog Load(AppPaths paths)
        {
            var cat = new Catalog();
            var vccRepos = Path.Combine(paths.VccFolder ?? "", "Repos");
            // Built-in VRChat listings, then the repositories the user added to VCC.
            foreach (var builtin in new[] { "vrc-official.json", "vrc-curated.json" })
            {
                var p = Path.Combine(vccRepos, builtin);
                if (File.Exists(p)) cat.AddListing(p, null, null, true, paths, builtin == "vrc-official.json");
            }
            foreach (var user in VccSettings.Read(paths).Repos)
                cat.AddListing(user.LocalPath, user.Name, user.Url, false, paths);
            // then the ones added here (one VCC also has stays VCC's)
            foreach (var own in OwnRepos.List(paths))
            {
                if (cat.Repos.Any(r => OwnRepos.Same(r.Url, own.Url))) continue;
                cat.AddListing(null, own.Name, own.Url, false, paths);
                cat.Repos[cat.Repos.Count - 1].Own = true;
            }
            // Haetae's own listing, built in like VRChat's (read from our refreshed copy; nothing is fetched here)
            if (!cat.Repos.Any(r => OwnRepos.Same(r.Url, Haetae.VpmManifest.HaetaeListing)))
            {
                cat.AddListing(null, HaetaeRepoName, Haetae.VpmManifest.HaetaeListing, false, paths);
                var h = cat.Repos[cat.Repos.Count - 1];
                h.Builtin = true;
                if (h.ListingPath == null) h.Problems.Clear();   // not fetched yet: that is not a problem to show
            }
            // package folders on this computer
            var local = LocalPackages.List(paths);
            if (local.Count > 0)
            {
                var repo = new Repository { Name = L.T("내 컴퓨터의 패키지"), Id = LocalPackages.RepoId, Local = true };
                foreach (var e in local)
                {
                    string problem;
                    var pv = LocalPackages.Read(e.Folder, repo, out problem);
                    if (pv == null) { Note(repo, problem); continue; }
                    cat.Add(pv);
                    repo.Count++;
                }
                cat.Repos.Add(repo);
            }
            cat.Finish();
            cat.Origins = Origins.Load(paths);
            return cat;
        }

        /// <summary>For tests and for listings that are not in VCC.</summary>
        public void AddListingText(string json, string name, string url, bool official, string path = null, bool vrchatOfficial = false)
        {
            var repo = new Repository { Name = name, Url = url, Official = official, VrchatOfficial = vrchatOfficial && official, ListingPath = path };
            try { Parse(JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = 64 }), repo); }
            catch (Exception e) { repo.Problems.Add(L.T("목록을 읽지 못했습니다: ") + e.Message); }
            Repos.Add(repo);
        }

        void AddListing(string path, string name, string url, bool official, AppPaths paths, bool vrchatOfficial = false)
        {
            // Our refreshed copy, if there is one and it is newer than VCC's.
            var ours = url != null ? Path.Combine(paths.ListingsFolder, Listings.FileFor(url)) : null;
            if (ours != null && File.Exists(ours) && (path == null || !File.Exists(path) || File.GetLastWriteTimeUtc(ours) > File.GetLastWriteTimeUtc(path))) path = ours;
            var repo = new Repository { Name = name, Url = url, Official = official, VrchatOfficial = vrchatOfficial && official, ListingPath = path };
            Repos.Add(repo);
            if (path == null || !File.Exists(path)) { repo.Problems.Add(L.T("받아 둔 목록이 없습니다. 목록을 새로 고쳐 보세요.")); return; }
            try
            {
                var fi = new FileInfo(path);
                if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) { repo.Problems.Add(L.T("목록 파일이 링크여서 읽지 않았습니다.")); return; }
                if (fi.Length > MaxListing) { repo.Problems.Add(L.T("목록 파일이 너무 커서 읽지 않았습니다.")); return; }
                repo.ListingTime = fi.LastWriteTimeUtc;
                Parse(JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8), documentOptions: new JsonDocumentOptions { MaxDepth = 64 }), repo);
            }
            catch (Exception e) { repo.Problems.Add(L.T("목록을 읽지 못했습니다: ") + e.Message); }
        }

        void Parse(JsonNode root, Repository repo)
        {
            // VCC keeps {"headers":..., "repo": {listing}}; a downloaded listing is the listing itself.
            var listing = (root?["repo"] as JsonObject) ?? root as JsonObject;
            if (listing == null) { repo.Problems.Add(L.T("목록 형식이 예상과 다릅니다.")); return; }
            repo.Name ??= Str(listing, "name");
            repo.Url ??= Str(listing, "url");
            repo.Id = Str(listing, "id");
            var pkgs = listing["packages"] as JsonObject;
            if (pkgs == null) return;
            foreach (var kv in pkgs)
            {
                var versions = (kv.Value as JsonObject)?["versions"] as JsonObject;
                if (versions == null) continue;
                foreach (var vk in versions)
                {
                    var o = vk.Value as JsonObject;
                    if (o == null) continue;
                    var name = Str(o, "name") ?? kv.Key;
                    SemVer ver;
                    if (!Haetae.VpmManifest.NameRx.IsMatch(name) || name != kv.Key || !SemVer.TryParse(Str(o, "version") ?? vk.Key, out ver))
                    {
                        Note(repo, L.T("이름이나 버전이 올바르지 않은 항목을 건너뛰었습니다."));
                        continue;
                    }
                    // A package with VRChat's own name is taken only from VRChat's listings, and Haetae only from Haetae's.
                    if (Haetae.VpmManifest.IsOfficialName(name) && !Haetae.VpmManifest.ListingOwnsName(repo.Url, repo.Official, name))
                    {
                        Note(repo, ProtectedNameNote(name));
                        continue;
                    }
                    var pv = new PackageVersion
                    {
                        Name = name, Version = ver, Repo = repo,
                        DisplayName = Str(o, "displayName"), Description = Str(o, "description"),
                        Author = Str(o, "author") ?? Str(o["author"] as JsonObject, "name"),
                        Zip = Str(o, "url"), Sha = Str(o, "zipSHA256"), Unity = Str(o, "unity"),
                    };
                    if (o["vpmDependencies"] is JsonObject deps)
                        foreach (var d in deps) { var r = d.Value is JsonValue jv && jv.TryGetValue(out string rs) ? rs : null; if (r != null) pv.Deps[d.Key] = r; }
                    if (o["legacyFolders"] is JsonObject lf) foreach (var x in lf) pv.LegacyFolders.Add(x.Key);
                    if (o["legacyFiles"] is JsonObject lfi) foreach (var x in lfi) pv.LegacyFiles.Add(x.Key);
                    Add(pv);
                    repo.Count++;
                }
            }
        }

        static void Note(Repository repo, string s) { if (!repo.Problems.Contains(s)) repo.Problems.Add(s); }

        void Add(PackageVersion pv)
        {
            List<PackageVersion> l;
            if (!byName.TryGetValue(pv.Name, out l)) byName[pv.Name] = l = new List<PackageVersion>();
            l.Add(pv);
        }

        /// <summary>Sorts versions and notes names that several repositories offer (one may pretend to be another's package).</summary>
        public void Finish()
        {
            foreach (var kv in byName)
            {
                kv.Value.Sort((a, b) => b.Version.CompareTo(a.Version));
                var repos = kv.Value.Select(p => p.Repo).Distinct().ToList();
                if (repos.Count > 1) SharedNames[kv.Key] = repos;
            }
        }

        /// <summary>Why a package with a protected name (VRChat's, Unity's, Haetae's) was not taken from where it was found.</summary>
        internal static string ProtectedNameNote(string name) => Haetae.VpmManifest.IsHaetaeName(name)
            ? L.T("Haetae의 이름(") + name + L.T(")을 쓰는 패키지를 건너뛰었습니다. Haetae는 ") + Haetae.VpmManifest.HaetaeListing + L.T("에서만 받습니다.")
            : L.T("VRChat 공식 이름(") + name + L.T(")을 쓰는 패키지를 건너뛰었습니다. 공식 패키지는 VRChat 저장소에서만 받습니다.");

        internal static string Str(JsonObject o, string key)
        {
            if (o == null) return null;
            var n = o[key];
            return n is JsonValue v && v.TryGetValue(out string s) ? s : null;
        }
    }

    /// <summary>VCC's settings, read only.</summary>
    public sealed class VccSettings
    {
        public sealed class Repo { public string LocalPath, Url, Name, Id; }
        public readonly List<string> Projects = new List<string>();
        public readonly List<Repo> Repos = new List<Repo>();
        public bool Found;
        public string DefaultProjectPath, ProjectBackupPath;
        public readonly List<string> PackageFolders = new List<string>();

        public static VccSettings Read(AppPaths paths)
        {
            var s = new VccSettings();
            if (string.IsNullOrEmpty(paths.VccFolder)) return s;
            var file = Path.Combine(paths.VccFolder, "settings.json");
            if (!File.Exists(file)) return s;
            try
            {
                var fi = new FileInfo(file);
                if (fi.Length > 16 << 20) return s;
                var root = JsonNode.Parse(File.ReadAllText(file, Encoding.UTF8)) as JsonObject;
                if (root == null) return s;
                s.Found = true;
                if (root["defaultProjectPath"] is JsonValue dp && dp.TryGetValue(out string dps) && !string.IsNullOrWhiteSpace(dps)) s.DefaultProjectPath = dps;
                if (root["projectBackupPath"] is JsonValue bp && bp.TryGetValue(out string bps) && !string.IsNullOrWhiteSpace(bps)) s.ProjectBackupPath = bps;
                if (root["userPackageFolders"] is JsonArray upf)
                    foreach (var f in upf) if (f is JsonValue fv && fv.TryGetValue(out string fs) && !string.IsNullOrWhiteSpace(fs)) s.PackageFolders.Add(fs);
                if (root["userProjects"] is JsonArray projects)
                    foreach (var p in projects) if (p is JsonValue v && v.TryGetValue(out string path) && !string.IsNullOrWhiteSpace(path)) s.Projects.Add(path);
                var reposDir = Path.GetFullPath(Path.Combine(paths.VccFolder, "Repos"));
                if (root["userRepos"] is JsonArray repos)
                    foreach (var r in repos.OfType<JsonObject>())
                    {
                        var local = Catalog.Str(r, "localPath");
                        string safe = null;
                        try
                        {
                            // Only listing files inside VCC's own Repos folder.
                            if (!string.IsNullOrEmpty(local))
                            {
                                var full = Path.GetFullPath(local);
                                if (full.StartsWith(reposDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && full.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) safe = full;
                            }
                        }
                        catch (Exception) { }
                        s.Repos.Add(new Repo { LocalPath = safe, Url = Catalog.Str(r, "url"), Name = Catalog.Str(r, "name"), Id = Catalog.Str(r, "id") });
                    }
            }
            catch (Exception) { }
            return s;
        }
    }

    /// <summary>Refreshing listings: downloaded through Haetae's fetcher (https only, no local network, size capped) into our own folder.</summary>
    public static class Listings
    {
        public static string FileFor(string url) => Haetae.VpmFetch.Sha256Hex(Encoding.UTF8.GetBytes(url.Trim())).Substring(0, 24) + ".json";

        /// <summary>cancel: stops before the next list, or partway through one; a list is only replaced once it is whole.</summary>
        public static void Refresh(AppPaths paths, IEnumerable<Repository> repos, Action<string> progress, Haetae.FetchOptions options = null, System.Threading.CancellationToken cancel = default)
        {
            Directory.CreateDirectory(paths.ListingsFolder);
            foreach (var r in repos)
            {
                cancel.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(r.Url)) continue;
                progress?.Invoke((r.Name ?? r.Url) + L.T(" 목록 받는 중…"));
                try
                {
                    var o = options ?? new Haetae.FetchOptions { MaxBytes = Catalog.MaxListing, TimeoutSeconds = 60 };
                    var bytes = Haetae.VpmFetch.Download(r.Url, o, _ => cancel.ThrowIfCancellationRequested());
                    // must at least be a listing before it replaces anything
                    var node = JsonNode.Parse(Encoding.UTF8.GetString(bytes)) as JsonObject;
                    if (node == null || !(node["packages"] is JsonObject)) throw new InvalidDataException(L.T("저장소 목록 형식이 아닙니다."));
                    var target = Path.Combine(paths.ListingsFolder, FileFor(r.Url));
                    var tmp = target + ".tmp";
                    cancel.ThrowIfCancellationRequested();
                    File.WriteAllBytes(tmp, bytes);
                    File.Move(tmp, target, true);
                }
                catch (Exception) when (cancel.IsCancellationRequested) { throw new OperationCanceledException(cancel); }
                catch (Exception e) { r.Problems.Add(L.T("목록을 새로 받지 못했습니다: ") + e.Message); }
            }
        }
    }
}
