using System;
using System.Collections.Generic;
using System.Linq;

namespace HaetaePm
{
    public sealed class PlanStep
    {
        public PackageVersion Package;
        /// <summary>The installed version this replaces, or null for a new package.</summary>
        public InstalledPackage Replaces;
        public bool Direct;
        public string Why;
    }

    public sealed class Plan
    {
        public string Target;
        public bool Remove;
        /// <summary>For a removal: every package that goes, in one step.</summary>
        public readonly List<string> Gone = new List<string>();
        /// <summary>Old folders and files the packages ask to remove; nothing goes unless the user ticks it.</summary>
        public readonly List<LegacyItem> Legacy = new List<LegacyItem>();
        /// <summary>Dependencies first, the asked-for package last.</summary>
        public readonly List<PlanStep> Steps = new List<PlanStep>();
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Notes = new List<string>();
        /// <summary>Packages that would come from another repository than the one they were first installed from.</summary>
        public readonly List<string> Moved = new List<string>();
        public bool Ok => Errors.Count == 0 && (Remove || Steps.Count > 0);
    }

    /// <summary>Works out which versions to install so that every installed package's vpmDependencies hold.</summary>
    public static class Planner
    {
        public static Plan ForInstall(Catalog cat, ProjectState proj, string name, SemVer exact = null, bool prerelease = false)
            => ForInstall(cat, proj, new Dictionary<string, SemVer>(StringComparer.Ordinal) { [name] = exact }, prerelease);

