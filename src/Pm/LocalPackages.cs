using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

namespace HaetaePm
{
    /// <summary>
    /// Package folders on this computer (VCC calls them user packages): the ones added here (local-packages.txt) and
    /// VCC's (read only). Each shows up as a version of the repository "내 컴퓨터의 패키지". Installing one goes the same
    /// way as a download: the folder is packed into a zip in memory, checked, and only then unpacked into the project.
    /// Links inside the folder are not followed and .git is left out; a folder over the size limit is refused.
    /// </summary>
    public static class LocalPackages
    {
        public const string RepoId = "local";
        public const long MaxBytes = 512L << 20;

        public sealed class Entry { public string Folder; public bool FromVcc; }

        static string FileOf(AppPaths p) => Path.Combine(p.DataFolder, "local-packages.txt");

        static List<string> Ours(AppPaths p)
        {
            try { return File.Exists(FileOf(p)) ? File.ReadAllLines(FileOf(p)).Where(l => l.Trim().Length > 0).ToList() : new List<string>(); }
            catch (Exception) { return new List<string>(); }
        }

        static string Key(string f) { try { return Path.GetFullPath(f).TrimEnd('\\', '/'); } catch (Exception) { return f.TrimEnd('\\', '/'); } }

        public static List<Entry> List(AppPaths p)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var l = new List<Entry>();
            foreach (var f in Ours(p)) if (seen.Add(Key(f))) l.Add(new Entry { Folder = Key(f) });
            foreach (var f in VccSettings.Read(p).PackageFolders) if (seen.Add(Key(f))) l.Add(new Entry { Folder = Key(f), FromVcc = true });
            return l;
        }

        /// <summary>The package.json of a folder as a version, or null with why not.</summary>
        public static PackageVersion Read(string folder, Repository repo, out string problem)
        {
            problem = null;
            try
            {
                var di = new DirectoryInfo(folder);
                if (!di.Exists) { problem = L.T("폴더가 없습니다: ") + folder; return null; }
                if ((di.Attributes & FileAttributes.ReparsePoint) != 0) { problem = L.T("폴더가 링크여서 읽지 않았습니다: ") + folder; return null; }
                var pj = new FileInfo(Path.Combine(folder, "package.json"));
                if (!pj.Exists) { problem = L.T("package.json이 없는 폴더입니다: ") + folder; return null; }
                if (pj.Length > 1 << 20 || (pj.Attributes & FileAttributes.ReparsePoint) != 0) { problem = L.T("package.json을 읽지 않았습니다: ") + folder; return null; }
                var o = JsonNode.Parse(File.ReadAllText(pj.FullName, Encoding.UTF8), documentOptions: new JsonDocumentOptions { MaxDepth = 64 }) as JsonObject;
                var name = Catalog.Str(o, "name");
                SemVer v;
                if (name == null || !Haetae.VpmManifest.NameRx.IsMatch(name) || name.Contains("..") || !SemVer.TryParse(Catalog.Str(o, "version"), out v))
                { problem = L.T("package.json의 이름이나 버전이 올바르지 않습니다: ") + folder; return null; }
                if (Haetae.VpmManifest.IsOfficialName(name))
                { problem = L.T("VRChat 공식 이름(") + name + L.T(")을 쓰는 패키지를 건너뛰었습니다. 공식 패키지는 VRChat 저장소에서만 받습니다."); return null; }
                var pv = new PackageVersion
                {
                    Name = name, Version = v, Repo = repo, LocalFolder = Key(folder),
                    DisplayName = Catalog.Str(o, "displayName"), Description = Catalog.Str(o, "description"),
                    Author = Catalog.Str(o, "author") ?? Catalog.Str(o["author"] as JsonObject, "name"), Unity = Catalog.Str(o, "unity"),
                };
                if (o["vpmDependencies"] is JsonObject deps)
                    foreach (var d in deps) { var r = d.Value is JsonValue jv && jv.TryGetValue(out string rs) ? rs : null; if (r != null) pv.Deps[d.Key] = r; }
                return pv;
            }
            catch (Exception e) { problem = L.T("package.json을 읽지 못했습니다: ") + e.Message; return null; }
        }

        /// <summary>Why this folder cannot be added, or null.</summary>
        public static string AddProblem(AppPaths p, string folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) return L.T("폴더를 고르세요.");
            if (List(p).Any(e => string.Equals(e.Folder, Key(folder), StringComparison.OrdinalIgnoreCase))) return L.T("이미 추가한 폴더입니다.");
            string problem;
            return Read(folder, null, out problem) == null ? problem : null;
        }

        public static void Add(AppPaths p, string folder)
        {
            var l = Ours(p);
            if (l.Any(x => string.Equals(Key(x), Key(folder), StringComparison.OrdinalIgnoreCase))) return;
            l.Add(Key(folder));
            Directory.CreateDirectory(p.DataFolder);
            File.WriteAllLines(FileOf(p), l);
        }

        /// <summary>Out of our list (VCC's stay VCC's).</summary>
        public static void Remove(AppPaths p, string folder)
        {
            var l = Ours(p).Where(x => !string.Equals(Key(x), Key(folder), StringComparison.OrdinalIgnoreCase)).ToList();
            Directory.CreateDirectory(p.DataFolder);
            File.WriteAllLines(FileOf(p), l);
        }

        /// <summary>The folder as a zip in memory, the way a downloaded package would come.</summary>
        public static byte[] Zip(string folder, CancellationToken stop = default, long max = MaxBytes)
        {
            var root = Key(folder);
            if ((new DirectoryInfo(root).Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException(L.T("폴더가 링크여서 읽지 않았습니다: ") + root);
            long total = 0;
            using var ms = new MemoryStream();
            using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
                Pack(new DirectoryInfo(root), root, z, ref total, max, stop);
            return ms.ToArray();
        }

        static void Pack(DirectoryInfo d, string root, ZipArchive z, ref long total, long max, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            foreach (var f in d.EnumerateFiles())
            {
                if ((f.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                total += f.Length;
                if (total > max) throw new IOException(L.T("폴더가 너무 커서 넣지 않았습니다 (") + (max >> 20) + " MB)");
                var e = z.CreateEntry(f.FullName.Substring(root.Length + 1).Replace('\\', '/'), CompressionLevel.Fastest);
                using var src = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var dst = e.Open();
                src.CopyTo(dst);
            }
            foreach (var s in d.EnumerateDirectories())
            {
                if ((s.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (string.Equals(s.Name, ".git", StringComparison.OrdinalIgnoreCase)) continue;
                Pack(s, root, z, ref total, max, stop);
            }
        }
    }
}
