using System;
using System.Collections.Generic;
using System.Globalization;

namespace HaetaePm
{
    /// <summary>A semantic version (major.minor.patch[-pre][+build]). Build metadata is kept but ignored when comparing.</summary>
    public sealed class SemVer : IComparable<SemVer>, IEquatable<SemVer>
    {
        public readonly int Major, Minor, Patch;
        public readonly string Pre;   // "" for a release
        readonly string text;

        SemVer(int major, int minor, int patch, string pre, string text)
        {
            Major = major; Minor = minor; Patch = patch; Pre = pre ?? ""; this.text = text;
        }

        public bool IsPrerelease => Pre.Length > 0;
        public override string ToString() => text;

        public static SemVer Parse(string s)
        {
            SemVer v;
            if (!TryParse(s, out v)) throw new FormatException("not a version: " + s);
            return v;
        }

        public static bool TryParse(string s, out SemVer v)
        {
            v = null;
            if (string.IsNullOrEmpty(s) || s.Length > 128) return false;
            s = s.Trim();
            string core = s, pre = "";
            int plus = core.IndexOf('+');
            if (plus >= 0) core = core.Substring(0, plus);
            int dash = core.IndexOf('-');
            if (dash >= 0) { pre = core.Substring(dash + 1); core = core.Substring(0, dash); if (pre.Length == 0) return false; }
            var parts = core.Split('.');
            if (parts.Length != 3) return false;
            int a, b, c;
            if (!Num(parts[0], out a) || !Num(parts[1], out b) || !Num(parts[2], out c)) return false;
            foreach (var id in pre.Split('.')) if (pre.Length > 0 && !ValidId(id)) return false;
            v = new SemVer(a, b, c, pre, s);
            return true;
        }

        internal static bool Num(string s, out int n)
        {
            n = 0;
            if (s.Length == 0 || s.Length > 9) return false;
            foreach (var ch in s) if (ch < '0' || ch > '9') return false;
            return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n);
        }

        static bool ValidId(string id)
        {
            if (id.Length == 0) return false;
            foreach (var ch in id) if (!(char.IsAsciiLetterOrDigit(ch) || ch == '-')) return false;
            return true;
        }

        public int CompareTo(SemVer o)
        {
            if (o == null) return 1;
            int c = Major.CompareTo(o.Major); if (c != 0) return c;
            c = Minor.CompareTo(o.Minor); if (c != 0) return c;
            c = Patch.CompareTo(o.Patch); if (c != 0) return c;
            if (Pre.Length == 0 || o.Pre.Length == 0) return o.Pre.Length.CompareTo(Pre.Length) == 0 ? 0 : (Pre.Length == 0 ? 1 : -1);
            var x = Pre.Split('.'); var y = o.Pre.Split('.');
            for (int i = 0; i < Math.Min(x.Length, y.Length); i++)
            {
                int nx, ny;
                bool ix = Num(x[i], out nx), iy = Num(y[i], out ny);
                if (ix && iy) c = nx.CompareTo(ny);
                else if (ix) c = -1;
                else if (iy) c = 1;
                else c = string.CompareOrdinal(x[i], y[i]);
                if (c != 0) return Math.Sign(c);
            }
            return x.Length.CompareTo(y.Length);
        }

        public bool Equals(SemVer o) => o != null && CompareTo(o) == 0;
        public override bool Equals(object o) => Equals(o as SemVer);
        public override int GetHashCode() => HashCode.Combine(Major, Minor, Patch, Pre);

