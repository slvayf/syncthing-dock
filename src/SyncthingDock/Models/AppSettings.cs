using System;
using System.IO;
using SyncthingDock.Services;

namespace SyncthingDock.Models
{
    public class AppSettings
    {
        public const int DefaultWindowWidth = 500;
        public const int DefaultWindowHeight = 820;
        // Interactive edge/corner drag lower bound; config values below this are honored.
        public const int MinWindowWidth = 500;
        public const int MinWindowHeight = 820;

        public bool LaunchAtLogin { get; set; }
        public bool StartSyncthingOnLaunch { get; set; }
        public bool StopSyncthingOnExit { get; set; }
        public bool NotifyOnError { get; set; }
        public bool NotifyOnSyncComplete { get; set; }
        public string SyncthingExePath { get; set; }
        public string SyncthingConfigPath { get; set; }
        public string WebUiUrl { get; set; }
        public string Theme { get; set; }
        public int WindowWidth { get; set; }
        public int WindowHeight { get; set; }

        public AppSettings()
        {
            LaunchAtLogin = false;
            StartSyncthingOnLaunch = true;
            StopSyncthingOnExit = true;
            NotifyOnError = true;
            NotifyOnSyncComplete = false;
            SyncthingExePath = SyncthingLocator.DefaultExePath;
            SyncthingConfigPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Syncthing\config.xml");
            WebUiUrl = "http://127.0.0.1:8384";
            Theme = "auto";
            WindowWidth = DefaultWindowWidth;
            WindowHeight = DefaultWindowHeight;
        }
    }
}