        /// <summary>
        /// Several packages at once ("모두 업데이트"). A null version means the newest that fits.
        /// from: for an asked-for package, the repository (its Key) the user picked; it is then taken from there only.
        /// </summary>
        public static Plan ForInstall(Catalog cat, ProjectState proj, IDictionary<string, SemVer> targets, bool prerelease = false, IDictionary<string, string> from = null)
        {
            string From(string n) => from != null && targets.ContainsKey(n) && from.TryGetValue(n, out var k) ? k : null;
            var plan = new Plan { Target = targets.Keys.FirstOrDefault() };
            var chosen = new Dictionary<string, PackageVersion>(StringComparer.Ordinal);
            var why = new Dictionary<string, string>(StringComparer.Ordinal);
            var queue = new Queue<string>();
            foreach (var t in targets.Keys) { queue.Enqueue(t); why[t] = L.T("선택한 패키지"); }
            var failed = new HashSet<string>(StringComparer.Ordinal);

            for (int guard = 0; queue.Count > 0 && guard < 500; guard++)
            {
                var n = queue.Dequeue();
                var ranges = Constraints(proj, chosen, n, plan);
                PackageVersion pick;
                SemVer exact;
                if (targets.TryGetValue(n, out exact) && exact != null)
                {
                    pick = cat.Candidates(n, From(n)).FirstOrDefault(v => v.Version.Equals(exact));
                    if (pick == null) { plan.Errors.Add(n + " " + exact + L.T(" 버전을 저장소에서 찾지 못했습니다.")); continue; }
                    var broken = ranges.Where(r => !r.Range.Satisfies(exact)).ToList();
                    if (broken.Count > 0) { plan.Errors.Add(n + " " + exact + L.T("은(는) ") + string.Join(", ", broken.Select(b => b.From + L.T("의 요구(") + b.Range + ")")) + L.T("와 맞지 않습니다.")); continue; }
                }
                else
                {
                    InstalledPackage have;
                    if (!targets.ContainsKey(n) && !chosen.ContainsKey(n) && proj.Installed.TryGetValue(n, out have) && have.Version != null && !have.MissingFolder
                        && ranges.All(r => r.Range.Satisfies(have.Version)))
                        continue;   // what is installed already fits
                    var versions = cat.Candidates(n, From(n));
                    if (versions.Count == 0)
                    {
                        if (failed.Add(n)) plan.Errors.Add(n + L.T("을(를) 제공하는 저장소가 없습니다") + (why.ContainsKey(n) ? " (" + why[n] + ")" : "") + ".");
                        continue;
                    }
                    bool pre = prerelease || ranges.Any(r => r.Range.MentionsPrerelease);
                    var fitting = versions.Where(v => pre || !v.Version.IsPrerelease).Where(v => ranges.All(r => r.Range.Satisfies(v.Version))).ToList();
                    pick = fitting.FirstOrDefault(v => proj.UnityAllows(v.Unity));
                    if (pick == null)
                    {
                        if (failed.Add(n))
                            plan.Errors.Add(fitting.Count > 0
                                ? n + L.T("의 맞는 버전은 이 프로젝트의 Unity(") + proj.UnityVersion + L.T(")보다 새 Unity가 필요합니다.")
                                : n + ": " + string.Join(", ", ranges.Select(r => r.From + L.T("의 요구(") + r.Range + ")")) + L.T("를 모두 만족하는 버전이 없습니다."));
                        continue;
                    }
                }
                PackageVersion before;
                if (chosen.TryGetValue(n, out before) && before == pick) continue;
                chosen[n] = pick;
                foreach (var d in pick.Deps)
                {
                    VersionRange r;
                    if (!VersionRange.TryParse(d.Value, out r)) { plan.Errors.Add(pick + L.T("의 의존성 ") + d.Key + L.T(" 범위(") + d.Value + L.T(")를 읽을 수 없습니다.")); continue; }
                    if (!why.ContainsKey(d.Key)) why[d.Key] = pick.Title + L.T("에 필요");
                    PackageVersion c;
                    InstalledPackage have;
                    if (chosen.TryGetValue(d.Key, out c)) { if (!r.Satisfies(c.Version)) queue.Enqueue(d.Key); }
                    else if (!(proj.Installed.TryGetValue(d.Key, out have) && have.Version != null && !have.MissingFolder && r.Satisfies(have.Version))) queue.Enqueue(d.Key);
                }
                // installed packages that pin this one differently are already in "ranges"
            }
            if (queue.Count > 0) plan.Errors.Add(L.T("의존성을 정리하지 못했습니다 (서로 맞지 않는 요구가 반복됩니다)."));

            // order: dependencies before what needs them
            var done = new HashSet<string>(StringComparer.Ordinal);
            void Visit(string n, int depth)
            {
                if (depth > 64 || done.Contains(n) || !chosen.ContainsKey(n)) return;
                done.Add(n);
                foreach (var d in chosen[n].Deps.Keys) Visit(d, depth + 1);
                InstalledPackage have;
                proj.Installed.TryGetValue(n, out have);
                plan.Steps.Add(new PlanStep { Package = chosen[n], Replaces = have, Direct = targets.ContainsKey(n) || (have?.Direct ?? false), Why = why.TryGetValue(n, out var w) ? w : "" });
            }
            foreach (var n in chosen.Keys.ToList()) Visit(n, 0);
            // the asked-for packages last, in dependency order among themselves
            var asked = plan.Steps.Where(s => targets.ContainsKey(s.Package.Name)).ToList();
            plan.Steps.RemoveAll(s => targets.ContainsKey(s.Package.Name));
            plan.Steps.AddRange(asked);
            plan.Steps.RemoveAll(s => s.Replaces != null && s.Replaces.Version != null && !s.Replaces.MissingFolder && s.Replaces.Version.Equals(s.Package.Version) && !targets.ContainsKey(s.Package.Name));

            foreach (var s in plan.Steps)
            {
                string okey, oname;
                bool picked = From(s.Package.Name) != null;
                if (cat.Origins != null && cat.Origins.TryGet(s.Package.Name, out okey, out oname) && s.Package.Repo?.Key != okey)
                    // still asked about when the user picked it: another repository is another publisher to trust
                    plan.Moved.Add(picked
                        ? s.Package.Title + L.T("은(는) 전에 '") + oname + L.T("' 저장소에서 받았는데, 고른 대로 '") + s.Package.Repo + L.T("' 저장소의 것으로 바꿉니다.")
                        : s.Package.Title + L.T("은(는) 전에 '") + oname + L.T("' 저장소에서 받았는데, 이번에는 '") + s.Package.Repo + L.T("' 저장소의 것입니다. 전의 저장소에서는 더 이상 받을 수 없습니다."));
                List<Repository> shared;
                if (picked) { }   // the user chose among them knowingly
                else if (cat.SharedNames.TryGetValue(s.Package.Name, out shared))
                    plan.Notes.Add(s.Package.Name + L.T("은(는) 여러 저장소(") + string.Join(", ", shared) + L.T(")가 제공합니다. ") + s.Package.Repo + L.T("의 것을 설치합니다."));
            }
            plan.Legacy.AddRange(Legacy.Find(proj, plan.Steps, plan.Notes));
            return plan;
        }

