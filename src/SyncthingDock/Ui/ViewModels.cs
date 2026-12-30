using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using SyncthingDock.Models;
using SyncthingDock.Services;

namespace SyncthingDock.Ui
{
    public abstract class VmBase : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected void Set<T>(ref T field, T value, string propertyName)
        {
            if (object.Equals(field, value)) return;
            field = value;
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public class FolderVm : VmBase
    {
        public string Id { get; set; }

        public FolderVm()
        {
            Id = "";
            Path = "";
        }

        private bool _paused;
        public bool Paused { get { return _paused; } set { Set(ref _paused, value, "Paused"); } }

        private string _path = "";
        public string Path { get { return _path; } set { Set(ref _path, value, "Path"); } }

        private string _label = "";
        public string Label { get { return _label; } set { Set(ref _label, value, "Label"); } }

        private string _detail = "";
        public string Detail { get { return _detail; } set { Set(ref _detail, value, "Detail"); } }

        private string _stateLabel = "";
        public string StateLabel { get { return _stateLabel; } set { Set(ref _stateLabel, value, "StateLabel"); } }

        private Brush _stateBrush;
        public Brush StateBrush { get { return _stateBrush; } set { Set(ref _stateBrush, value, "StateBrush"); } }

        private Brush _stateSoftBrush;
        public Brush StateSoftBrush { get { return _stateSoftBrush; } set { Set(ref _stateSoftBrush, value, "StateSoftBrush"); } }

        private string _toggleTooltip = "暂停此文件夹";
        public string ToggleTooltip { get { return _toggleTooltip; } set { Set(ref _toggleTooltip, value, "ToggleTooltip"); } }

        private Visibility _folderActionsVisibility = Visibility.Visible;
        public Visibility FolderActionsVisibility { get { return _folderActionsVisibility; } set { Set(ref _folderActionsVisibility, value, "FolderActionsVisibility"); } }

        private Visibility _folderOpenVisibility = Visibility.Visible;
        public Visibility FolderOpenVisibility { get { return _folderOpenVisibility; } set { Set(ref _folderOpenVisibility, value, "FolderOpenVisibility"); } }

        public void Update(DockFolder f, bool actionsEnabled)
        {
            Id = f.Id;
            Path = f.Path ?? "";
            Label = string.IsNullOrEmpty(f.Label) ? f.Id : f.Label;
            FolderOpenVisibility = string.IsNullOrEmpty(Path) ? Visibility.Collapsed : Visibility.Visible;

            string st = (f.State ?? "").ToLowerInvariant();
            // The effective state can be "paused" from /rest/db/status even when the cached
            // folder config says unpaused (for example after an external pause while the
            // config fetch failed). Keep the toggle direction aligned with what the user sees.
            bool pausedUi = f.Paused || st == "paused";
            Paused = pausedUi;
            string stateLabel;
            string colorKey;
            string softKey;
            switch (st)
            {
                case "syncing":
                    colorKey = "Brush.Syncing"; softKey = "Brush.SyncingSoft";
                    stateLabel = "同步中 " + Math.Round(f.Progress).ToString("0") + "%";
                    break;
                case "sync-preparing":
                    colorKey = "Brush.Syncing"; softKey = "Brush.SyncingSoft";
                    stateLabel = "准备同步";
                    break;
                case "sync-waiting":
                    colorKey = "Brush.Syncing"; softKey = "Brush.SyncingSoft";
                    stateLabel = "等待同步";
                    break;
                case "scanning":
                    colorKey = "Brush.Syncing"; softKey = "Brush.SyncingSoft";
                    stateLabel = "扫描中";
                    break;
                case "scan-waiting":
                    colorKey = "Brush.Syncing"; softKey = "Brush.SyncingSoft";
                    stateLabel = "等待扫描";
                    break;
                case "cleaning":
                    colorKey = "Brush.Syncing"; softKey = "Brush.SyncingSoft";
                    stateLabel = "清理旧版本";
                    break;
                case "clean-waiting":
                    colorKey = "Brush.Syncing"; softKey = "Brush.SyncingSoft";
                    stateLabel = "等待清理";
                    break;
                case "out-of-sync":
                    colorKey = "Brush.Warning"; softKey = "Brush.WarningSoft";
                    stateLabel = "未同步";
                    break;
                case "local-additions":
                    colorKey = "Brush.Warning"; softKey = "Brush.WarningSoft";
                    stateLabel = "本地添加";
                    break;
                case "unshared":
                    colorKey = "Brush.Neutral"; softKey = "Brush.NeutralSoft";
                    stateLabel = "未共享";
                    break;
                case "paused":
                    colorKey = "Brush.Warning"; softKey = "Brush.WarningSoft";
                    stateLabel = "已暂停";
                    break;
                case "error":
                    colorKey = "Brush.Danger"; softKey = "Brush.DangerSoft";
                    stateLabel = "已停止";
                    break;
                case "offline":
                    colorKey = "Brush.Neutral"; softKey = "Brush.NeutralSoft";
                    stateLabel = "未连接";
                    break;
                case "unknown":
                    colorKey = "Brush.Neutral"; softKey = "Brush.NeutralSoft";
                    stateLabel = "未知";
                    break;
                case "idle":
                    colorKey = "Brush.Success"; softKey = "Brush.SuccessSoft";
                    stateLabel = "已同步";
                    break;
                default:
                    colorKey = "Brush.Neutral"; softKey = "Brush.NeutralSoft";
                    stateLabel = "未知";
                    break;
            }
            StateLabel = stateLabel;
            StateBrush = ThemeManager.GetBrush(colorKey);
            StateSoftBrush = ThemeManager.GetBrush(softKey);

            long files = f.GlobalFiles > 0 ? f.GlobalFiles : f.LocalFiles;
            long dirs = f.GlobalDirectories > 0 ? f.GlobalDirectories : f.LocalDirectories;
            long bytes = f.GlobalBytes > 0 ? f.GlobalBytes : f.LocalBytes;
            Detail = files.ToString("N0") + " 个文件，" + dirs.ToString("N0") + " 个目录，" + DisplayFormat.Bytes(bytes);

            FolderActionsVisibility = actionsEnabled ? Visibility.Visible : Visibility.Collapsed;
            if (pausedUi)
            {
                ToggleTooltip = "继续此文件夹";
            }
            else
            {
                ToggleTooltip = "暂停此文件夹";
            }
        }
    }

