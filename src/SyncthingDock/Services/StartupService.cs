using Microsoft.Win32;

namespace SyncthingDock.Services
{
    public class StartupService
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppRunName = "SyncthingDock";

        public bool IsRegistered()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
            {
                if (k == null) return false;
                object value = k.GetValue(AppRunName);
                return value is string && !string.IsNullOrWhiteSpace((string)value);
            }
        }

        public void RegisterApp(string exePath)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKeyPath))
            {
                string value = "\"" + exePath + "\" --minimized";
                k.SetValue(AppRunName, value, RegistryValueKind.String);
            }
        }

        public void UnregisterApp()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
            {
                if (k != null) k.DeleteValue(AppRunName, false);
            }
        }
    }
}
