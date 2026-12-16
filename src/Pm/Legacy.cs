using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace HaetaePm
{
    /// <summary>An old folder or file a package asks to have removed when it is installed (legacyFolders / legacyFiles).</summary>
    public sealed class LegacyItem
    {
        /// <summary>Relative to the project, with '/' (Assets/VRCSDK).</summary>
        public string Path;
        public bool Folder;
        /// <summary>The packages that ask for it.</summary>
        public string From;
    }

    /// <summary>
    /// The listing says which paths to remove, and the listing is not to be trusted with the user's files: only what is
    /// under Assets/ or Packages/ inside the project, never through a link, never a package the project uses, and only
    /// what the user ticks. What goes is moved into the backup, so undo brings it back.
    /// </summary>
    public static class Legacy
    {
        /// <summary>The full path for a legacy path, or null with why not. norm: the path as shown and recorded.</summary>
        public static string Resolve(ProjectState proj, string rel, bool mustExist, ISet<string> keep, out string norm, out string why)
        {
            norm = null; why = null;
            var r = (rel ?? "").Replace('\\', '/').Trim();
            var parts = r.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || r.StartsWith("/") || r.Contains(':')
                || parts.Any(p => p == "." || p == ".." || p.Trim() != p || p.EndsWith(".") || p.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0))
            { why = L.T("올바르지 않은 경로"); return null; }
            bool assets = parts[0].Equals("Assets", StringComparison.OrdinalIgnoreCase);
            bool packages = parts[0].Equals("Packages", StringComparison.OrdinalIgnoreCase);
            if (!assets && !packages) { why = L.T("Assets나 Packages 밖"); return null; }
            if (packages && (parts[1].StartsWith(".") || (keep != null && keep.Contains(parts[1]))
                || parts[1].Equals("vpm-manifest.json", StringComparison.OrdinalIgnoreCase) || parts[1].Equals("manifest.json", StringComparison.OrdinalIgnoreCase)
                || parts[1].Equals("packages-lock.json", StringComparison.OrdinalIgnoreCase)))
            { why = L.T("이 프로젝트가 쓰는 패키지나 설정"); return null; }
            parts[0] = assets ? "Assets" : "Packages";
            norm = string.Join("/", parts);

            var root = System.IO.Path.GetFullPath(proj.Path).TrimEnd('\\', '/');
            var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(new[] { root }.Concat(parts).ToArray()));
            if (!full.StartsWith(root + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) { why = L.T("프로젝트 밖"); return null; }
            // no link anywhere on the way: a junction in Assets could point at anything
            var at = root;
            foreach (var p in parts)
            {
                at = System.IO.Path.Combine(at, p);
                if (!Directory.Exists(at) && !File.Exists(at)) break;
                if ((File.GetAttributes(at) & FileAttributes.ReparsePoint) != 0) { why = L.T("링크를 거치는 경로"); return null; }
            }
            if (mustExist && !Directory.Exists(full) && !File.Exists(full)) { why = L.T("없는 경로"); return null; }
            return full;
        }

        /// <summary>What the packages of a plan ask to remove and the project has. Paths that are not safe go into notes.</summary>
        public static List<LegacyItem> Find(ProjectState proj, IEnumerable<PlanStep> steps, List<string> notes)
        {
            var list = steps.ToList();
            var keep = Keep(proj, list);
            var found = new Dictionary<string, LegacyItem>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in list)
            {
                var asks = s.Package.LegacyFolders.Concat(s.Package.LegacyFiles).Distinct(StringComparer.OrdinalIgnoreCase);
                foreach (var rel in asks)
                {
                    var full = Resolve(proj, rel, false, keep, out var norm, out var why);
                    if (full == null)
                    {
                        notes?.Add(s.Package.Title + L.T("이(가) 지우라고 적어 둔 위치는 고를 수 없게 했습니다 (") + why + "): " + rel);
                        continue;
                    }
                    bool dir = Directory.Exists(full);
                    if (!dir && !File.Exists(full)) continue;
                    if (found.TryGetValue(norm, out var have)) { if (!have.From.Contains(s.Package.Title)) have.From += ", " + s.Package.Title; }
                    else found[norm] = new LegacyItem { Path = norm, Folder = dir, From = s.Package.Title };
                }
            }
            return found.Values.OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Package folders that must never be taken as legacy: what is installed and what is being installed.</summary>
        public static HashSet<string> Keep(ProjectState proj, IEnumerable<PlanStep> steps)
        {
            var keep = new HashSet<string>(proj.Installed.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var s in steps) keep.Add(s.Package.Name);
            return keep;
        }
    }
}
