using System;
using System.Diagnostics;
using System.IO;

namespace SyncthingDock.Services
{
    public sealed class SyncthingPathResolution
    {
        public SyncthingPathResolution(string path, string source)
        {
            Path = path ?? "";
            Source = source ?? "";
        }

        public string Path { get; private set; }
        public string Source { get; private set; }
        public bool Found { get { return !string.IsNullOrEmpty(Path); } }
    }

    /// <summary>
    /// Resolves the configured or detected Syncthing executable. The default path and the
    /// lookup order live here so the settings defaults and runtime discovery stay aligned.
    /// Lookup order: saved path, running syncthing process, default per-user location, PATH.
    /// Nothing is searched across the whole disk.
    /// </summary>
    public static class SyncthingLocator
    {
        public static string DefaultExePath
        {
            get
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(local)) local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
                if (string.IsNullOrEmpty(local)) return "";
                return System.IO.Path.Combine(System.IO.Path.Combine(System.IO.Path.Combine(local, "Programs"), "Syncthing"), "syncthing.exe");
            }
        }

        public static SyncthingPathResolution Resolve(string savedPath)
        {
            // Avoid enumerating processes/PATH when the saved path is already usable.
            string path = ExistingFile(savedPath);
            if (path != null) return new SyncthingPathResolution(path, "saved");
            return ResolveCore("", DefaultExePath, GetRunningExecutablePath(), GetPathDirectories());
        }

        private static SyncthingPathResolution ResolveCore(string savedPath, string defaultExePath, string runningExePath, string[] pathDirectories)
        {
            string path = ExistingFile(savedPath);
            if (path != null) return new SyncthingPathResolution(path, "saved");

            path = ExistingFile(runningExePath);
            if (path != null) return new SyncthingPathResolution(path, "running");

            path = ExistingFile(defaultExePath);
            if (path != null) return new SyncthingPathResolution(path, "default");

            if (pathDirectories != null)
            {
                foreach (string dir in pathDirectories)
                {
                    try
                    {
                        if (string.IsNullOrWhiteSpace(dir)) continue;
                        string clean = dir.Trim().Trim('"');
                        if (clean.Length == 0) continue;
                        // Only absolute PATH entries; never resolve a relative entry against
                        // the current working directory.
                        if (!System.IO.Path.IsPathRooted(clean)) continue;
                        path = ExistingFile(System.IO.Path.Combine(clean, "syncthing.exe"));
                        if (path != null) return new SyncthingPathResolution(path, "PATH");
                    }
                    catch { }
                }
            }
            return new SyncthingPathResolution("", "");
        }

        private static string GetRunningExecutablePath()
        {
            Process[] processes = null;
            try
            {
                processes = Process.GetProcessesByName("syncthing");
                foreach (Process p in processes)
                {
                    try
                    {
                        if (p.MainModule == null) continue;
                        string path = ExistingFile(p.MainModule.FileName);
                        if (path != null) return path;
                    }
                    catch { }
                }
            }
            catch { }
            finally
            {
                if (processes != null)
                {
                    foreach (Process p in processes) { try { p.Dispose(); } catch { } }
                }
            }
            return "";
        }

        private static string[] GetPathDirectories()
        {
            string raw = Environment.GetEnvironmentVariable("PATH") ?? "";
            return raw.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static string ExistingFile(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path)) return null;
                string full = System.IO.Path.GetFullPath(path.Trim().Trim('"'));
                return File.Exists(full) ? full : null;
            }
            catch { return null; }
        }
    }
}