    public class ActivityVm : VmBase
    {
        public DateTimeOffset At { get; set; }
        public string Title { get; set; }
        public string Subtitle { get; set; }
        public string SourceText { get; set; }
        public string Tooltip { get; set; }
        public string ErrorText { get; set; }
        public string OpenFolderPath { get; set; }
        public string OpenFilePath { get; set; }
        public bool CanOpenFolder { get; set; }
        public Visibility OpenFolderVisibility { get; set; }

        public ActivityVm()
        {
            Title = "";
            Subtitle = "";
            SourceText = "";
            Tooltip = "";
            ErrorText = "";
            OpenFolderPath = "";
            OpenFilePath = "";
            CanOpenFolder = false;
            OpenFolderVisibility = Visibility.Collapsed;
            MetaText = "";
        }

        private string _metaText = "";
        public string MetaText { get { return _metaText; } set { Set(ref _metaText, value, "MetaText"); } }
    }

    /// <summary>Card for the 设备 tab (此设备 / 远程设备).</summary>
    public class DeviceVm
    {
        public DeviceVm()
        {
            Id = "";
            ToggleTooltip = "";
            DeviceActionsVisibility = Visibility.Collapsed;
        }

        public string Id { get; set; }
        public bool Paused { get; set; }
        public string Name { get; set; }
        public string Detail { get; set; }
        public Visibility DetailVisibility { get; set; }
        public string IdText { get; set; }
        public string StateText { get; set; }
        public string VersionText { get; set; }
        public Brush StateBrush { get; set; }
        public Brush StateSoftBrush { get; set; }
        public Visibility DeviceActionsVisibility { get; set; }
        public string ToggleTooltip { get; set; }
    }
}
