using System;
using System.IO;

namespace HaetaePm
{
    /// <summary>
    /// Where new projects and project backups go. Each is one line in our folder; when unset, VCC's choice (read
    /// only), else a folder under Documents.
    /// </summary>
    public static class Folders
    {
        static string NewFile(AppPaths p) => Path.Combine(p.DataFolder, "new-project-folder.txt");
        static string BackupFile(AppPaths p) => Path.Combine(p.DataFolder, "backup-folder.txt");

        static string Read(string file)
        {
            try { var t = File.Exists(file) ? File.ReadAllText(file).Trim() : null; return string.IsNullOrEmpty(t) ? null : t; }
            catch (Exception) { return null; }
        }

        static void Write(AppPaths p, string file, string folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) return;
            try { Directory.CreateDirectory(p.DataFolder); File.WriteAllText(file, Path.GetFullPath(folder)); } catch (Exception) { }
        }

        static string Documents(string name) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), name);

        public static string NewProjects(AppPaths p) => Read(NewFile(p)) ?? VccSettings.Read(p).DefaultProjectPath ?? Documents("VRChat Projects");
        public static void SetNewProjects(AppPaths p, string folder) => Write(p, NewFile(p), folder);

        public static string Backups(AppPaths p) => Read(BackupFile(p)) ?? VccSettings.Read(p).ProjectBackupPath ?? Documents("VRChat Project Backups");
        public static void SetBackups(AppPaths p, string folder) => Write(p, BackupFile(p), folder);
    }
}
