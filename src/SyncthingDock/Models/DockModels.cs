using System.Collections.Generic;

namespace SyncthingDock.Models
{
    public class SyncthingVersionInfo
    {
        public string Version = "";
    }

    public class SyncthingStatusInfo
    {
        public string MyId = "";
        public string StartTime = "";
    }

    public class ConnectionInfo
    {
        public string DeviceId = "";
        public bool Connected;
        public string Address = "";
        public string ClientVersion = "";
    }

    public class ConnectionsInfo
    {
        public List<ConnectionInfo> Devices = new List<ConnectionInfo>();
        public long InBytesTotal;
        public long OutBytesTotal;
    }

    public class FolderConfigInfo
    {
        public string Id = "";
        public string Label = "";
        public string Path = "";
        public bool Paused;
        /// <summary>True when /rest/config/folders supplied the folder's device list.</summary>
        public bool DevicesKnown;
        public List<string> DeviceIds = new List<string>();
    }

    public class DeviceConfigInfo
    {
        public string Id = "";
        public string Name = "";
        public bool Paused;
    }

    public class FolderStatusInfo
    {
        public string State = "";
        public long GlobalFiles;
        public long GlobalDirectories;
        public long GlobalBytes;
        public long LocalFiles;
        public long LocalDirectories;
        public long LocalBytes;
        public long NeedFiles;
        public long NeedTotalItems;
        public long NeedBytes;
        public long ReceiveOnlyTotalItems;
        public long Errors;
        public long PullErrors;
        public string Error = "";
    }

    public class DockFolder
    {
        public string Id = "";
        public string Label = "";
        public string Path = "";
        public bool Paused;
        public string State = "";
        public long GlobalFiles;
        public long GlobalDirectories;
        public long LocalFiles;
        public long LocalDirectories;
        public long NeedFiles;
        public long NeedTotalItems;
        public long GlobalBytes;
        public long LocalBytes;
        public long NeedBytes;
        public long ReceiveOnlyTotalItems;
        public long Errors;
        public long PullErrors;
        public string Error = "";
        public double Progress;
    }

    public class DockDevice
    {
        public string Id = "";
        public string Name = "";
        public bool Connected;
        public string Address = "";
        public string ClientVersion = "";
        public bool Paused;
        /// <summary>False when the connection list could not be read; Connected is then unknown.</summary>
        public bool ConnectionKnown = true;
    }

    public class DockSnapshot
    {
        public bool ApiAvailable;
        public bool ProcessRunning;
        public string SyncthingVersion = "";
        /// <summary>True only when the API is reachable and its version passed the support check.</summary>
        public bool SyncthingVersionSupported;
        public string MyDeviceId = "";
        public string MyDeviceName = "";
        public List<DockFolder> Folders = new List<DockFolder>();
        public List<DockDevice> Devices = new List<DockDevice>();
        /// <summary>True when the remote device list could not be read from the API.</summary>
        public bool DevicesLoadFailed;
        public string DevicesLoadError = "";
        /// <summary>Reason the folder configuration could not be read (empty when it was loaded).</summary>
        public string FoldersLoadError = "";
        public bool AllPaused;
        public bool SomePaused;
        public int PausedCount;
        public long TotalBytes;
        public long TotalNeedItems;
        public long TotalNeedBytes;
        public double OverallProgress;
        public double InBytesPerSecond;
        public double OutBytesPerSecond;
        public string LastError = "";
        public string StatusKey = "stopped";
        public string StatusTitle = "";
        public string StatusSubtitle = "";
        public string StatusTooltip = "";
        public string TrayTooltip = "Syncthing Dock";
    }

    public class ActivityRecord
    {
        public string Key = "";
        public string At = "";
        public string Kind = "";
        public string Action = "";
        public string FolderId = "";
        public string FolderLabel = "";
        public string Path = "";
        public string DeviceName = "";
        public string Error = "";
    }
}
