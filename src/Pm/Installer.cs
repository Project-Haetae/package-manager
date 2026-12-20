using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Haetae;

namespace HaetaePm
{
    /// <summary>One package of a plan, fetched into memory and checked, not yet written anywhere.</summary>
    public sealed class Checked
    {
        public PlanStep Step;
        public byte[] Zip;
        public string Sha;
        public ScanReport Report;
        public string Error;
        public Severity Verdict => Error != null ? Severity.High : Report.Overall;
        /// <summary>For an update: the installed version it was compared with (null: not compared).</summary>
        public SemVer ComparedWith;
        /// <summary>For an update: capabilities that are new or graded higher than in the installed version. Worst first.</summary>
        public List<KeyValuePair<Category, Severity>> NewSince;

        /// <summary>
        /// From VRChat's own SDK listing, and the very file that listing names (its hash matches; no pin says otherwise).
        /// Its 위험 findings are still shown as 위험; only the "I checked" box is not asked for, since every SDK update would
        /// otherwise ask and people would learn to tick it without reading.
        /// </summary>
        public bool TrustedOfficial =>
            Error == null && Report != null && Step.Package.Repo != null && Step.Package.Repo.VrchatOfficial
            && !string.IsNullOrEmpty(Step.Package.Sha) && string.Equals(Step.Package.Sha.Trim(), Sha, StringComparison.OrdinalIgnoreCase)
            && !Report.PackageFindings.Any(f => f.RuleId == "vcc.fetch.sha" || f.RuleId == "vcc.fetch.name" || f.RuleId == "pm.pin");

        /// <summary>Installing this needs the user's explicit consent.</summary>
        public bool NeedsConsent => Verdict >= Severity.High && !TrustedOfficial;
    }

    public sealed class InstallOptions
    {
        public AppPaths Paths = new AppPaths();
        /// <summary>The project being changed: an update is compared with the version installed there. Null: no comparison.</summary>
        public string ProjectPath;
        /// <summary>Tests replace the network with this. Null: Haetae's fetcher (VCC's cache first, then https).</summary>
        public Func<PackageVersion, VpmFetch.Got> Fetch;
        public Action<string> Progress;
        /// <summary>Package i of n is being fetched and checked (from 1).</summary>
        public Action<int, int, PackageVersion> Step;
        /// <summary>The user saw the 위험 results and chose to install anyway.</summary>
        public bool AcceptHigh;
        /// <summary>The user saw that a package would come from another repository than before, and went on.</summary>
        public bool AcceptMoved;
        /// <summary>Tests only: fail after this many packages were placed, to exercise the rollback.</summary>
        public int FailAfterPlacing = -1;
        /// <summary>What the backup calls this change (the app knows the display names); null: built from the package.</summary>
        public string Summary;
        /// <summary>The legacy paths (plan.Legacy) the user ticked: moved into the backup with the install.</summary>
        public List<string> Legacy = new List<string>();
        /// <summary>Stops fetching and checking (Prepare only; a change being written is never stopped halfway).</summary>
        public System.Threading.CancellationToken Cancel;
    }

