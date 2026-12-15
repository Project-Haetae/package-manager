using System.Collections.Generic;
using Haetae;

namespace HaetaePm
{
    /// <summary>
    /// The app's text in Korean or Japanese. The Korean string is the key, as in Haetae: this app's own words come from
    /// L.Ja.cs (generated from loc/ja.tsv by loc/gen.ps1), and anything Haetae already translates falls back to Haetae's table.
    /// The language is Haetae's (Loc.Current), so the check results and the app always speak the same language.
    /// </summary>
    public static partial class L
    {
        public static bool Japanese => Loc.Current == Lang.Japanese;

        public static string T(string ko)
        {
            if (ko == null || !Japanese) return ko;
            string ja;
            return Ja.TryGetValue(ko, out ja) ? ja : Loc.T(ko);
        }

        /// <summary>True when either table has the string (for the check that nothing is left untranslated).</summary>
        public static bool Has(string ko) => Ja.ContainsKey(ko) || Loc.Has(ko);

        public static IEnumerable<string> Keys => Ja.Keys;
    }
}
