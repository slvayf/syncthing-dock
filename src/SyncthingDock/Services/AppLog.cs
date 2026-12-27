using System;

namespace SyncthingDock.Services
{
    public static class AppLog
    {
        public static void Info(string message) { Write("INF", message); }
        public static void Warn(string message) { Write("WRN", message); }
        public static void Error(string message) { Write("ERR", message); }
        public static void Error(string message, Exception ex) { Write("ERR", message + (ex == null ? "" : " :: " + ex)); }

        private static void Write(string level, string message)
        {
            try
            {
                // Debug output only. Syncthing Dock deliberately writes no log file.
                System.Diagnostics.Debug.WriteLine("[SyncthingDock] " + level + " " + (message ?? ""));
            }
            catch { }
        }
    }
}