        /// <summary>
        /// What the project asks for but doesn't have (a project from git, a deleted folder): each package in
        /// vpm-manifest.json without its folder, at exactly the locked version, and any dependency of an installed
        /// package that is not there at all. Never a different version than the locked one: if no repository has
        /// it, the plan says so instead of picking another.
        /// </summary>
        public static Dictionary<string, SemVer> Missing(ProjectState proj)
        {
            var t = new Dictionary<string, SemVer>(StringComparer.Ordinal);
            foreach (var p in proj.Installed.Values)
                if (p.MissingFolder) t[p.Name] = p.Version;
            foreach (var p in proj.Installed.Values)
                if (!p.MissingFolder)
                    foreach (var d in p.Deps.Keys)
                        if (!proj.Installed.ContainsKey(d) && Haetae.VpmManifest.NameRx.IsMatch(d)) t[d] = null;
            return t;
        }

        public static Plan ForRemove(ProjectState proj, string name) => ForRemove(proj, new[] { name });

        /// <summary>Several packages at once: one that another stays to use blocks the lot, unless that other goes too.</summary>
        public static Plan ForRemove(ProjectState proj, IEnumerable<string> names)
        {
            var gone = names.Distinct(StringComparer.Ordinal).ToList();
            var plan = new Plan { Target = gone.FirstOrDefault(), Remove = true };
            plan.Gone.AddRange(gone);
            if (gone.Count == 0) { plan.Errors.Add(L.T("지울 패키지를 고르세요.")); return plan; }
            var set = new HashSet<string>(gone, StringComparer.Ordinal);
            foreach (var name in gone)
            {
                if (!proj.Installed.TryGetValue(name, out var ip)) { plan.Errors.Add(name + L.T("은(는) 이 프로젝트에 설치되어 있지 않습니다.")); continue; }
                var users = proj.Installed.Values.Where(p => !set.Contains(p.Name) && p.Deps.ContainsKey(name)).Select(p => p.Title).ToList();
                if (users.Count == 0) continue;
                plan.Errors.Add((gone.Count == 1 ? "" : ip.Title + ": ") + string.Join(", ", users) + L.T("이(가) 쓰고 있어서 지울 수 없습니다. 함께 고르면 같이 지울 수 있습니다."));
            }
            return plan;
        }

        sealed class Need { public VersionRange Range; public string From; }

        /// <summary>
        /// Every range on this name, from what stays installed and from what will be installed.
        /// A need the project already breaks today (VCC lets that happen) is not this action's doing: it is noted, not enforced.
        /// </summary>
        static List<Need> Constraints(ProjectState proj, Dictionary<string, PackageVersion> chosen, string name, Plan plan = null)
        {
            var l = new List<Need>();
            InstalledPackage now;
            proj.Installed.TryGetValue(name, out now);
            foreach (var p in proj.Installed.Values)
            {
                if (chosen.ContainsKey(p.Name)) continue;   // being replaced: its new version speaks instead
                string r; VersionRange vr;
                if (!p.Deps.TryGetValue(name, out r) || !VersionRange.TryParse(r, out vr)) continue;
                if (now?.Version != null && !now.MissingFolder && !vr.Satisfies(now.Version))
                {
                    var note = p.Title + L.T("은(는) ") + name + " " + vr + L.T("을(를) 요구하지만, 이미 ") + now.Version + L.T("이(가) 설치되어 있어 지금도 맞지 않는 상태입니다.");
                    if (plan != null && !plan.Notes.Contains(note)) plan.Notes.Add(note);
                    continue;
                }
                l.Add(new Need { Range = vr, From = p.Title });
            }
            foreach (var c in chosen.Values)
            {
                string r; VersionRange vr;
                if (c.Deps.TryGetValue(name, out r) && VersionRange.TryParse(r, out vr)) l.Add(new Need { Range = vr, From = c.Title });
            }
            return l;
        }
    }
}
