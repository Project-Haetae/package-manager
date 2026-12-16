using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace HaetaePm
{
    /// <summary>
    /// A new VRChat project: Unity's settings and nothing that runs. The settings come from VCC's own templates when
    /// they are on this computer (read, never changed), and only the files a template is made of are taken: project
    /// settings (YAML), Unity's package list, .gitignore. No code, no DLL, nothing else from that folder. Without VCC
    /// the project gets only its Unity version and package list, and Unity makes the rest when it first opens it.
    /// The SDK is not in here: it is installed afterwards like any package, checked first.
    /// The project is put together under a hidden name beside its place and moved there only when complete.
    /// </summary>
    public static class NewProject
    {
        public enum Kind { World, Avatar }

        public const string FallbackUnity = "2022.3.22f1";
        const long MaxTemplateFile = 1 << 20;

        public static string Sdk(Kind k) => k == Kind.World ? "com.vrchat.worlds" : "com.vrchat.avatars";

        public sealed class Made { public string Path, UnityVersion; public bool FromTemplate; }

        static readonly string[] Reserved = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };

        /// <summary>Why this cannot be a project folder's name, or null.</summary>
        public static string NameProblem(string name)
        {
            name = name ?? "";
            if (name.Trim().Length == 0) return L.T("프로젝트 이름을 넣으세요.");
            if (name.Length > 64) return L.T("프로젝트 이름은 64자까지 쓸 수 있습니다.");
            if (name != name.Trim() || name.EndsWith(".")) return L.T("이름의 앞뒤에 공백이나 마침표를 쓸 수 없습니다.");
            if (name.StartsWith(".")) return L.T("이름의 앞뒤에 공백이나 마침표를 쓸 수 없습니다.");
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Any(c => c < 32)) return L.T("이름에 폴더 이름으로 쓸 수 없는 글자가 있습니다.");
            var stem = name.Split('.')[0].ToUpperInvariant();
            if (Reserved.Contains(stem)) return L.T("Windows가 따로 쓰는 이름이라 쓸 수 없습니다.");
            return null;
        }

        /// <summary>VCC's template folder for this kind, or null.</summary>
        public static string Template(AppPaths p, Kind k)
        {
            if (string.IsNullOrEmpty(p.VccFolder)) return null;
            var d = Path.Combine(p.VccFolder, "VRCTemplates", k == Kind.World ? "World" : "Avatar");
            return Directory.Exists(Path.Combine(d, "ProjectSettings")) ? d : null;
        }

        /// <summary>The files of a template that are taken (relative, with '/').</summary>
        public static bool Taken(string rel)
        {
            rel = rel.Replace('\\', '/');
            if (rel == ".gitignore" || rel == "Assets/.gitkeep" || rel == "Packages/.gitignore" || rel == "Packages/manifest.json") return true;
            if (rel == "ProjectSettings/ProjectVersion.txt") return true;
            if (rel.StartsWith("ProjectSettings/") && rel.IndexOf('/', "ProjectSettings/".Length) < 0 && rel.EndsWith(".asset", StringComparison.Ordinal)) return true;
            return false;
        }

        public static Made Create(AppPaths p, Kind k, string parent, string name, string unityIfNoTemplate = null)
        {
            var problem = NameProblem(name);
            if (problem != null) throw new IOException(problem);
            parent = Path.GetFullPath(parent);
            var target = Path.Combine(parent, name);
            if (Directory.Exists(target) || File.Exists(target)) throw new IOException(L.T("같은 이름의 폴더가 이미 있습니다: ") + target);
            Directory.CreateDirectory(parent);
            var temp = Path.Combine(parent, ".haetae-new-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var made = new Made { Path = target };
            try
            {
                Directory.CreateDirectory(temp);
                var tpl = Template(p, k);
                if (tpl != null)
                {
                    foreach (var f in new DirectoryInfo(tpl).EnumerateFiles("*", SearchOption.AllDirectories))
                    {
                        var rel = f.FullName.Substring(tpl.Length).TrimStart('\\', '/').Replace('\\', '/');
                        if (!Taken(rel)) continue;
                        if ((f.Attributes & FileAttributes.ReparsePoint) != 0 || f.Length > MaxTemplateFile) continue;
                        if (Linked(tpl, f)) continue;
                        var bytes = File.ReadAllBytes(f.FullName);
                        if (rel.EndsWith(".asset") && !Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 5)).StartsWith("%YAML")) continue;
                        var to = Path.Combine(temp, rel.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(to));
                        File.WriteAllBytes(to, bytes);
                    }
                    made.FromTemplate = File.Exists(Path.Combine(temp, "ProjectSettings", "ProjectVersion.txt"));
                }
                if (!made.FromTemplate)
                {
                    var v = unityIfNoTemplate ?? FallbackUnity;
                    Directory.CreateDirectory(Path.Combine(temp, "ProjectSettings"));
                    File.WriteAllText(Path.Combine(temp, "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: " + v + "\n");
                }
                Directory.CreateDirectory(Path.Combine(temp, "Assets"));
                Directory.CreateDirectory(Path.Combine(temp, "Packages"));
                var manifest = Path.Combine(temp, "Packages", "manifest.json");
                if (!File.Exists(manifest)) File.WriteAllText(manifest, UnityManifest);
                // empty: the SDK is added by an ordinary, checked install
                File.WriteAllText(Path.Combine(temp, "Packages", "vpm-manifest.json"), "{\n  \"dependencies\": {},\n  \"locked\": {}\n}\n");
                made.UnityVersion = ReadVersion(Path.Combine(temp, "ProjectSettings", "ProjectVersion.txt"));
                Directory.Move(temp, target);
                return made;
            }
            catch (Exception)
            {
                try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch (Exception) { }
                throw;
            }
        }

        /// <summary>A file reached through a linked folder inside the template.</summary>
        static bool Linked(string root, FileInfo f)
        {
            for (var d = f.Directory; d != null && d.FullName.Length > root.TrimEnd('\\', '/').Length; d = d.Parent)
                if ((d.Attributes & FileAttributes.ReparsePoint) != 0) return true;
            return false;
        }

        static string ReadVersion(string file)
        {
            try
            {
                foreach (var l in File.ReadAllLines(file))
                    if (l.StartsWith("m_EditorVersion:")) return l.Substring("m_EditorVersion:".Length).Trim();
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>Unity's own packages for a 2022.3 project, as VRChat's templates list them.</summary>
        const string UnityManifest = @"{
  ""dependencies"": {
    ""com.unity.ide.visualstudio"": ""2.0.22"",
    ""com.unity.textmeshpro"": ""2.1.6"",
    ""com.unity.timeline"": ""1.7.5"",
    ""com.unity.ugui"": ""1.0.0"",
    ""com.unity.modules.ai"": ""1.0.0"",
    ""com.unity.modules.animation"": ""1.0.0"",
    ""com.unity.modules.assetbundle"": ""1.0.0"",
    ""com.unity.modules.audio"": ""1.0.0"",
    ""com.unity.modules.cloth"": ""1.0.0"",
    ""com.unity.modules.director"": ""1.0.0"",
    ""com.unity.modules.imageconversion"": ""1.0.0"",
    ""com.unity.modules.imgui"": ""1.0.0"",
    ""com.unity.modules.jsonserialize"": ""1.0.0"",
    ""com.unity.modules.particlesystem"": ""1.0.0"",
    ""com.unity.modules.physics"": ""1.0.0"",
    ""com.unity.modules.physics2d"": ""1.0.0"",
    ""com.unity.modules.screencapture"": ""1.0.0"",
    ""com.unity.modules.terrain"": ""1.0.0"",
    ""com.unity.modules.terrainphysics"": ""1.0.0"",
    ""com.unity.modules.tilemap"": ""1.0.0"",
    ""com.unity.modules.ui"": ""1.0.0"",
    ""com.unity.modules.uielements"": ""1.0.0"",
    ""com.unity.modules.umbra"": ""1.0.0"",
    ""com.unity.modules.unitywebrequest"": ""1.0.0"",
    ""com.unity.modules.unitywebrequestassetbundle"": ""1.0.0"",
    ""com.unity.modules.unitywebrequestaudio"": ""1.0.0"",
    ""com.unity.modules.unitywebrequesttexture"": ""1.0.0"",
    ""com.unity.modules.unitywebrequestwww"": ""1.0.0"",
    ""com.unity.modules.vehicles"": ""1.0.0"",
    ""com.unity.modules.video"": ""1.0.0"",
    ""com.unity.modules.vr"": ""1.0.0"",
    ""com.unity.modules.wind"": ""1.0.0"",
    ""com.unity.modules.xr"": ""1.0.0""
  }
}
";
    }
}
