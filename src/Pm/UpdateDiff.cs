using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Haetae;

namespace HaetaePm
{
    /// <summary>
    /// What an update adds. A package that was fine for a long time and then ships an update with network code or a
    /// hook that runs on import is how trusted packages get turned; judged on its own, that update looks like any other
    /// package with those features. This compares it with the version installed in the project: the installed folder is
    /// read and checked in memory the same way (nothing runs), and the capabilities that are new, or graded higher than
    /// before, are listed. It only adds information: no grade is changed.
    /// </summary>
    public static class UpdateDiff
    {
        /// <summary>The worst grade of each capability (위험·주의 only), over the package's files.</summary>
        public static Dictionary<Category, Severity> Capabilities(ScanReport r)
        {
            var caps = new Dictionary<Category, Severity>();
            foreach (var i in r.Items)
                foreach (var f in i.Findings)
                    if (f.Severity >= Severity.Medium && (!caps.TryGetValue(f.Category, out var s) || f.Severity > s)) caps[f.Category] = f.Severity;
            return caps;
        }

        /// <summary>Capabilities the new version has that the installed one did not, or has at a higher grade. Worst first.</summary>
        public static List<KeyValuePair<Category, Severity>> Added(ScanReport installed, ScanReport update)
        {
            var before = Capabilities(installed);
            return Capabilities(update)
                .Where(kv => !before.TryGetValue(kv.Key, out var s) || kv.Value > s)
                .OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).ToList();
        }

        /// <summary>
        /// Checks the installed copy of the package this step replaces and fills in c.ComparedWith and c.NewSince.
        /// Leaves them null when there is nothing to compare with (a new package, a missing folder, a folder that can't be read).
        /// </summary>
        public static void Fill(Checked c, string projectPath, System.Threading.CancellationToken stop = default)
        {
            var have = c.Step.Replaces;
            if (projectPath == null || c.Report == null || c.Error != null || have?.Version == null || have.MissingFolder) return;
            var name = c.Step.Package.Name;
            if (name == null || !VpmManifest.NameRx.IsMatch(name) || name.Contains("..")) return;
            var folder = Path.Combine(projectPath, "Packages", name);
            if (!Directory.Exists(folder)) return;
            ScanReport old;
            try { old = Scanner.ScanZipBytes(LocalPackages.Zip(folder, stop), name + " " + have.Version); }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { return; }
            c.ComparedWith = have.Version;
            c.NewSince = Added(old, c.Report);
        }
    }
}
