using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;

namespace HaetaePm
{
    /// <summary>
    /// A whole project as one zip, without what Unity makes again by itself (Library, Temp, Logs, obj, .vs).
    /// Links (junctions, symlinks) are not followed, so nothing outside the project goes in and no loop can form.
    /// The zip is written beside its target under another name and only takes its place when complete.
    /// </summary>
    public static class ProjectBackup
    {
        public static readonly string[] Left = { "Library", "Temp", "Logs", "obj", ".vs" };

        public sealed class Result { public int Files; public long Bytes; public int Links; }

        /// <summary>Why this zip path cannot be used for this project, or null.</summary>
        public static string TargetProblem(string project, string zip)
        {
            string p, z;
            try { p = Path.GetFullPath(project).TrimEnd('\\', '/') + Path.DirectorySeparatorChar; z = Path.GetFullPath(zip); }
            catch (Exception) { return L.T("저장할 위치가 올바르지 않습니다."); }
            if (z.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return L.T("프로젝트 폴더 안에는 백업을 저장할 수 없습니다. 다른 폴더를 고르세요.");
            return null;
        }

        /// <summary>progress(bytes done, bytes in all).</summary>
        public static Result Make(string project, string zip, Action<long, long> progress = null, CancellationToken stop = default)
        {
            var problem = TargetProblem(project, zip);
            if (problem != null) throw new IOException(problem);
            var root = Path.GetFullPath(project).TrimEnd('\\', '/');
            var top = Path.GetFileName(root);
            var r = new Result();
            var files = new List<FileInfo>();
            var empty = new List<DirectoryInfo>();
            Walk(new DirectoryInfo(root), true, files, empty, r, stop);
            long all = files.Sum(f => f.Length), done = 0;

            var dir = Path.GetDirectoryName(Path.GetFullPath(zip));
            Directory.CreateDirectory(dir);
            var tmp = Path.Combine(dir, "." + Path.GetFileName(zip) + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".part");
            try
            {
                using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write))
                using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    var buf = new byte[1 << 16];
                    // empty folders too (an empty Assets is still part of the project)
                    foreach (var d in empty) z.CreateEntry(top + "/" + d.FullName.Substring(root.Length + 1).Replace('\\', '/') + "/");
                    foreach (var f in files)
                    {
                        stop.ThrowIfCancellationRequested();
                        var name = top + "/" + f.FullName.Substring(root.Length + 1).Replace('\\', '/');
                        var e = z.CreateEntry(name, CompressionLevel.Fastest);
                        var t = f.LastWriteTime;
                        if (t.Year >= 1980 && t.Year <= 2107) e.LastWriteTime = t;
                        using (var src = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (var dst = e.Open())
                        {
                            int n;
                            while ((n = src.Read(buf, 0, buf.Length)) > 0)
                            {
                                stop.ThrowIfCancellationRequested();
                                dst.Write(buf, 0, n);
                                done += n;
                                progress?.Invoke(done, all);
                            }
                        }
                        r.Files++;
                    }
                }
                File.Move(tmp, zip, true);
            }
            catch (Exception)
            {
                try { File.Delete(tmp); } catch (Exception) { }
                throw;
            }
            r.Bytes = new FileInfo(zip).Length;
            return r;
        }

        static void Walk(DirectoryInfo d, bool top, List<FileInfo> files, List<DirectoryInfo> empty, Result r, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            int before = files.Count, links = r.Links;
            bool hasDir = false;
            foreach (var f in d.EnumerateFiles())
            {
                if ((f.Attributes & FileAttributes.ReparsePoint) != 0) { r.Links++; continue; }
                files.Add(f);
            }
            foreach (var s in d.EnumerateDirectories())
            {
                if ((s.Attributes & FileAttributes.ReparsePoint) != 0) { r.Links++; continue; }
                if (top && Left.Any(x => string.Equals(x, s.Name, StringComparison.OrdinalIgnoreCase))) continue;
                hasDir = true;
                Walk(s, false, files, empty, r, stop);
            }
            if (!top && !hasDir && files.Count == before && r.Links == links) empty.Add(d);
        }
    }
}
