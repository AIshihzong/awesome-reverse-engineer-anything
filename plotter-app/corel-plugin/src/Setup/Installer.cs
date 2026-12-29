using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;

namespace CutterPlugin.Setup
{
    public class CorelInstall
    {
        public string ProgramsDir; public Version Version;
        public string AddonDir { get { return Path.Combine(ProgramsDir, "Addons", "CutterPlugin"); } }
        public bool Installed { get { return File.Exists(Path.Combine(AddonDir, "CutterPlugin.dll")); } }
        public override string ToString()
        {
            return Path.GetFileName(Path.GetDirectoryName(ProgramsDir)) + "  (version " + Version.ToString(2) + ")" + (Installed ? "  - plugin installed" : "");
        }
    }

    public static class Installer
    {
        public const int FirstSupported = 17; // CorelDRAW X7, the first version that loads add-ons this way
        static readonly string[] Files = { "CutterPlugin.dll", "CutterSend.exe", "AppUI.xslt", "UserUI.xslt" };

        /// <summary>Looks for CorelDRW.exe itself, so new versions are found without a list of version numbers.</summary>
        public static List<CorelInstall> Find(IEnumerable<string> roots, Func<string, Version> versionOf)
        {
            var r = new List<CorelInstall>();
            foreach (string root in roots.Where(Directory.Exists).Distinct())
                foreach (string suite in Directory.GetDirectories(root))
                    foreach (string sub in new[] { "Programs64", "Programs" })
                    {
                        string exe = Path.Combine(suite, sub, "CorelDRW.exe");
                        if (!File.Exists(exe)) continue;
                        Version v = versionOf(exe);
                        if (v.Major >= FirstSupported) r.Add(new CorelInstall { ProgramsDir = Path.Combine(suite, sub), Version = v });
                    }
            return r.OrderByDescending(i => i.Version).ToList();
        }

        public static List<CorelInstall> Find()
        {
            var roots = new[] { Environment.GetEnvironmentVariable("ProgramW6432"), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) }
                .Where(p => !string.IsNullOrEmpty(p)).Select(p => Path.Combine(p, "Corel"));
            return Find(roots, FileVersion);
        }

        public static Version FileVersion(string exe)
        {
            var f = FileVersionInfo.GetVersionInfo(exe);
            return new Version(f.FileMajorPart, f.FileMinorPart);
        }

        public static void Install(CorelInstall c)
        {
            Directory.CreateDirectory(c.AddonDir);
            foreach (string f in Files)
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(f))
                using (var o = File.Create(Path.Combine(c.AddonDir, f))) s.CopyTo(o);
            File.WriteAllBytes(Path.Combine(c.AddonDir, "CorelDrw.addon"), new byte[0]); // tells CorelDRAW to load the folder
        }

        public static void Remove(CorelInstall c)
        {
            foreach (string f in Files.Concat(new[] { "CorelDrw.addon" })) File.Delete(Path.Combine(c.AddonDir, f));
            if (!Directory.EnumerateFileSystemEntries(c.AddonDir).Any()) Directory.Delete(c.AddonDir);
        }
    }
}
