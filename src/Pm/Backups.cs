using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using Haetae;

namespace HaetaePm
{
    /// <summary>One install, removal or undo, as kept in the backup folder.</summary>
    public sealed class Backup
    {
        public string Dir;
        public DateTime Time;
        public string Summary;
        /// <summary>Packages the change put in (taken out again on undo).</summary>
        public readonly List<string> Placed = new List<string>();
        /// <summary>Packages the change replaced or removed (put back on undo).</summary>
        public readonly List<string> Kept = new List<string>();
        public string After;
        /// <summary>Old folders and files the change moved out of the project (put back on undo), by their place in the backup.</summary>
        public readonly List<(string Path, bool Dir)> Legacy = new List<(string, bool)>();
        /// <summary>Legacy items an undo put back (taken out again if that undo is undone).</summary>
        public readonly List<string> LegacyPlaced = new List<string>();
        public bool HadManifest;
        public string ManifestPath => Path.Combine(Dir, "vpm-manifest.json");
    }

    /// <summary>
    /// Undoing the last change. Only the last one: an older change can't be undone on its own, since what came after
    /// it may depend on it. Undo is itself a change with a backup, so it can be undone too.
    /// </summary>
    public static class Backups
    {
        public static string FolderFor(AppPaths paths, ProjectState proj) =>
            Path.Combine(paths.BackupsFolder, Installer.Transaction.Safe(proj.Name) + "-" + VpmFetch.Sha256Hex(Encoding.UTF8.GetBytes(Path.GetFullPath(proj.Path).TrimEnd('\\', '/').ToLowerInvariant())).Substring(0, 8));