        public static bool operator ==(SemVer a, SemVer b) => ReferenceEquals(a, b) || (!ReferenceEquals(a, null) && a.Equals(b));
        public static bool operator !=(SemVer a, SemVer b) => !(a == b);
        public static bool operator <(SemVer a, SemVer b) => a.CompareTo(b) < 0;
        public static bool operator >(SemVer a, SemVer b) => a.CompareTo(b) > 0;
        public static bool operator <=(SemVer a, SemVer b) => a.CompareTo(b) <= 0;
        public static bool operator >=(SemVer a, SemVer b) => a.CompareTo(b) >= 0;
    }

    /// <summary>
    /// A version range as VPM writes it in vpmDependencies: npm-style ranges, except that a bare full version
    /// ("3.1.11") means that version or newer, as VCC treats it.
    /// </summary>
    public sealed class VersionRange
    {
        sealed class Cmp { public string Op; public SemVer V; }
        readonly List<List<Cmp>> alternatives = new List<List<Cmp>>();
        readonly string text;
        /// <summary>The range itself names a prerelease, so prereleases may match it.</summary>
        public bool MentionsPrerelease { get; private set; }

        VersionRange(string text) { this.text = text; }
        public override string ToString() => text;

        public static VersionRange Any => Parse("*");

        public static VersionRange Parse(string s)
        {
            VersionRange r;
            if (!TryParse(s, out r)) throw new FormatException("not a version range: " + s);
            return r;
        }

        public static bool TryParse(string s, out VersionRange range)
        {
            range = null;
            if (s == null || s.Length > 256) return false;
            var r = new VersionRange(s.Trim());
            foreach (var altRaw in s.Split(new[] { "||" }, StringSplitOptions.None))
            {
                var alt = new List<Cmp>();
                var tokens = new List<string>(altRaw.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries));
                // join "op version" written with a space (">= 1.0.0")
                for (int i = 0; i < tokens.Count - 1; i++)
                    if (IsOp(tokens[i])) { tokens[i] += tokens[i + 1]; tokens.RemoveAt(i + 1); }
                if (tokens.Count == 3 && tokens[1] == "-")
                {
                    // hyphen range: a - b
                    if (!AddPartial(alt, ">=", tokens[0], r) || !AddUpper(alt, tokens[2], r)) return false;
                }
                else if (tokens.Count == 0) alt.Add(new Cmp { Op = ">=", V = SemVer.Parse("0.0.0") });
                else
                    foreach (var t in tokens) if (!AddToken(alt, t, r)) return false;
                r.alternatives.Add(alt);
            }
            range = r;
            return true;
        }

        static bool IsOp(string t) => t == ">=" || t == "<=" || t == ">" || t == "<" || t == "=" || t == "^" || t == "~";

        static bool AddToken(List<Cmp> alt, string t, VersionRange r)
        {
            string op = "";
            foreach (var o in new[] { ">=", "<=", ">", "<", "=", "^", "~" })
                if (t.StartsWith(o, StringComparison.Ordinal)) { op = o; t = t.Substring(o.Length); break; }
            if (t.StartsWith("v", StringComparison.Ordinal)) t = t.Substring(1);
            int[] p; string pre; int given;
            if (!Partial(t, out p, out pre, out given)) return false;
            if (pre.Length > 0) r.MentionsPrerelease = true;
            if (given == 0) { alt.Add(new Cmp { Op = ">=", V = V(0, 0, 0, "") }); return true; }   // * or x
            var low = V(p[0], p[1], p[2], pre);
            switch (op)
            {
                case "":
                case "=":
                    if (given == 3)
                    {
                        // VPM: a bare full version is a minimum; "=1.2.3" is exact
                        alt.Add(new Cmp { Op = op == "=" ? "=" : ">=", V = low });
                        return true;
                    }
                    alt.Add(new Cmp { Op = ">=", V = low });
                    alt.Add(new Cmp { Op = "<", V = given == 1 ? V(p[0] + 1, 0, 0, "") : V(p[0], p[1] + 1, 0, "") });
                    return true;
                case ">=": alt.Add(new Cmp { Op = ">=", V = low }); return true;
                case ">":
                    if (given == 3) alt.Add(new Cmp { Op = ">", V = low });
                    else alt.Add(new Cmp { Op = ">=", V = given == 1 ? V(p[0] + 1, 0, 0, "") : V(p[0], p[1] + 1, 0, "") });
                    return true;
                case "<": alt.Add(new Cmp { Op = "<", V = low }); return true;
                case "<=":
                    if (given == 3) alt.Add(new Cmp { Op = "<=", V = low });
                    else alt.Add(new Cmp { Op = "<", V = given == 1 ? V(p[0] + 1, 0, 0, "") : V(p[0], p[1] + 1, 0, "") });
                    return true;
                case "~":
                    alt.Add(new Cmp { Op = ">=", V = low });
                    alt.Add(new Cmp { Op = "<", V = given == 1 ? V(p[0] + 1, 0, 0, "") : V(p[0], p[1] + 1, 0, "") });
                    return true;
                case "^":
                    alt.Add(new Cmp { Op = ">=", V = low });
                    SemVer up;
                    if (p[0] > 0 || given == 1) up = V(p[0] + 1, 0, 0, "");
                    else if (p[1] > 0 || given == 2) up = V(0, p[1] + 1, 0, "");
                    else up = V(0, 0, p[2] + 1, "");
                    alt.Add(new Cmp { Op = "<", V = up });
                    return true;
            }
            return false;
        }

        static bool AddPartial(List<Cmp> alt, string op, string t, VersionRange r)
        {
            int[] p; string pre; int given;
            if (!Partial(t, out p, out pre, out given)) return false;
            if (pre.Length > 0) r.MentionsPrerelease = true;
            alt.Add(new Cmp { Op = op, V = V(p[0], p[1], p[2], pre) });
            return true;
        }

        static bool AddUpper(List<Cmp> alt, string t, VersionRange r)
        {
            int[] p; string pre; int given;
            if (!Partial(t, out p, out pre, out given)) return false;
            if (pre.Length > 0) r.MentionsPrerelease = true;
            if (given == 3) alt.Add(new Cmp { Op = "<=", V = V(p[0], p[1], p[2], pre) });
            else if (given > 0) alt.Add(new Cmp { Op = "<", V = given == 1 ? V(p[0] + 1, 0, 0, "") : V(p[0], p[1] + 1, 0, "") });
            return true;
        }

        /// <summary>"1", "1.2", "1.2.3", "1.x", "*", with an optional prerelease on a full version. given = how many numbers were written.</summary>
        static bool Partial(string t, out int[] p, out string pre, out int given)
        {
            p = new int[3]; pre = ""; given = 0;
            if (t.Length == 0) return false;
            int plus = t.IndexOf('+');
            if (plus >= 0) t = t.Substring(0, plus);
            int dash = t.IndexOf('-');
            if (dash >= 0) { pre = t.Substring(dash + 1); t = t.Substring(0, dash); if (pre.Length == 0) return false; }
            var parts = t.Split('.');
            if (parts.Length > 3) return false;
            for (int i = 0; i < parts.Length; i++)
            {
                var s = parts[i];
                if (s == "x" || s == "X" || s == "*") { if (pre.Length > 0) return false; break; }
                int n;
                if (!SemVer.Num(s, out n)) return false;
                p[i] = n; given = i + 1;
            }
            if (pre.Length > 0 && given != 3) return false;
            return true;
        }

        static SemVer V(int a, int b, int c, string pre) => SemVer.Parse(a + "." + b + "." + c + (pre.Length > 0 ? "-" + pre : ""));

        public bool Satisfies(SemVer v)
        {
            foreach (var alt in alternatives)
            {
                bool ok = true;
                foreach (var c in alt)
                {
                    int d = v.CompareTo(c.V);
                    switch (c.Op)
                    {
                        case ">=": ok = d >= 0; break;
                        case ">": ok = d > 0; break;
                        case "<=": ok = d <= 0; break;
                        case "<": ok = d < 0; break;
                        case "=": ok = d == 0; break;
                    }
                    if (!ok) break;
                }
                if (ok) return true;
            }
            return false;
        }
    }
}
