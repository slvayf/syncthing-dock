using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using SyncthingDock.Models;

namespace SyncthingDock.Services
{
    public class SettingsService
    {
        private static readonly string[] FieldOrder = new string[]
        {
            "LaunchAtLogin", "StartSyncthingOnLaunch", "StopSyncthingOnExit",
            "NotifyOnError", "NotifyOnSyncComplete",
            "SyncthingExePath", "SyncthingConfigPath", "WebUiUrl", "Theme",
            "WindowWidth", "WindowHeight"
        };

        private readonly string _path;

        public SettingsService(string path)
        {
            _path = path;
        }

        /// <summary>True when the last Load() fell back to defaults after a read/parse failure.</summary>
        public bool LastLoadRecovered { get; private set; }

        /// <summary>Backup path created by the last recovery, or null when no backup could be made.</summary>
        public string LastRecoveryBackupPath { get; private set; }

        /// <summary>True when the last Load() found no settings file and used defaults.</summary>
        public bool LastLoadFileMissing { get; private set; }
        /// <summary>True when WindowWidth was absent or non-positive and should be backfilled on startup.</summary>
        public bool LastLoadWindowWidthNeedsBackfill { get; private set; }
        /// <summary>True when WindowHeight was absent or non-positive and should be backfilled on startup.</summary>
        public bool LastLoadWindowHeightNeedsBackfill { get; private set; }

        public AppSettings Load()
        {
            LastLoadRecovered = false;
            LastRecoveryBackupPath = null;
            LastLoadFileMissing = false;
            LastLoadWindowWidthNeedsBackfill = false;
            LastLoadWindowHeightNeedsBackfill = false;
            AppSettings s = null;
            try
            {
                if (File.Exists(_path))
                {
                    string text = File.ReadAllText(_path, Encoding.UTF8);
                    s = new JavaScriptSerializer().Deserialize<AppSettings>(text);
                    // Empty/whitespace files and JSON "null" deserialize to null without
                    // throwing; treat them as a damaged file so they are backed up and
                    // recovered rather than silently overwritten.
                    if (s == null) throw new InvalidDataException("设置文件内容为空或不是有效的设置对象。");
                    try
                    {
                        Dictionary<string, object> raw = Json.ParseObject(text);
                        bool hasWidth = raw.ContainsKey("WindowWidth");
                        bool hasHeight = raw.ContainsKey("WindowHeight");
                        LastLoadWindowWidthNeedsBackfill = !hasWidth || s == null || s.WindowWidth <= 0;
                        LastLoadWindowHeightNeedsBackfill = !hasHeight || s == null || s.WindowHeight <= 0;
                    }
                    catch { }
                }
                else
                {
                    LastLoadFileMissing = true;
                    LastLoadWindowWidthNeedsBackfill = true;
                    LastLoadWindowHeightNeedsBackfill = true;
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("读取设置失败，将使用默认设置: " + ex.Message);
                LastLoadRecovered = true;
                try
                {
                    if (File.Exists(_path))
                    {
                        string bad = _path + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                        File.Copy(_path, bad, true);
                        LastRecoveryBackupPath = bad;
                    }
                }
                catch (Exception backupEx)
                {
                    AppLog.Warn("备份损坏的设置文件失败: " + backupEx.Message);
                }
                s = null;
            }

            if (s == null) s = new AppSettings();
            Normalize(s);
            return s;
        }

        public static void Normalize(AppSettings s)
        {
            if (string.IsNullOrWhiteSpace(s.Theme) || (s.Theme != "auto" && s.Theme != "light" && s.Theme != "dark")) s.Theme = "auto";
            if (string.IsNullOrWhiteSpace(s.SyncthingExePath)) s.SyncthingExePath = SyncthingLocator.DefaultExePath;
            if (string.IsNullOrWhiteSpace(s.SyncthingConfigPath))
                s.SyncthingConfigPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Syncthing\config.xml");
            if (string.IsNullOrWhiteSpace(s.WebUiUrl)) s.WebUiUrl = "http://127.0.0.1:8384";
            // Window sizes are read as-is from config (even below the interactive 500x820 drag
            // floor); only non-positive values fall back to the defaults.
            if (s.WindowWidth <= 0) s.WindowWidth = AppSettings.DefaultWindowWidth;
            if (s.WindowHeight <= 0) s.WindowHeight = AppSettings.DefaultWindowHeight;
        }

        public void Save(AppSettings s)
        {
            try
            {
                Normalize(s);
                string json = ToPrettyJson(s);
                string tmp = _path + ".tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(_path))
                {
                    try
                    {
                        File.Replace(tmp, _path, null);
                    }
                    catch
                    {
                        File.Copy(tmp, _path, true);
                        // The settings file is already replaced; a leftover temp file must
                        // not turn a successful save into a reported failure.
                        try { File.Delete(tmp); } catch { }
                    }
                }
                else
                {
                    File.Move(tmp, _path);
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("保存设置失败: " + ex.Message);
                throw;
            }
        }

        /// <summary>Human-readable settings JSON: 2-space indent, stable field order, trailing newline.</summary>
        private static string ToPrettyJson(AppSettings s)
        {
            Dictionary<string, object> d = Json.ParseObject(Json.Serialize(s));

            List<string> keys = new List<string>();
            foreach (string k in FieldOrder) if (d.ContainsKey(k)) keys.Add(k);
            foreach (string k in d.Keys) if (!keys.Contains(k)) keys.Add(k);

            StringBuilder sb = new StringBuilder();
            sb.Append("{\n");
            for (int i = 0; i < keys.Count; i++)
            {
                sb.Append("  ").Append(Json.Serialize(keys[i])).Append(": ").Append(Json.Serialize(d[keys[i]]));
                if (i < keys.Count - 1) sb.Append(',');
                sb.Append('\n');
            }
            sb.Append("}\n");
            return sb.ToString();
        }
    }
}
