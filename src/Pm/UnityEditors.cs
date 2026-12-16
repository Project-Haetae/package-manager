using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HaetaePm
{
    /// <summary>
    /// The Unity editors Unity Hub installed, read from Hub's folders and files only. An editor is opened only at the
    /// project's exact version (another version may convert the project), and only a Unity.exe whose Authenticode
    /// signature Windows trusts and names Unity Technologies: Hub's settings are files any program could edit.
    /// </summary>
    public static class UnityEditors
    {
        static readonly Regex VersionRx = new Regex(@"^\d{4,5}\.\d+\.\d+[abfpx]\d+", RegexOptions.CultureInvariant);

        public sealed class Editor { public string Version, Exe; public bool Added; public override string ToString() => Version + " " + Exe; }

        static string AddedFile(AppPaths p) => Path.Combine(p.DataFolder, "editors.txt");

        /// <summary>Hub's editors and the ones added in this app.</summary>
        public static List<Editor> All(AppPaths p, string hubSettingsFolder = null)
        {
            var l = All(hubSettingsFolder);
            foreach (var e in Added(p))
                if (!l.Any(x => string.Equals(x.Exe, e.Exe, StringComparison.OrdinalIgnoreCase))) l.Add(e);
            return l;
        }

        /// <summary>Editors added here by hand; their version is read from the file (Unity writes it there), nothing is run.</summary>
        public static List<Editor> Added(AppPaths p)
        {
            var l = new List<Editor>();
            try
            {
                if (!File.Exists(AddedFile(p))) return l;
                foreach (var line in File.ReadAllLines(AddedFile(p)))
                {
                    var exe = line.Trim();
                    if (exe.Length == 0 || !File.Exists(exe)) continue;
                    var v = VersionOf(exe);
                    if (v != null) l.Add(new Editor { Version = v, Exe = Path.GetFullPath(exe), Added = true });
                }
            }
            catch (Exception) { }
            return l;
        }

        public static string VersionOf(string exe)
        {
            try { var m = VersionRx.Match(FileVersionInfo.GetVersionInfo(exe).ProductVersion ?? ""); return m.Success ? m.Value : null; }
            catch (Exception) { return null; }
        }

        /// <summary>Why this file cannot be added as an editor, or null (then version holds its version).</summary>
        public static string AddProblem(AppPaths p, string exe, out string version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return L.T("파일을 찾지 못했습니다.");
            if (!string.Equals(Path.GetFileName(exe), "Unity.exe", StringComparison.OrdinalIgnoreCase)) return L.T("Unity 에디터의 Unity.exe를 고르세요.");
            if ((new FileInfo(exe).Attributes & FileAttributes.ReparsePoint) != 0) return L.T("링크 파일은 쓰지 않습니다.");
            version = VersionOf(exe);
            if (version == null) return L.T("이 파일에서 Unity 버전을 읽지 못했습니다.");
            var why = SignatureProblem(exe);
            if (why != null) return why;
            if (All(p).Any(e => string.Equals(e.Exe, Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase))) return L.T("이미 있는 에디터입니다.");
            return null;
        }

        public static void Add(AppPaths p, string exe)
        {
            var l = File.Exists(AddedFile(p)) ? File.ReadAllLines(AddedFile(p)).Where(x => x.Trim().Length > 0).ToList() : new List<string>();
            if (l.Any(x => string.Equals(x.Trim(), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase))) return;
            l.Add(Path.GetFullPath(exe));
            Directory.CreateDirectory(p.DataFolder);
            File.WriteAllLines(AddedFile(p), l);
        }

        public static void Remove(AppPaths p, string exe)
        {
            if (!File.Exists(AddedFile(p))) return;
            var l = File.ReadAllLines(AddedFile(p)).Where(x => x.Trim().Length > 0 && !string.Equals(x.Trim(), exe, StringComparison.OrdinalIgnoreCase)).ToList();
            File.WriteAllLines(AddedFile(p), l);
        }

        /// <summary>Every editor found, as (version, Unity.exe). Nothing is run.</summary>
        public static List<Editor> All(string hubSettingsFolder = null)
        {
            var list = new List<Editor>();
            var roots = new List<string>();
            foreach (var pf in new[] { Environment.GetEnvironmentVariable("ProgramW6432"), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
                if (!string.IsNullOrEmpty(pf)) roots.Add(Path.Combine(pf, "Unity", "Hub", "Editor"));
            var hub = hubSettingsFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UnityHub");
            try
            {
                var sec = Path.Combine(hub, "secondaryInstallPath.json");
                if (File.Exists(sec) && new FileInfo(sec).Length < 64 << 10 && JsonNode.Parse(File.ReadAllText(sec)) is JsonValue v && v.TryGetValue(out string s) && !string.IsNullOrWhiteSpace(s)) roots.Add(s);
            }
            catch (Exception) { }
            foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    if (!Directory.Exists(root)) continue;
                    foreach (var dir in Directory.GetDirectories(root))
                    {
                        var m = VersionRx.Match(Path.GetFileName(dir));
                        var exe = Path.Combine(dir, "Editor", "Unity.exe");
                        if (m.Success && File.Exists(exe)) list.Add(new Editor { Version = m.Value, Exe = Path.GetFullPath(exe) });
                    }
                }
                catch (Exception) { }
            }
            // editors added in Hub by hand ("Locate")
            try
            {
                var ev = Path.Combine(hub, "editors-v2.json");
                if (File.Exists(ev) && new FileInfo(ev).Length < 4 << 20 && JsonNode.Parse(File.ReadAllText(ev))?["data"] is JsonArray data)
                    foreach (var e in data.OfType<JsonObject>())
                    {
                        var ver = Catalog.Str(e, "version");
                        var locs = e["location"] is JsonArray a ? a.Select(x => x is JsonValue xv && xv.TryGetValue(out string t) ? t : null) : new[] { Catalog.Str(e, "location") };
                        foreach (var loc in locs)
                            if (ver != null && VersionRx.IsMatch(ver) && loc != null && loc.EndsWith("Unity.exe", StringComparison.OrdinalIgnoreCase) && File.Exists(loc))
                                list.Add(new Editor { Version = VersionRx.Match(ver).Value, Exe = Path.GetFullPath(loc) });
                    }
            }
            catch (Exception) { }
            return list.GroupBy(e => e.Exe, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        }

        /// <summary>The editor of exactly this version, the plain build before an architecture variant; null when none.</summary>
        public static Editor For(string version, IEnumerable<Editor> all) =>
            string.IsNullOrEmpty(version) ? null : all.Where(e => e.Version == version).OrderBy(e => e.Exe.Length).FirstOrDefault();

        /// <summary>Windows trusts the file's signature and it was signed by Unity Technologies. Null when fine, else why not.</summary>
        public static string SignatureProblem(string exe)
        {
            if (!OperatingSystem.IsWindows()) return L.T("Windows에서만 서명을 확인할 수 있습니다.");
            if (Verify(exe) != 0) return L.T("Windows가 이 파일의 서명을 신뢰하지 않습니다.");
            try
            {
#pragma warning disable SYSLIB0057
                var subject = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(exe).Subject ?? "";
#pragma warning restore SYSLIB0057
                if (subject.IndexOf("Unity Technologies", StringComparison.OrdinalIgnoreCase) < 0) return L.T("Unity Technologies가 서명한 파일이 아닙니다: ") + subject;
            }
            catch (Exception e) { return L.T("서명을 읽지 못했습니다: ") + e.Message; }
            return null;
        }

        /// <summary>Starts the editor on the project, without a shell, with nothing but the project path.</summary>
        public static void Open(Editor e, string projectPath)
        {
            var psi = new ProcessStartInfo(e.Exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(e.Exe) };
            psi.ArgumentList.Add("-projectPath");
            psi.ArgumentList.Add(projectPath);
            Process.Start(psi)?.Dispose();
        }

        // ---- WinVerifyTrust (Authenticode), no network: revocation is not fetched

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FileInfoW { public uint cbStruct; public string pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject; }

        [StructLayout(LayoutKind.Sequential)]
        struct TrustData
        {
            public uint cbStruct; public IntPtr pPolicyCallbackData, pSIPClientData; public uint dwUIChoice, fdwRevocationChecks, dwUnionChoice;
            public IntPtr pFile; public uint dwStateAction; public IntPtr hWVTStateData, pwszURLReference; public uint dwProvFlags, dwUIContext; public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid action, ref TrustData data);

        static int Verify(string path)
        {
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");   // WINTRUST_ACTION_GENERIC_VERIFY_V2
            var fi = new FileInfoW { cbStruct = (uint)Marshal.SizeOf<FileInfoW>(), pcwszFilePath = path };
            var pFile = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfoW>());
            try
            {
                Marshal.StructureToPtr(fi, pFile, false);
                var d = new TrustData
                {
                    cbStruct = (uint)Marshal.SizeOf<TrustData>(), dwUIChoice = 2 /* none */, fdwRevocationChecks = 0, dwUnionChoice = 1 /* file */,
                    pFile = pFile, dwStateAction = 1 /* verify */, dwProvFlags = 0x1000 /* cache-only URL retrieval */,
                };
                int r = WinVerifyTrust(IntPtr.Zero, action, ref d);
                d.dwStateAction = 2;   // close
                WinVerifyTrust(IntPtr.Zero, action, ref d);
                return r;
            }
            finally
            {
                Marshal.DestroyStructure<FileInfoW>(pFile);
                Marshal.FreeHGlobal(pFile);
            }
        }
    }
}