    /// <summary>
    /// Installs and removes packages in a project. Nothing from a package is ever run: the zip is checked in memory,
    /// unpacked into a staging folder, then swapped in. Every change is undone if any step fails, and what was replaced
    /// is kept in a backup.
    /// </summary>
    public static class Installer
    {
        public static List<Checked> Prepare(Plan plan, InstallOptions o)
        {
            var pins = Pins.Load(o.Paths);
            var list = new List<Checked>();
            // Haetae's fetcher reports progress while it reads: throwing there stops a download partway
            Action<string> progress = s => { o.Cancel.ThrowIfCancellationRequested(); o.Progress?.Invoke(s); };
            int at = 0;
            foreach (var step in plan.Steps)
            {
                o.Cancel.ThrowIfCancellationRequested();
                var pv = step.Package;
                o.Step?.Invoke(++at, plan.Steps.Count, pv);
                var c = new Checked { Step = step };
                list.Add(c);
                try
                {
                    if (pv.LocalFolder != null)
                    {
                        // a folder on this computer: packed in memory and checked like a download
                        progress(pv.Title + " " + pv.Version + L.T(" 폴더를 읽어서 검사하는 중…"));
                        c.Zip = LocalPackages.Zip(pv.LocalFolder, o.Cancel);
                        c.Sha = VpmFetch.Sha256Hex(c.Zip);
                        c.Report = Scanner.ScanZipBytes(c.Zip, pv.Name + " " + pv.Version);
                        if (c.Report.IsVpm && c.Report.VpmName != pv.Name)
                            c.Report.PackageFindings.Insert(0, new Finding { RuleId = "vcc.fetch.name", Severity = Severity.High, Category = Category.Other,
                                Title = L.T("폴더의 package.json 이름이 바뀌었습니다"), Detail = L.T("목록을 읽은 뒤에 폴더가 바뀌었습니다. 목록을 새로 고친 뒤 다시 하세요.") });
                        c.Report.PackageFindings.Insert(0, new Finding { RuleId = "pm.local", Severity = Severity.Info, Category = Category.Other,
                            Title = L.T("내 컴퓨터의 폴더"), Detail = L.T("이 컴퓨터의 폴더를 메모리에서 묶어서 검사했습니다.\n") + pv.LocalFolder });
                        if (!c.Report.IsVpm) c.Error = L.T("VPM 패키지 형식이 아닙니다 (package.json을 찾지 못함).");
                        Compare(c, o, progress);
                        continue;
                    }
                    progress(pv.Title + " " + pv.Version + L.T(" 받아서 검사하는 중…"));
                    var got = o.Fetch != null ? o.Fetch(pv) : VpmFetch.Get(pv.ForFetch(), new FetchOptions { VccFolder = o.Paths.VccFolder }, progress);
                    o.Cancel.ThrowIfCancellationRequested();
                    c.Zip = got.Zip;
                    c.Sha = VpmFetch.Sha256Hex(got.Zip);
                    c.Report = VpmFetch.Check(pv.ForFetch(), got);
                    var known = pins.Known(pv.Name, pv.Version.ToString());
                    if (known != null && known != c.Sha)
                        c.Report.PackageFindings.Insert(0, new Finding
                        {
                            RuleId = "pm.pin", Severity = Severity.High, Category = Category.Other,
                            Title = L.T("전에 설치한 같은 버전과 파일이 다름"),
                            Detail = L.T("이 버전은 전에 다른 파일로 설치되었습니다. 배포한 쪽이 같은 버전 번호로 파일을 바꿨거나, 누군가 중간에서 파일을 바꿨을 수 있습니다.\n전에 본 해시: ") + known + L.T("\n지금 파일: ") + c.Sha,
                        });
                    if (!c.Report.IsVpm) c.Error = L.T("VPM 패키지 형식이 아닙니다 (package.json을 찾지 못함).");
                    Compare(c, o, progress);
                }
                catch (Exception) when (o.Cancel.IsCancellationRequested) { throw new OperationCanceledException(o.Cancel); }
                catch (Exception e) { c.Error = e.Message; }
            }
            return list;
        }

        static void Compare(Checked c, InstallOptions o, Action<string> progress)
        {
            if (o.ProjectPath == null || c.Step.Replaces?.Version == null || c.Step.Replaces.MissingFolder || c.Error != null) return;
            progress(c.Step.Package.Title + L.T(": 설치된 ") + c.Step.Replaces.Version + L.T("과(와) 비교하는 중…"));
            UpdateDiff.Fill(c, o.ProjectPath, o.Cancel);
        }

