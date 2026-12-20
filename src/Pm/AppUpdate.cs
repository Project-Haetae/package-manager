using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HaetaePm
{
    /// <summary>
    /// Whether a newer release of this app is out. Only the version number is read (once a day, through Haetae's
    /// https-only fetcher); nothing is downloaded or installed: the release page opens in the browser.
    /// </summary>
    public static class AppUpdate
    {
        public const string Api = "https://api.github.com/repos/Project-Haetae/package-manager/releases?per_page=20";
        public const string Page = "https://github.com/Project-Haetae/package-manager/releases";
        static readonly TimeSpan Every = TimeSpan.FromHours(24);

        static string CacheFile(AppPaths p) => Path.Combine(p.DataFolder, "update-check.txt");
        static string OffFile(AppPaths p) => Path.Combine(p.DataFolder, "update-check-off.txt");

        public static bool Enabled(AppPaths p) => !File.Exists(OffFile(p));

        public static void SetEnabled(AppPaths p, bool on)
        {
            try
            {
                if (on) File.Delete(OffFile(p));
                else { Directory.CreateDirectory(p.DataFolder); File.WriteAllText(OffFile(p), DateTime.UtcNow.ToString("o")); }
            }
            catch (Exception) { }
        }

        /// <summary>
        /// The highest version among the releases in the API's answer (a list). Drafts and versions with a pre-release
        /// part (0.2.0-beta) are skipped; GitHub's own pre-release mark is not, as this experimental app's releases carry it.
        /// </summary>
        public static SemVer ParseLatest(string json)
        {
            try
            {
                var list = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = 16 }) as JsonArray;
                if (list == null) return null;
                SemVer best = null;
                foreach (var n in list)
                {
                    if (n is not JsonObject o) continue;
                    if (o["draft"] is JsonValue d && d.TryGetValue(out bool draft) && draft) continue;
                    var tag = o["tag_name"] is JsonValue tv && tv.TryGetValue(out string t) ? t : null;
                    if (tag == null || tag.Length > 40 || !tag.StartsWith("v", StringComparison.Ordinal)) continue;
                    if (SemVer.TryParse(tag.Substring(1), out var v) && !v.IsPrerelease && (best == null || v > best)) best = v;
                }
                return best;
            }
            catch (Exception) { return null; }
        }

        /// <summary>The app's own version (from the release build); null in a build without one.</summary>
        public static SemVer Current(System.Reflection.Assembly a)
        {
            var info = (Attribute.GetCustomAttribute(a, typeof(System.Reflection.AssemblyInformationalVersionAttribute)) as System.Reflection.AssemblyInformationalVersionAttribute)?.InformationalVersion;
            if (string.IsNullOrEmpty(info)) return null;
            return SemVer.TryParse(info.Split('+')[0], out var v) ? v : null;
        }

        /// <summary>
        /// A newer release than <paramref name="current"/>, or null. Asks at most once a day (the answer is kept in our
        /// folder); any failure is quiet. <paramref name="get"/> is for tests.
        /// </summary>
        public static SemVer Check(AppPaths p, SemVer current, Func<string, byte[]> get = null, DateTime? now = null)
        {
            if (current == null || !Enabled(p)) return null;
            var at = now ?? DateTime.UtcNow;
            SemVer latest = null;
            bool fresh = false;
            try
            {
                var line = File.Exists(CacheFile(p)) ? File.ReadAllText(CacheFile(p)).Trim() : "";
                var parts = line.Split('\t');
                if (parts.Length == 2 && DateTime.TryParse(parts[0], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when))
                {
                    SemVer.TryParse(parts[1], out latest);
                    fresh = when <= at && at - when < Every;
                }
            }
            catch (Exception) { }
            if (!fresh)
            {
                try
                {
                    get ??= url => Haetae.VpmFetch.Download(url, new Haetae.FetchOptions { MaxBytes = 1 << 20, TimeoutSeconds = 15 }, null);
                    var asked = ParseLatest(Encoding.UTF8.GetString(get(Api)));
                    if (asked != null) latest = asked;
                    Directory.CreateDirectory(p.DataFolder);
                    File.WriteAllText(CacheFile(p), at.ToUniversalTime().ToString("o") + "\t" + (latest?.ToString() ?? ""));
                }
                catch (Exception) { }
            }
            return latest != null && latest > current ? latest : null;
        }
    }
}
