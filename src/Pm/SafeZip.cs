using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace HaetaePm
{
    /// <summary>
    /// Unpacks a VPM zip into one folder and nowhere else. Refuses paths that climb out, absolute paths, drive or
    /// stream names (':'), Windows device names, names Windows would quietly change (trailing dot or space),
    /// links, duplicate names (two entries that land on one file), and too many or too large files.
    /// Refusing is all-or-nothing for the caller: it unpacks into a fresh staging folder that is thrown away on error.
    /// </summary>
    public static class SafeZip
    {
        public const int MaxEntries = 20000;
        public const long MaxTotal = 2L << 30;

        static readonly HashSet<string> Devices = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        };

        public static void Extract(byte[] zip, string dest, long maxTotal = MaxTotal)
        {
            var root = Path.GetFullPath(dest).TrimEnd(Path.DirectorySeparatorChar);
            Directory.CreateDirectory(root);
            using (var za = new ZipArchive(new MemoryStream(zip, false), ZipArchiveMode.Read))
            {
                if (za.Entries.Count > MaxEntries) throw new InvalidDataException(L.T("zip 안에 파일이 너무 많습니다 (") + za.Entries.Count + L.T("개)."));
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                long total = 0;
                bool hasPackageJson = false;
                var buf = new byte[81920];
                foreach (var e in za.Entries)
                {
                    var name = e.FullName.Replace('\\', '/');
                    if (name.Length == 0) continue;
                    bool isDir = name.EndsWith("/", StringComparison.Ordinal);
                    var key = name.TrimEnd('/');
                    CheckName(key, e.FullName);
                    int mode = (e.ExternalAttributes >> 16) & 0xF000;
                    if (mode == 0xA000) throw new InvalidDataException(L.T("zip 안에 링크가 들어 있어서 풀지 않았습니다: ") + Show(e.FullName));
                    if (!seen.Add(key)) throw new InvalidDataException(L.T("zip 안에 같은 이름의 파일이 두 번 들어 있습니다: ") + Show(e.FullName));
                    // a folder implied by a file path also counts: "a" (file) and "a/b" cannot both exist
                    var full = Path.GetFullPath(Path.Combine(root, key.Replace('/', Path.DirectorySeparatorChar)));
                    if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(L.T("zip 밖으로 나가는 경로가 있어서 풀지 않았습니다: ") + Show(e.FullName));
                    if (isDir) { Directory.CreateDirectory(full); continue; }
                    if (key == "package.json") hasPackageJson = true;
                    Directory.CreateDirectory(Path.GetDirectoryName(full));
                    using (var src = e.Open())
                    using (var dst = new FileStream(full, FileMode.CreateNew, FileAccess.Write))
                    {
                        int n;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            total += n;
                            if (total > maxTotal) throw new InvalidDataException(L.T("압축을 풀면 너무 커집니다."));
                            dst.Write(buf, 0, n);
                        }
                    }
                }
                if (!hasPackageJson) throw new InvalidDataException(L.T("zip 맨 위에 package.json이 없습니다. VPM 패키지 형식이 아닙니다."));
            }
        }

        static void CheckName(string key, string raw)
        {
            if (key.StartsWith("/", StringComparison.Ordinal) || key.IndexOf(':') >= 0)
                throw new InvalidDataException(L.T("zip 안에 절대 경로가 있어서 풀지 않았습니다: ") + Show(raw));
            foreach (var ch in key)
                if (ch < 0x20 || ch == 0x7F || ch == '<' || ch == '>' || ch == '"' || ch == '|' || ch == '?' || ch == '*')
                    throw new InvalidDataException(L.T("zip 안에 쓸 수 없는 문자가 든 이름이 있습니다: ") + Show(raw));
            foreach (var seg in key.Split('/'))
            {
                if (seg.Length == 0 || seg == "." || seg == "..")
                    throw new InvalidDataException(L.T("zip 밖으로 나가거나 이상한 경로가 있어서 풀지 않았습니다: ") + Show(raw));
                if (seg.EndsWith(".", StringComparison.Ordinal) || seg.EndsWith(" ", StringComparison.Ordinal) || seg.StartsWith(" ", StringComparison.Ordinal))
                    throw new InvalidDataException(L.T("Windows가 바꿔 버리는 이름(끝이 점이나 공백)이 있습니다: ") + Show(raw));
                var stem = seg.Split('.')[0];
                if (Devices.Contains(stem)) throw new InvalidDataException(L.T("Windows 장치 이름을 쓴 파일이 있습니다: ") + Show(raw));
            }
        }

        static string Show(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var ch in s) sb.Append(ch < 0x20 || ch == 0x7F ? '?' : ch);
            var t = sb.ToString();
            return t.Length > 160 ? t.Substring(0, 160) + "…" : t;
        }
    }
}
