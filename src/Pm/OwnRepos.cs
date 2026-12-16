using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace HaetaePm
{
    /// <summary>
    /// Repositories added in this app (VCC's own list stays read only). Kept in our folder: the address and name
    /// in repos.tsv, the listing beside the refreshed ones. A repository is added only after its list was fetched and
    /// shown: what it offers, and which names it shares with repositories already in use.
    /// </summary>
    public static class OwnRepos
    {
        public sealed class Entry { public string Url, Name; }

        static string FileOf(AppPaths p) => Path.Combine(p.DataFolder, "repos.tsv");

        public static List<Entry> List(AppPaths p)
        {
            var l = new List<Entry>();
            try
            {
                var f = FileOf(p);
                if (File.Exists(f))
                    foreach (var line in File.ReadAllLines(f, Encoding.UTF8))
                    {
                        var c = line.Split('\t');
                        Uri u;
                        if (c[0].Length > 0 && AddressProblem(c[0], out u) == null) l.Add(new Entry { Url = u.AbsoluteUri, Name = c.Length > 1 && c[1].Length > 0 ? c[1] : null });
                    }
            }
            catch (Exception) { }
            return l;
        }

        /// <summary>Null when the text is an address we will fetch a list from: https, no user name or password in it, not too long.</summary>
        public static string AddressProblem(string text, out Uri u)
        {
            u = null;
            var t = (text ?? "").Trim();
            if (t.Length == 0) return L.T("주소를 넣어 주세요.");
            if (t.Length > 2000) return L.T("주소가 너무 깁니다.");
            if (t.StartsWith("vcc://", StringComparison.OrdinalIgnoreCase)) return L.T("vcc:// 링크는 아직 받지 않습니다. 링크 안의 https 주소를 넣어 주세요.");
            if (!Uri.TryCreate(t, UriKind.Absolute, out u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp)) { u = null; return L.T("저장소 목록의 주소(https://…)가 아닙니다."); }
            if (u.Scheme != Uri.UriSchemeHttps) { u = null; return L.T("https 주소만 추가할 수 있습니다. http는 오가는 중에 목록이 바뀔 수 있습니다."); }
            if (!string.IsNullOrEmpty(u.UserInfo)) { u = null; return L.T("주소 안에 아이디나 비밀번호가 들어 있는 주소는 받지 않습니다."); }
            return null;
        }

        public sealed class Look
        {
            public Repository Repo;
            public List<PackageVersion> Newest = new List<PackageVersion>();
            /// <summary>"name (repositories that already offer it)".</summary>
            public List<string> Shared = new List<string>();
        }

        /// <summary>The list as it would be added: read into a catalog of its own, compared with the repositories in use.</summary>
        public static Look Preview(byte[] listing, string url, Catalog existing)
        {
            var c = new Catalog();
            c.AddListingText(Encoding.UTF8.GetString(listing), null, url, false);
            c.Finish();
            var look = new Look { Repo = c.Repos[0] };
            foreach (var n in c.Names.OrderBy(x => x, StringComparer.Ordinal))
            {
                var v = c.Latest(n) ?? c.Versions(n).First();
                look.Newest.Add(v);
                var others = existing?.Versions(n).Select(x => x.Repo).Where(r => r != null).Distinct().ToList();
                if (others != null && others.Count > 0) look.Shared.Add(n + " (" + string.Join(", ", others) + ")");
            }
            return look;
        }

        public static void Add(AppPaths p, string url, string name, byte[] listing)
        {
            Directory.CreateDirectory(p.ListingsFolder);
            var target = Path.Combine(p.ListingsFolder, Listings.FileFor(url));
            var tmp = target + ".tmp";
            File.WriteAllBytes(tmp, listing);
            File.Move(tmp, target, true);
            var l = List(p).Where(e => !Same(e.Url, url)).ToList();
            l.Add(new Entry { Url = url, Name = name });
            Save(p, l);
        }

        public static void Remove(AppPaths p, string url)
        {
            Save(p, List(p).Where(e => !Same(e.Url, url)).ToList());
            try { File.Delete(Path.Combine(p.ListingsFolder, Listings.FileFor(url))); } catch (Exception) { }
        }

        public static bool Same(string a, string b) => string.Equals((a ?? "").Trim().TrimEnd('/'), (b ?? "").Trim().TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

        static void Save(AppPaths p, List<Entry> l)
        {
            Directory.CreateDirectory(p.DataFolder);
            File.WriteAllLines(FileOf(p), l.Select(e => e.Url + "\t" + (e.Name ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ')), new UTF8Encoding(false));
        }
    }
}