        public static void Apply(ProjectState proj, Plan plan, List<Checked> files, InstallOptions o)
        {
            if (!plan.Ok) throw new InvalidOperationException(string.Join("\n", plan.Errors));
            if (files.Any(f => f.Error != null)) throw new InvalidOperationException(L.T("받거나 검사하지 못한 패키지가 있습니다."));
            if (files.Any(f => f.NeedsConsent) && !o.AcceptHigh) throw new InvalidOperationException(L.T("위험 표시가 있는 패키지는 확인한 뒤에만 설치합니다."));
            if (plan.Moved.Count > 0 && !o.AcceptMoved) throw new InvalidOperationException(L.T("받는 저장소가 바뀐 패키지는 확인한 뒤에만 설치합니다."));

            var tx = new Transaction(proj, o.Paths) { Summary = o.Summary ?? L.T("설치: ") + string.Join(", ", files.Select(f => f.Step.Package.Title + " " + (f.Step.Replaces?.Version != null ? f.Step.Replaces.Version + " → " : "") + f.Step.Package.Version)) };
            try
            {
                var stage = tx.NewHidden("stage");
                foreach (var f in files)
                {
                    var name = f.Step.Package.Name;
                    o.Progress?.Invoke(name + L.T(" 푸는 중…"));
                    var dir = Path.Combine(stage, name);
                    SafeZip.Extract(f.Zip, dir);
                    // the files must be the package the plan names
                    var pj = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "package.json"), Encoding.UTF8)) as JsonObject;
                    if (Catalog.Str(pj, "name") != name) throw new InvalidDataException(name + L.T(": zip 안의 package.json 이름이 다릅니다."));
                }
                int placed = 0;
                foreach (var f in files)
                {
                    if (placed == o.FailAfterPlacing) throw new IOException("test: failing on purpose");
                    tx.Place(f.Step.Package.Name, Path.Combine(stage, f.Step.Package.Name));
                    placed++;
                }
                // only what the plan offered and the user ticked, checked again now that the new packages are in place
                var keep = HaetaePm.Legacy.Keep(proj, plan.Steps);
                if (o.Legacy.Count > 0) tx.Summary += L.T("  ·  예전 파일 정리 ") + o.Legacy.Distinct(StringComparer.OrdinalIgnoreCase).Count() + L.T("개");
                foreach (var rel in o.Legacy.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (!plan.Legacy.Any(x => string.Equals(x.Path, rel, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException(L.T("고를 수 없는 예전 파일입니다: ") + rel);
                    o.Progress?.Invoke(rel + L.T(" 정리하는 중…"));
                    tx.TakeOutLegacy(rel, keep);
                }
                var m = tx.EditManifest();
                var deps = m["dependencies"] as JsonObject ?? (JsonObject)(m["dependencies"] = new JsonObject());
                var locked = m["locked"] as JsonObject ?? (JsonObject)(m["locked"] = new JsonObject());
                foreach (var f in files)
                {
                    var pv = f.Step.Package;
                    var d = new JsonObject();
                    foreach (var kv in pv.Deps) d[kv.Key] = kv.Value;
                    locked[pv.Name] = new JsonObject { ["version"] = pv.Version.ToString(), ["dependencies"] = d };
                    if (f.Step.Direct || deps[pv.Name] != null) deps[pv.Name] = new JsonObject { ["version"] = pv.Version.ToString() };
                }
                tx.SaveManifest(m);
                tx.Commit();
                var pins = Pins.Load(o.Paths);
                // a folder on this computer changes while its author works on it: no pin for it
                foreach (var f in files) if (f.Step.Package.LocalFolder == null) pins.Record(f.Step.Package.Name, f.Step.Package.Version.ToString(), f.Sha);
                var origins = Origins.Load(o.Paths);
                foreach (var f in files) origins.Record(f.Step.Package.Name, f.Step.Package.Repo);
            }
            catch (Exception e)
            {
                tx.Rollback();
                throw Explain(proj, e);
            }
        }

        /// <summary>
        /// A change may run while Unity has the project open. A file Unity holds makes a move fail before anything of
        /// that package changed, the transaction is rolled back, and this says why in words the user can act on.
        /// </summary>
        internal static Exception Explain(ProjectState proj, Exception e)
        {
            if (!(e is IOException || e is UnauthorizedAccessException) || !proj.UnityOpen()) return e;
            return new IOException(L.T("Unity가 쓰고 있는 파일이 있어서 바꾸지 못했습니다. Unity에서 프로젝트를 닫은 뒤 다시 하세요.") + "\n" + e.Message, e);
        }

        public static void Remove(ProjectState proj, Plan plan, InstallOptions o)
        {
            if (!plan.Ok || !plan.Remove) throw new InvalidOperationException(string.Join("\n", plan.Errors));
            var names = plan.Gone.Count > 0 ? plan.Gone : new List<string> { plan.Target };
            string Named(string n) { proj.Installed.TryGetValue(n, out var g); return (g?.Title ?? n) + (g?.Version != null ? " " + g.Version : ""); }
            var tx = new Transaction(proj, o.Paths) { Summary = o.Summary ?? L.T("제거: ") + string.Join(", ", names.Select(Named)) };
            try
            {
                // all of them in one transaction: one undo puts every one back
                foreach (var n in names) tx.TakeOut(n);
                var m = tx.EditManifest();
                foreach (var n in names)
                {
                    (m["dependencies"] as JsonObject)?.Remove(n);
                    (m["locked"] as JsonObject)?.Remove(n);
                }
                tx.SaveManifest(m);
                tx.Commit();
            }
            catch (Exception e)
            {
                tx.Rollback();
                throw Explain(proj, e);
            }
        }

        /// <summary>
        /// The changes of one install or removal. Folders are only moved (never deleted) until Commit, so Rollback can
        /// put everything back; Commit moves what was replaced into the backup folder.
        /// </summary>
        internal sealed class Transaction
        {
            public string Summary = "";
            readonly ProjectState proj;
            readonly AppPaths paths;
            // sortable to the tenth of a microsecond: the newest backup must sort first even for two changes in one second
            readonly string id = DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff") + "-" + Guid.NewGuid().ToString("N").Substring(0, 4);
            readonly List<string> hidden = new List<string>();
            readonly List<(string target, string old)> moved = new List<(string, string)>();
            readonly List<string> placed = new List<string>();
            sealed class LegacyMove { public string Rel, Full, Tmp; public bool Dir, Meta; }
            readonly List<LegacyMove> legacyMoved = new List<LegacyMove>();
            readonly List<LegacyMove> legacyPlaced = new List<LegacyMove>();
            byte[] manifestBefore;
            bool manifestTouched, manifestExisted;
            string old;

            public Transaction(ProjectState proj, AppPaths paths) { this.proj = proj; this.paths = paths; }

            /// <summary>A folder Unity ignores (name starts with '.') inside Packages, on the same drive so moves are instant.</summary>
            public string NewHidden(string kind)
            {
                var dir = Path.Combine(proj.PackagesDir, ".haetaepm-" + kind + "-" + id);
                Directory.CreateDirectory(dir);
                hidden.Add(dir);
                return dir;
            }

            string Target(string name)
            {
                if (!VpmManifest.NameRx.IsMatch(name) || name.Contains("..")) throw new InvalidDataException(L.T("패키지 이름이 올바르지 않습니다: ") + name);
                var t = Path.GetFullPath(Path.Combine(proj.PackagesDir, name));
                if (!string.Equals(Path.GetDirectoryName(t), Path.GetFullPath(proj.PackagesDir).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(L.T("패키지 폴더 위치가 올바르지 않습니다: ") + name);
                return t;
            }

            public void TakeOut(string name)
            {
                var t = Target(name);
                if (!Directory.Exists(t)) return;
                if ((new DirectoryInfo(t).Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException(name + L.T(" 폴더가 링크라서 건드리지 않았습니다."));
                old ??= NewHidden("old");
                var to = Path.Combine(old, name);
                Directory.Move(t, to);
                moved.Add((t, to));
            }

            /// <summary>An old folder or file (and its .meta) out of the project, into the backup on Commit.</summary>
            public void TakeOutLegacy(string rel, ISet<string> keep)
            {
                var full = HaetaePm.Legacy.Resolve(proj, rel, true, keep, out var norm, out var why) ?? throw new IOException(rel + ": " + why);
                old ??= NewHidden("old");
                var box = Path.Combine(old, "legacy");
                Directory.CreateDirectory(box);
                var mv = new LegacyMove { Rel = norm, Full = full, Tmp = Path.Combine(box, legacyMoved.Count.ToString()), Dir = Directory.Exists(full) };
                if (mv.Dir) Directory.Move(full, mv.Tmp); else File.Move(full, mv.Tmp);
                legacyMoved.Add(mv);
                if (File.Exists(full + ".meta")) { File.Move(full + ".meta", mv.Tmp + ".meta"); mv.Meta = true; }
            }

            /// <summary>Puts a legacy item back (undo). Never over something that is there now: returns false then.</summary>
            public bool PlaceLegacy(string rel, string from, bool dir)
            {
                var full = HaetaePm.Legacy.Resolve(proj, rel, false, null, out var norm, out var why) ?? throw new IOException(rel + ": " + why);
                if (Directory.Exists(full) || File.Exists(full)) return false;
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                if (dir) Directory.Move(from, full); else File.Move(from, full);
                var mv = new LegacyMove { Rel = norm, Full = full, Dir = dir };
                legacyPlaced.Add(mv);
                if (File.Exists(from + ".meta") && !File.Exists(full + ".meta")) { File.Move(from + ".meta", full + ".meta"); mv.Meta = true; }
                return true;
            }

            public void Place(string name, string from)
            {
                TakeOut(name);
                var t = Target(name);
                Directory.Move(from, t);
                placed.Add(t);
            }

            public JsonObject EditManifest()
            {
                manifestExisted = File.Exists(proj.ManifestPath);
                manifestBefore = manifestExisted ? File.ReadAllBytes(proj.ManifestPath) : null;
                manifestTouched = true;
                var m = manifestExisted ? JsonNode.Parse(Encoding.UTF8.GetString(manifestBefore)) as JsonObject : null;
                return m ?? new JsonObject();
            }

            public void SaveManifest(JsonObject m)
            {
                var text = m.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
                var tmp = proj.ManifestPath + ".haetaepm-tmp";
                File.WriteAllText(tmp, text, new UTF8Encoding(false));
                File.Move(tmp, proj.ManifestPath, true);
            }

            public void Commit()
            {
                // what was replaced goes to the backup folder, with the manifest as it was
                bool backedUp = true;
                if (moved.Count > 0 || manifestTouched || legacyMoved.Count > 0 || legacyPlaced.Count > 0)
                {
                    try
                    {
                        var dest = Path.Combine(Backups.FolderFor(paths, proj), id);
                        Directory.CreateDirectory(dest);
                        File.WriteAllText(Path.Combine(dest, "project.txt"), proj.Path);
                        if (manifestBefore != null) File.WriteAllBytes(Path.Combine(dest, "vpm-manifest.json"), manifestBefore);
                        foreach (var (target, oldDir) in moved) MoveAcross(oldDir, Path.Combine(dest, "packages", Path.GetFileName(target)));
                        var legacy = new JsonArray();
                        for (int i = 0; i < legacyMoved.Count; i++)
                        {
                            var mv = legacyMoved[i];
                            var to = Path.Combine(dest, "legacy", i.ToString());
                            Directory.CreateDirectory(Path.Combine(dest, "legacy"));
                            if (mv.Dir) MoveAcross(mv.Tmp, to); else File.Move(mv.Tmp, to);
                            if (mv.Meta) File.Move(mv.Tmp + ".meta", to + ".meta");
                            legacy.Add(new JsonObject { ["path"] = mv.Rel, ["dir"] = mv.Dir });
                        }
                        // what this change did, so it can be undone: the packages it put in and the manifest it left
                        var rec = new JsonObject
                        {
                            ["summary"] = Summary,
                            ["placed"] = new JsonArray(placed.Select(p => (JsonNode)Path.GetFileName(p)).ToArray()),
                            ["after"] = File.Exists(proj.ManifestPath) ? VpmFetch.Sha256Hex(File.ReadAllBytes(proj.ManifestPath)) : "",
                            ["hadManifest"] = manifestBefore != null,
                            ["legacy"] = legacy,
                            ["legacyPlaced"] = new JsonArray(legacyPlaced.Select(m => (JsonNode)m.Rel).ToArray()),
                        };
                        File.WriteAllText(Path.Combine(dest, "change.json"), rec.ToJsonString(), new UTF8Encoding(false));
                        Prune(Path.GetDirectoryName(dest), 10);
                    }
                    catch (Exception) { backedUp = false; /* a failed backup must not undo a finished install */ }
                }
                // the replaced packages stay hidden in Packages if they could not be backed up: never delete the only copy
                foreach (var h in hidden)
                    if (backedUp || h != old) TryDelete(h);
            }

            public void Rollback()
            {
                foreach (var t in placed.AsEnumerable().Reverse()) TryDelete(t);
                foreach (var mv in legacyPlaced.AsEnumerable().Reverse())
                    try
                    {
                        if (mv.Dir) TryDelete(mv.Full); else if (File.Exists(mv.Full)) File.Delete(mv.Full);
                        if (mv.Meta && File.Exists(mv.Full + ".meta")) File.Delete(mv.Full + ".meta");
                    }
                    catch (Exception) { }
                foreach (var mv in legacyMoved.AsEnumerable().Reverse())
                    try
                    {
                        if (mv.Dir ? !Directory.Exists(mv.Full) && Directory.Exists(mv.Tmp) : !File.Exists(mv.Full) && File.Exists(mv.Tmp))
                        { if (mv.Dir) Directory.Move(mv.Tmp, mv.Full); else File.Move(mv.Tmp, mv.Full); }
                        if (mv.Meta && !File.Exists(mv.Full + ".meta") && File.Exists(mv.Tmp + ".meta")) File.Move(mv.Tmp + ".meta", mv.Full + ".meta");
                    }
                    catch (Exception) { }
                foreach (var (target, oldDir) in moved.AsEnumerable().Reverse())
                    try { if (!Directory.Exists(target) && Directory.Exists(oldDir)) Directory.Move(oldDir, target); } catch (Exception) { }
                if (manifestTouched)
                    try
                    {
                        if (manifestExisted) File.WriteAllBytes(proj.ManifestPath, manifestBefore);
                        else if (File.Exists(proj.ManifestPath)) File.Delete(proj.ManifestPath);
                    }
                    catch (Exception) { }
                try { File.Delete(proj.ManifestPath + ".haetaepm-tmp"); } catch (Exception) { }
                // a hidden folder still holding an old package (its move back failed) is kept, not deleted
                foreach (var h in hidden)
                    if (!moved.Any(m => m.old.StartsWith(h + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && Directory.Exists(m.old))
                        && !legacyMoved.Any(m => m.Tmp.StartsWith(h + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && (Directory.Exists(m.Tmp) || File.Exists(m.Tmp) || File.Exists(m.Tmp + ".meta"))))
                        TryDelete(h);
            }

            /// <summary>Writes the manifest exactly as these bytes (a restore puts back the very file that was there).</summary>
            public void SaveManifestBytes(byte[] bytes)
            {
                EditManifest();
                var tmp = proj.ManifestPath + ".haetaepm-tmp";
                File.WriteAllBytes(tmp, bytes);
                File.Move(tmp, proj.ManifestPath, true);
            }

            public static void TryDelete(string dir)
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception) { }
            }

            static void MoveAcross(string from, string to)
            {
                try { Directory.Move(from, to); return; }
                catch (IOException) { }
                CopyDir(from, to);
                Directory.Delete(from, true);
            }

            public static void CopyDir(string from, string to)
            {
                Directory.CreateDirectory(to);
                foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
                foreach (var d in Directory.GetDirectories(from))
                {
                    if ((new DirectoryInfo(d).Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
                }
            }

            static void Prune(string projectBackups, int keep)
            {
                var all = Directory.GetDirectories(projectBackups).OrderByDescending(d => d, StringComparer.Ordinal).ToList();
                foreach (var d in all.Skip(keep)) TryDelete(d);
            }

            public static string Safe(string s)
            {
                var sb = new StringBuilder();
                foreach (var ch in s ?? "") sb.Append(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' ? ch : '_');
                return sb.Length == 0 ? "project" : sb.ToString().Substring(0, Math.Min(40, sb.Length));
            }
        }
    }
}
