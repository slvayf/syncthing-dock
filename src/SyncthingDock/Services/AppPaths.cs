using System;
using System.IO;
using System.Reflection;

namespace SyncthingDock.Services
{
    public static class AppPaths
    {
        public static string DataDir { get; private set; }
        public static bool StartMinimized { get; private set; }
        /// <summary>True when a --data-dir override was supplied (dev/test instance); never touch HKCU Run in that mode.</summary>
        public static bool IsTestMode { get; private set; }
        public static string SettingsPath { get { return Path.Combine(DataDir, "settings.json"); } }
        public static string ExecutablePath { get { return Assembly.GetExecutingAssembly().Location; } }

        /// <summary>True only when --data-dir is present with a non-empty value.</summary>
        public static bool HasDataDirArg(string[] args)
        {
            if (args == null) return false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i] ?? "";
                if (a == "--data-dir" && i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1])) return true;
                if (a.StartsWith("--data-dir=", StringComparison.OrdinalIgnoreCase) &&
                    a.Length > "--data-dir=".Length && !string.IsNullOrWhiteSpace(a.Substring("--data-dir=".Length))) return true;
            }
            return false;
        }

        public static void Initialize(string[] args)
        {
            string dir = null;
            bool minimized = false;
            bool testMode = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i] ?? "";
                    if (a == "--minimized" || a == "/minimized")
                    {
                        minimized = true;
                    }
                    else if (a == "--data-dir" && i + 1 < args.Length)
                    {
                        dir = args[i + 1];
                        testMode = !string.IsNullOrWhiteSpace(dir);
                        i++;
                    }
                    else if (a.StartsWith("--data-dir=", StringComparison.OrdinalIgnoreCase))
                    {
                        dir = a.Substring("--data-dir=".Length);
                        testMode = !string.IsNullOrWhiteSpace(dir);
                    }
                }
            }
            if (string.IsNullOrEmpty(dir))
            {
                // Config is machine-specific (local paths / localhost URL), so it belongs in
                // LocalAppData, not the roaming AppData folder.
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(appData)) appData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
                if (string.IsNullOrEmpty(appData))
                {
                    string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    if (!string.IsNullOrEmpty(profile)) appData = Path.Combine(profile, "AppData", "Local");
                }
                if (string.IsNullOrEmpty(appData)) appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (string.IsNullOrEmpty(appData)) appData = Path.GetTempPath();
                dir = Path.Combine(appData, "SyncthingDock");
            }
            DataDir = Path.GetFullPath(dir);
            StartMinimized = minimized;
            IsTestMode = testMode;
            try { Directory.CreateDirectory(DataDir); }
            catch
            {
                try
                {
                    DataDir = Path.Combine(Path.GetTempPath(), "SyncthingDock");
                    Directory.CreateDirectory(DataDir);
                }
                catch { }
            }
        }
    }
}
