using System;
using System.IO;
using Haetae;

namespace HaetaePm.App
{
    /// <summary>The language the user picked, kept in the app's own folder. It sets Haetae's language, so the check results follow.</summary>
    static class Language
    {
        public static void Load(AppPaths paths)
        {
            try
            {
                var f = paths.LanguageFile;
                if (!File.Exists(f) || new FileInfo(f).Length > 16) return;
                var s = File.ReadAllText(f).Trim();
                if (s == "ja") Loc.Current = Lang.Japanese;
                else if (s == "ko") Loc.Current = Lang.Korean;
            }
            catch (Exception) { }   // unreadable: keep Haetae's own choice
        }

        public static void Save(AppPaths paths, Lang lang)
        {
            Loc.Current = lang;
            try
            {
                Directory.CreateDirectory(paths.DataFolder);
                File.WriteAllText(paths.LanguageFile, lang == Lang.Japanese ? "ja" : "ko");
            }
            catch (Exception) { }   // the choice still holds for this run
        }
    }
}