        /// <summary>This project's backups, newest first. Backups without a record of the change are left out.</summary>
        public static List<Backup> List(AppPaths paths, ProjectState proj)
        {
            var list = new List<Backup>();
            var dir = FolderFor(paths, proj);
            if (!Directory.Exists(dir)) return list;
            foreach (var d in Directory.GetDirectories(dir).OrderByDescending(x => x, StringComparer.Ordinal))
            {
                try
                {
                    var rec = Path.Combine(d, "change.json");
                    var owner = Path.Combine(d, "project.txt");
                    if (!File.Exists(rec) || !File.Exists(owner)) continue;
                    if (!string.Equals(Path.GetFullPath(File.ReadAllText(owner).Trim()).TrimEnd('\\', '/'), Path.GetFullPath(proj.Path).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) continue;
                    var o = JsonNode.Parse(File.ReadAllText(rec, Encoding.UTF8)) as JsonObject;
                    if (o == null) continue;
                    var b = new Backup { Dir = d, Summary = Catalog.Str(o, "summary") ?? "", After = Catalog.Str(o, "after") ?? "" };
                    b.HadManifest = o["hadManifest"] is JsonValue hv && hv.TryGetValue(out bool had) && had;
                    if (o["placed"] is JsonArray pa) foreach (var n in pa) if (n is JsonValue v && v.TryGetValue(out string s)) b.Placed.Add(s);
                    if (o["legacy"] is JsonArray la)
                        foreach (var n in la)
                            if (n is JsonObject lo && Catalog.Str(lo, "path") is string lp)
                                b.Legacy.Add((lp, lo["dir"] is JsonValue dv && dv.TryGetValue(out bool isDir) && isDir));
                    if (o["legacyPlaced"] is JsonArray lpa) foreach (var n in lpa) if (n is JsonValue v2 && v2.TryGetValue(out string s2)) b.LegacyPlaced.Add(s2);
                    var pk = Path.Combine(d, "packages");
                    if (Directory.Exists(pk)) b.Kept.AddRange(Directory.GetDirectories(pk).Select(Path.GetFileName));
                    var name = Path.GetFileName(d);
                    DateTime t;
                    if (name.Length >= 15 && DateTime.TryParseExact(name.Substring(0, 15), "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out t)) b.Time = t;
                    list.Add(b);
                }
                catch (Exception) { }
            }
            return list;
        }

        /// <summary>
        /// The last change, if it can still be undone: null with a reason otherwise. It can't when something else
        /// (VCC, Unity, a person) changed the manifest since, because then undoing would throw that away.
        /// </summary>
        public static Backup Undoable(AppPaths paths, ProjectState proj, out string why)
        {
            why = null;
            var last = List(paths, proj).FirstOrDefault();
            if (last == null) { why = L.T("되돌릴 작업이 없습니다."); return null; }
            var now = File.Exists(proj.ManifestPath) ? VpmFetch.Sha256Hex(File.ReadAllBytes(proj.ManifestPath)) : "";
            if (!string.Equals(now, last.After, StringComparison.OrdinalIgnoreCase)) { why = L.T("마지막 작업 뒤에 다른 곳(VCC 등)에서 패키지가 바뀌어 되돌릴 수 없습니다."); return null; }
            if (last.HadManifest && !File.Exists(last.ManifestPath)) { why = L.T("백업의 vpm-manifest.json이 없습니다."); return null; }
            foreach (var k in last.Kept)
                if (!VpmManifest.NameRx.IsMatch(k) || k.Contains("..")) { why = L.T("백업에 올바르지 않은 폴더가 있습니다: ") + k; return null; }
            // the same rules as when they were taken: a backup can't be made to write outside Assets/ or Packages/
            foreach (var rel in last.Legacy.Select(x => x.Path).Concat(last.LegacyPlaced))
                if (Legacy.Resolve(proj, rel, false, null, out _, out _) == null) { why = L.T("백업에 올바르지 않은 경로가 있습니다: ") + rel; return null; }
            for (int i = 0; i < last.Legacy.Count; i++)
            {
                var src = Path.Combine(last.Dir, "legacy", i.ToString());
                if (last.Legacy[i].Dir ? !Directory.Exists(src) : !File.Exists(src)) { why = L.T("백업에 예전 파일이 없습니다: ") + last.Legacy[i].Path; return null; }
            }
            return last;
        }

        /// <summary>Puts the project back as it was before the last change. Everything taken out goes to a new backup.</summary>
        public static void Undo(ProjectState proj, Backup b, InstallOptions o)
        {
            if (proj.UnityOpen()) throw new InvalidOperationException(L.T("Unity에서 이 프로젝트가 열려 있습니다. 프로젝트를 닫은 뒤 다시 하세요."));
            string why;
            var check = Undoable(o.Paths, proj, out why);
            if (check == null || check.Dir != b.Dir) throw new InvalidOperationException(why ?? L.T("마지막 작업이 바뀌었습니다. 다시 열어 보세요."));

            var tx = new Installer.Transaction(proj, o.Paths) { Summary = L.T("되돌리기: ") + b.Summary };
            try
            {
                foreach (var n in b.Placed.Except(b.Kept, StringComparer.Ordinal)) tx.TakeOut(n);
                var stage = tx.NewHidden("stage");
                foreach (var k in b.Kept)
                {
                    // copied, not moved: the backup stays as it was
                    var to = Path.Combine(stage, k);
                    Installer.Transaction.CopyDir(Path.Combine(b.Dir, "packages", k), to);
                    tx.Place(k, to);
                }
                // legacy items: what an undo put back goes out again; what the change took out comes back (never over a file there now)
                foreach (var rel in b.LegacyPlaced)
                    if (Legacy.Resolve(proj, rel, true, null, out _, out _) != null) tx.TakeOutLegacy(rel, null);
                for (int i = 0; i < b.Legacy.Count; i++)
                {
                    var src = Path.Combine(b.Dir, "legacy", i.ToString());
                    var to = Path.Combine(stage, "legacy-" + i);
                    if (b.Legacy[i].Dir) Installer.Transaction.CopyDir(src, to); else File.Copy(src, to);
                    if (File.Exists(src + ".meta")) File.Copy(src + ".meta", to + ".meta");
                    tx.PlaceLegacy(b.Legacy[i].Path, to, b.Legacy[i].Dir);
                }
                if (b.HadManifest) tx.SaveManifestBytes(File.ReadAllBytes(b.ManifestPath));
                else { tx.EditManifest(); if (File.Exists(proj.ManifestPath)) File.Delete(proj.ManifestPath); }
                tx.Commit();
            }
            catch
            {
                tx.Rollback();
                throw;
            }
        }
    }
}
