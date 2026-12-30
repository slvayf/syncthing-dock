using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SyncthingDock.Models;
using SyncthingDock.Services;
using SyncthingDock.Ui;

namespace SyncthingDock
{
    public partial class MainWindow : Window
    {
        private readonly DockController _controller;
        private readonly ObservableCollection<FolderVm> _folders = new ObservableCollection<FolderVm>();
        private readonly ObservableCollection<ActivityVm> _activities = new ObservableCollection<ActivityVm>();
        private readonly ObservableCollection<DeviceVm> _devices = new ObservableCollection<DeviceVm>();
        private readonly ObservableCollection<DeviceVm> _localDevices = new ObservableCollection<DeviceVm>();
        private readonly List<Button> _filterButtons = new List<Button>();
        private DockSnapshot _lastSnapshot;
        private string _activityFilter = "";
        private string _chipSignature = null;
        private string _deviceSignature = null;
        private bool _activityDirty;
        private DispatcherTimer _activityReloadTimer;
        private DispatcherTimer _timeTimer;
        private DispatcherTimer _logoAnimTimer;
        private string _logoState = "stopped";
        private int _logoFrame;
        private string _activeTab = "recent";
        private bool _pauseBusy;
        private bool _rescanBusy;
        private bool _isPinned;
        private bool _isResizing;

        private const double WindowEdgeGap = 8;
        private const double WindowEdgeInset = 16;

        [Flags]
        private enum ResizeEdges { None = 0, West = 1, East = 2, North = 4, South = 8 }

        public DateTime LastHiddenAt { get; private set; }

        public MainWindow(DockController controller)
        {
            InitializeComponent();
            _controller = controller;
            LastHiddenAt = DateTime.MinValue;
            InitializeWindowSize();
            FoldersList.ItemsSource = _folders;
            ActivityList.ItemsSource = _activities;
            LocalDeviceList.ItemsSource = _localDevices;
            DevicesList.ItemsSource = _devices;
            _controller.SnapshotUpdated += OnSnapshotUpdated;
            _controller.HistoryChanged += OnHistoryChanged;
            Deactivated += OnDeactivated;
            PreviewKeyDown += OnPreviewKeyDown;
            Closing += OnWindowClosing;

            _timeTimer = new DispatcherTimer();
            // Timestamps are absolute (HH:mm:ss), so only a date rollover can change
            // their formatting. No need to touch all rows every few seconds.
            _timeTimer.Interval = TimeSpan.FromSeconds(60);
            _timeTimer.Tick += delegate { UpdateActivityTimes(); };
            _timeTimer.Start();

            _activityReloadTimer = new DispatcherTimer();
            _activityReloadTimer.Interval = TimeSpan.FromMilliseconds(250);
            _activityReloadTimer.Tick += delegate
            {
                _activityReloadTimer.Stop();
                FlushActivityReload();
            };

            _logoAnimTimer = new DispatcherTimer();
            _logoAnimTimer.Interval = TimeSpan.FromMilliseconds(28);
            _logoAnimTimer.Tick += delegate { AdvanceLogoFrame(); };
            LogoImage.Source = StateIconFactory.GetPanelImage(_logoState, 0);

            SetActiveTab("recent");
            ReloadActivities();
            UpdateChipStyles();
        }

        // ---------- show / hide ----------

        public void ShowPanel()
        {
            _controller.PanelVisible = true;
            // Keep the current tab for this app session; a fresh process starts on "recent".
            if (!IsVisible)
            {
                ClampWindowToWorkArea();
                PositionNearTray();
                Show();
            }
            Topmost = true;
            Activate();
            Focus();
            _controller.RequestRefresh();
            FlushActivityReload();
            UpdateActivityTimes();
            if (StateIconFactory.IsAnimated(_logoState) && !_logoAnimTimer.IsEnabled) _logoAnimTimer.Start();
        }

        public void HidePanel()
        {
            _isResizing = false;
            _controller.PanelVisible = false;
            if (IsVisible) Hide();
            if (_logoAnimTimer.IsEnabled) _logoAnimTimer.Stop();
            Topmost = false;
            LastHiddenAt = DateTime.UtcNow;
        }

        private void PositionNearTray()
        {
            try
            {
                Rect wa = SystemParameters.WorkArea;
                Left = Math.Max(wa.Left + 8, wa.Right - Width - 8);
                Top = Math.Max(wa.Top + 8, wa.Bottom - Height - 8);
            }
            catch { }
        }

        // ---------- custom resize (borderless transparent window) ----------

        private static Rect GetWorkAreaSafe()
        {
            try
            {
                Rect wa = SystemParameters.WorkArea;
                if (wa.Width > 0 && wa.Height > 0) return wa;
            }
            catch { }
            return new Rect(0, 0, AppSettings.DefaultWindowWidth + WindowEdgeInset,
                AppSettings.DefaultWindowHeight + WindowEdgeInset);
        }

        private static void GetWorkAreaMaxSize(out double maxWidth, out double maxHeight)
        {
            Rect wa = GetWorkAreaSafe();
            maxWidth = Math.Max(100, wa.Width - WindowEdgeInset);
            maxHeight = Math.Max(100, wa.Height - WindowEdgeInset);
        }

        private static void GetWindowSizeLimits(out double minWidth, out double minHeight,
            out double maxWidth, out double maxHeight)
        {
            GetWorkAreaMaxSize(out maxWidth, out maxHeight);
            minWidth = Math.Min(AppSettings.MinWindowWidth, maxWidth);
            minHeight = Math.Min(AppSettings.MinWindowHeight, maxHeight);
        }

        private void InitializeWindowSize()
        {
            double maxW, maxH;
            GetWorkAreaMaxSize(out maxW, out maxH);
            double w = AppSettings.DefaultWindowWidth;
            double h = AppSettings.DefaultWindowHeight;
            if (_controller != null && _controller.Settings != null)
            {
                w = _controller.Settings.WindowWidth;
                h = _controller.Settings.WindowHeight;
            }
            if (w <= 0) w = AppSettings.DefaultWindowWidth;
            if (h <= 0) h = AppSettings.DefaultWindowHeight;
            // Honor configured sizes even below the interactive 500x820 drag floor.
            Width = Math.Round(Math.Min(maxW, w));
            Height = Math.Round(Math.Min(maxH, h));
            SyncWindowSizeToSettings();
        }

        private void ClampWindowToWorkArea()
        {
            double maxW, maxH;
            GetWorkAreaMaxSize(out maxW, out maxH);
            double w = Width > 0 ? Width : AppSettings.DefaultWindowWidth;
            double h = Height > 0 ? Height : AppSettings.DefaultWindowHeight;
            Width = Math.Round(Math.Min(maxW, w));
            Height = Math.Round(Math.Min(maxH, h));
            SyncWindowSizeToSettings();
        }

        private void SyncWindowSizeToSettings()
        {
            if (_controller == null || _controller.Settings == null) return;
            _controller.Settings.WindowWidth = (int)Math.Round(Width);
            _controller.Settings.WindowHeight = (int)Math.Round(Height);
        }

        private void PersistWindowSize()
        {
            if (_controller == null || _controller.Settings == null) return;
            _controller.SaveWindowSize((int)Math.Round(Width), (int)Math.Round(Height));
        }

        private static ResizeEdges ParseResizeEdges(string tag)
        {
            switch (tag)
            {
                case "W": return ResizeEdges.West;
                case "E": return ResizeEdges.East;
                case "N": return ResizeEdges.North;
                case "S": return ResizeEdges.South;
                case "NW": return ResizeEdges.West | ResizeEdges.North;
                case "NE": return ResizeEdges.East | ResizeEdges.North;
                case "SW": return ResizeEdges.West | ResizeEdges.South;
                case "SE": return ResizeEdges.East | ResizeEdges.South;
                default: return ResizeEdges.None;
            }
        }

        private void ResizeThumb_DragStarted(object sender, DragStartedEventArgs e)
        {
            _isResizing = true;
        }

        private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            Thumb thumb = sender as Thumb;
            if (thumb == null) return;
            ResizeEdges dir = ParseResizeEdges(thumb.Tag as string);
            if (dir == ResizeEdges.None) return;
            ResizeWindowBy(dir, e.HorizontalChange, e.VerticalChange);
        }

        private void ResizeThumb_DragCompleted(object sender, DragCompletedEventArgs e)
        {
            _isResizing = false;
            PersistWindowSize();
        }

        private void ResizeWindowBy(ResizeEdges dir, double dx, double dy)
        {
            double minW, minH, maxW, maxH;
            GetWindowSizeLimits(out minW, out minH, out maxW, out maxH);
            Rect wa = GetWorkAreaSafe();
            double minLeft = wa.Left + WindowEdgeGap;
            double minTop = wa.Top + WindowEdgeGap;
            double maxRight = wa.Right - WindowEdgeGap;
            double maxBottom = wa.Bottom - WindowEdgeGap;

            double oldLeft = Left, oldTop = Top, oldWidth = Width, oldHeight = Height;
            double oldRight = oldLeft + oldWidth, oldBottom = oldTop + oldHeight;
            double newLeft = oldLeft, newTop = oldTop, newWidth = oldWidth, newHeight = oldHeight;

            bool horizontal = (dir & (ResizeEdges.West | ResizeEdges.East)) != 0;
            bool vertical = (dir & (ResizeEdges.North | ResizeEdges.South)) != 0;
            if ((dir & ResizeEdges.West) != 0) newWidth = oldWidth - dx;
            else if ((dir & ResizeEdges.East) != 0) newWidth = oldWidth + dx;
            if ((dir & ResizeEdges.North) != 0) newHeight = oldHeight - dy;
            else if ((dir & ResizeEdges.South) != 0) newHeight = oldHeight + dy;
            // Only the dragged axis is raised to the 500x820 drag floor; the other axis
            // keeps a below-minimum value loaded from config until that axis is dragged.
            if (horizontal) newWidth = Math.Max(minW, Math.Min(maxW, newWidth));
            else newWidth = Math.Min(maxW, oldWidth);
            if (vertical) newHeight = Math.Max(minH, Math.Min(maxH, newHeight));
            else newHeight = Math.Min(maxH, oldHeight);

            if ((dir & ResizeEdges.West) != 0)
            {
                // Right edge stays fixed; do not grow past the left work-area bound.
                newWidth = Math.Min(newWidth, Math.Max(minW, oldRight - minLeft));
                newLeft = oldRight - newWidth;
            }
            else if ((dir & ResizeEdges.East) != 0)
            {
                // Left edge stays fixed unless the window must shift left to stay on-screen.
                newLeft = oldLeft;
            }
            if ((dir & ResizeEdges.North) != 0)
            {
                newHeight = Math.Min(newHeight, Math.Max(minH, oldBottom - minTop));
                newTop = oldBottom - newHeight;
            }
            else if ((dir & ResizeEdges.South) != 0)
            {
                newTop = oldTop;
            }

            double maxLeft = Math.Max(minLeft, maxRight - newWidth);
            double maxTop = Math.Max(minTop, maxBottom - newHeight);
            newLeft = Math.Max(minLeft, Math.Min(maxLeft, newLeft));
            newTop = Math.Max(minTop, Math.Min(maxTop, newTop));

            Left = Math.Round(newLeft);
            Top = Math.Round(newTop);
            Width = Math.Round(newWidth);
            Height = Math.Round(newHeight);
        }

        private void OnDeactivated(object sender, EventArgs e)
        {
            if (IsVisible && !_isPinned && !_isResizing) HidePanel();
        }

        private void OnWindowClosing(object sender, CancelEventArgs e)
        {
            App app = Application.Current as App;
            if (app != null && !app.IsExiting)
            {
                e.Cancel = true;
                HidePanel();
            }
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                HidePanel();
            }
        }

        private void HeroCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        }

        // ---------- tabs ----------

        private void Tab_Click(object sender, RoutedEventArgs e)
        {
            Button b = sender as Button;
            if (b != null) SetActiveTab((b.Tag as string) ?? "recent");
        }

        private void SetActiveTab(string tab)
        {
            if (tab != "folders" && tab != "devices") tab = "recent";
            FrameworkElement target = tab == "folders" ? (FrameworkElement)FoldersPanel
                : tab == "devices" ? (FrameworkElement)DevicesPanel
                : (FrameworkElement)RecentPanel;
            bool already = _activeTab == tab && target.Visibility == Visibility.Visible;
            _activeTab = tab;
            RecentPanel.Visibility = tab == "recent" ? Visibility.Visible : Visibility.Collapsed;
            FoldersPanel.Visibility = tab == "folders" ? Visibility.Visible : Visibility.Collapsed;
            DevicesPanel.Visibility = tab == "devices" ? Visibility.Visible : Visibility.Collapsed;
            UpdateTabStyles();
            if (!already) AnimateContentIn(target);
            if (tab == "recent") FlushActivityReload();
        }

        private void AnimateContentIn(FrameworkElement target)
        {
            TranslateTransform tt = target.RenderTransform as TranslateTransform;
            if (tt == null)
            {
                tt = new TranslateTransform();
                target.RenderTransform = tt;
            }
            target.BeginAnimation(UIElement.OpacityProperty, null);
            tt.BeginAnimation(TranslateTransform.XProperty, null);
            if (!IsVisible)
            {
                target.Opacity = 1;
                tt.X = 0;
                return;
            }
            target.Opacity = 0;
            tt.X = 16;
            CubicEase ease = new CubicEase();
            ease.EasingMode = EasingMode.EaseOut;
            DoubleAnimation fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300));
            fade.EasingFunction = ease;
            DoubleAnimation slide = new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(300));
            slide.EasingFunction = ease;
            target.BeginAnimation(UIElement.OpacityProperty, fade);
            tt.BeginAnimation(TranslateTransform.XProperty, slide);
        }

        private void UpdateTabStyles()
        {
            Brush activeFg = ThemeManager.GetBrush("Brush.Accent");
            Brush normalFg = ThemeManager.GetBrush("Brush.TextSecondary");
            Brush activeBorder = ThemeManager.GetBrush("Brush.Accent");
            ApplyTabStyle(TabRecentBtn, _activeTab == "recent", activeFg, normalFg, activeBorder);
            ApplyTabStyle(TabFoldersBtn, _activeTab == "folders", activeFg, normalFg, activeBorder);
            ApplyTabStyle(TabDevicesBtn, _activeTab == "devices", activeFg, normalFg, activeBorder);
        }

        private static void ApplyTabStyle(Button b, bool active, Brush activeFg, Brush normalFg, Brush activeBorder)
        {
            if (b == null) return;
            b.Foreground = active ? activeFg : normalFg;
            b.BorderBrush = active ? activeBorder : Brushes.Transparent;
        }

        // ---------- snapshot -> UI ----------

        private void OnSnapshotUpdated(DockSnapshot s)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action<DockSnapshot>(OnSnapshotUpdated), s);
                return;
            }
            ApplySnapshot(s);
        }

        private void ApplySnapshot(DockSnapshot s)
        {
            if (s == null) return;
            _lastSnapshot = s;

            Brush stateBrush;
            Brush stateSoft;
            switch (s.StatusKey)
            {
                case "synced":
                    stateBrush = ThemeManager.GetBrush("Brush.Success"); stateSoft = ThemeManager.GetBrush("Brush.SuccessSoft"); break;
                case "syncing":
                    stateBrush = ThemeManager.GetBrush("Brush.Syncing"); stateSoft = ThemeManager.GetBrush("Brush.SyncingSoft"); break;
                case "scanning":
                    stateBrush = ThemeManager.GetBrush("Brush.Syncing"); stateSoft = ThemeManager.GetBrush("Brush.SyncingSoft"); break;
                case "preparing":
                case "waiting":
                case "cleaning":
                    stateBrush = ThemeManager.GetBrush("Brush.Syncing"); stateSoft = ThemeManager.GetBrush("Brush.SyncingSoft"); break;
                case "warning":
                    stateBrush = ThemeManager.GetBrush("Brush.Warning"); stateSoft = ThemeManager.GetBrush("Brush.WarningSoft"); break;
                case "paused":
                    stateBrush = ThemeManager.GetBrush("Brush.Warning"); stateSoft = ThemeManager.GetBrush("Brush.WarningSoft"); break;
                case "error":
                    stateBrush = ThemeManager.GetBrush("Brush.Danger"); stateSoft = ThemeManager.GetBrush("Brush.DangerSoft"); break;
                case "starting":
                    stateBrush = ThemeManager.GetBrush("Brush.Syncing"); stateSoft = ThemeManager.GetBrush("Brush.SyncingSoft"); break;
                default:
                    stateBrush = ThemeManager.GetBrush("Brush.Neutral"); stateSoft = ThemeManager.GetBrush("Brush.NeutralSoft"); break;
            }
            HeroCard.Background = stateSoft;
            StatusTitle.Text = s.StatusTitle;
            StatusSub.Text = s.StatusSubtitle;
            StatusSub.Visibility = string.IsNullOrEmpty(s.StatusSubtitle) ? Visibility.Collapsed : Visibility.Visible;
            string statusTip = string.IsNullOrEmpty(s.StatusTooltip) ? null : s.StatusTooltip;
            StatusTitle.ToolTip = statusTip;
            StatusSub.ToolTip = statusTip;

            bool syncing = s.StatusKey == "syncing";
            HeroProgress.Visibility = syncing ? Visibility.Visible : Visibility.Collapsed;
            if (syncing)
            {
                HeroProgress.Foreground = stateBrush;
                HeroProgress.Value = s.OverallProgress;
            }

            UpdateLogoState(s.StatusKey);

            StartButton.Visibility = (!s.ApiAvailable && !s.ProcessRunning) ? Visibility.Visible : Visibility.Collapsed;
            bool canModify = s.ApiAvailable && s.SyncthingVersionSupported;

            double inRate = s.InBytesPerSecond;
            double outRate = s.OutBytesPerSecond;
            UploadSpeedText.Text = DisplayFormat.Speed(outRate);
            DownloadSpeedText.Text = DisplayFormat.Speed(inRate);

            bool rebuild = _folders.Count != s.Folders.Count;
            if (!rebuild)
            {
                for (int i = 0; i < s.Folders.Count; i++)
                {
                    if (_folders[i].Id != s.Folders[i].Id) { rebuild = true; break; }
                }
            }
            if (rebuild)
            {
                _folders.Clear();
                foreach (DockFolder f in s.Folders) _folders.Add(new FolderVm());
            }
            for (int i = 0; i < s.Folders.Count; i++)
                _folders[i].Update(s.Folders[i], canModify);

            PauseAllBtn.IsEnabled = !_pauseBusy && canModify && s.Folders.Count > 0;
            PauseAllIcon.Icon = (Geometry)FindResource(s.AllPaused ? "Icon.Play" : "Icon.Pause");
            PauseAllBtn.ToolTip = s.AllPaused ? "继续全部" : "暂停全部";
            RescanAllBtn.IsEnabled = !_rescanBusy && canModify;
            UpdateDevices(s.Devices, s.ApiAvailable, canModify, s.DevicesLoadFailed, s.DevicesLoadError);

            EnsureFilterChips(s.Folders);
        }

        public void RefreshForTheme()
        {
            _folders.Clear();
            _deviceSignature = null; // device VMs cache theme-coloured brushes; force rebuild
            if (_lastSnapshot != null) ApplySnapshot(_lastSnapshot);
            UpdateChipStyles();
            UpdateTabStyles();
            ReloadActivities();
        }

        // ---------- status logo animation ----------

        private void UpdateLogoState(string statusKey)
        {
            string key = StateIconFactory.NormalizeState(statusKey);
            bool animated = StateIconFactory.IsAnimated(key);
            if (key == _logoState)
            {
                if (animated && IsVisible && !_logoAnimTimer.IsEnabled) _logoAnimTimer.Start();
                else if ((!animated || !IsVisible) && _logoAnimTimer.IsEnabled) _logoAnimTimer.Stop();
                return;
            }
            _logoState = key;
            _logoFrame = 0;
            LogoImage.Source = StateIconFactory.GetPanelImage(key, 0);
            if (animated && IsVisible) _logoAnimTimer.Start();
            else _logoAnimTimer.Stop();
        }

        private void AdvanceLogoFrame()
        {
            if (!IsVisible) return;
            _logoFrame = (_logoFrame + 1) % StateIconFactory.GetPanelFrameCount(_logoState);
            LogoImage.Source = StateIconFactory.GetPanelImage(_logoState, _logoFrame);
        }

        // ---------- devices tab (此设备 / 远程设备) ----------

        private void UpdateDevices(List<DockDevice> devices, bool apiAvailable, bool actionsEnabled,
            bool devicesLoadFailed, string devicesLoadError)
        {
            DockSnapshot s = _lastSnapshot;
            string localVer = s == null ? "" : (s.SyncthingVersion ?? "");
            string myId = s == null ? "" : (s.MyDeviceId ?? "");
            string myName = s == null ? "" : (s.MyDeviceName ?? "");
            bool processRunning = s != null && s.ProcessRunning;
            // Include local identity/version: the "此设备" card depends on them.
            string sig = (apiAvailable ? "1" : "0") + (actionsEnabled ? "1" : "0") +
                (devicesLoadFailed ? "1" : "0") + "|" + (devicesLoadError ?? "") + "|" +
                localVer + "|" + myId + "|" + myName + "|" + (processRunning ? "1" : "0") + "|";
            if (devices != null)
            {
                foreach (DockDevice d in devices)
                    sig += d.Id + "|" + d.Name + "|" + (d.Connected ? "1" : "0") + "|" + (d.Paused ? "1" : "0") +
                        "|" + (d.ConnectionKnown ? "1" : "0") + "|" + d.Address + "|" + d.ClientVersion + ";";
            }
            if (sig == _deviceSignature) return;
            _deviceSignature = sig;

            _localDevices.Clear();
            _localDevices.Add(CreateLocalDeviceVm(s, apiAvailable));
            _devices.Clear();
            if (devices != null)
                foreach (DockDevice d in devices) _devices.Add(CreateDeviceVm(d, actionsEnabled));

            if (!apiAvailable)
                EmptyDevices.Text = "未连接 Syncthing，无法读取远程设备";
            else if (devicesLoadFailed)
                EmptyDevices.Text = "读取远程设备失败：" + (string.IsNullOrEmpty(devicesLoadError) ? "请检查 Syncthing API 与权限" : devicesLoadError);
            else
                EmptyDevices.Text = "没有已配置的远程设备";
            EmptyDevices.Visibility = _devices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private DeviceVm CreateLocalDeviceVm(DockSnapshot s, bool apiAvailable)
        {
            DeviceVm vm = new DeviceVm();
            string name = s == null ? "" : (s.MyDeviceName ?? "");
            vm.Name = string.IsNullOrEmpty(name) ? "本机" : name;
            bool starting = !apiAvailable && s != null && s.ProcessRunning;
            vm.StateText = apiAvailable ? "运行中" : (starting ? "启动中" : "未运行");
            string stateKey = apiAvailable ? "Brush.Success" : (starting ? "Brush.Syncing" : "Brush.Neutral");
            string stateSoftKey = apiAvailable ? "Brush.SuccessSoft" : (starting ? "Brush.SyncingSoft" : "Brush.NeutralSoft");
            vm.StateBrush = ThemeManager.GetBrush(stateKey);
            vm.StateSoftBrush = ThemeManager.GetBrush(stateSoftKey);

            vm.Detail = "";
            vm.DetailVisibility = Visibility.Collapsed;

            string shortId = DisplayFormat.ShortId(s == null ? "" : (s.MyDeviceId ?? ""));
            string ver = s == null ? "" : (s.SyncthingVersion ?? "");
            string verText = string.IsNullOrEmpty(ver) ? "未知" : ver;
            vm.VersionText = "版本：" + verText;
            vm.IdText = "设备标识：" + (string.IsNullOrEmpty(shortId) ? "—" : shortId);
            return vm;
        }

        private DeviceVm CreateDeviceVm(DockDevice d, bool actionsEnabled)
        {
            DeviceVm vm = new DeviceVm();
            vm.Id = d.Id ?? "";
            vm.Paused = d.Paused;
            vm.Name = string.IsNullOrEmpty(d.Name) ? (string.IsNullOrEmpty(d.Id) ? "远程设备" : d.Id) : d.Name;
            if (d.Paused)
            {
                vm.StateText = "已暂停";
                vm.StateBrush = ThemeManager.GetBrush("Brush.Warning");
                vm.StateSoftBrush = ThemeManager.GetBrush("Brush.WarningSoft");
            }
            else if (!d.ConnectionKnown)
            {
                vm.StateText = "状态未知";
                vm.StateBrush = ThemeManager.GetBrush("Brush.Neutral");
                vm.StateSoftBrush = ThemeManager.GetBrush("Brush.NeutralSoft");
            }
            else
            {
                bool connected = d.Connected;
                vm.StateText = connected ? "已连接" : "未连接";
                vm.StateBrush = ThemeManager.GetBrush(connected ? "Brush.Success" : "Brush.Neutral");
                vm.StateSoftBrush = ThemeManager.GetBrush(connected ? "Brush.SuccessSoft" : "Brush.NeutralSoft");
            }
            vm.DeviceActionsVisibility = actionsEnabled ? Visibility.Visible : Visibility.Collapsed;
            vm.ToggleTooltip = d.Paused ? "继续此设备" : "暂停此设备";

            string address = d.Address ?? "";
            vm.Detail = string.IsNullOrEmpty(address) ? "" : "地址：" + address;
            vm.DetailVisibility = string.IsNullOrEmpty(vm.Detail) ? Visibility.Collapsed : Visibility.Visible;

            string shortId = DisplayFormat.ShortId(d.Id ?? "");
            string remoteVer = d.ClientVersion ?? "";
            string verText = string.IsNullOrEmpty(remoteVer) ? "未知" : remoteVer;
            vm.VersionText = "版本：" + verText;
            vm.IdText = "设备标识：" + (string.IsNullOrEmpty(shortId) ? "—" : shortId);
            return vm;
        }

        // ---------- activity list ----------

        private void OnHistoryChanged()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(OnHistoryChanged));
                return;
            }
            _activityDirty = true;
            // Coalesce bursts of events (bulk sync / startup replay) into one reload.
            if (_activityReloadTimer != null && !_activityReloadTimer.IsEnabled)
                _activityReloadTimer.Start();
        }

        /// <summary>
        /// Lazily rebuild the recent-activity rows after history events: events only mark
        /// the list dirty while hidden or another tab is open; ShowPanel / tab switch
        /// flushes it. While the pointer is over the list, reloads wait for MouseLeave so
        /// hovered rows and the hover-revealed open button stay stable. Theme changes and
        /// folder/filter changes may rebuild directly.
        /// </summary>
        private void FlushActivityReload()
        {
            if (!_activityDirty || !IsVisible || _activeTab != "recent") return;
            if (_activities.Count > 0 && ActivityScroll.IsMouseOver) return;
            ReloadActivities();
        }

        private void ActivityScroll_MouseLeave(object sender, MouseEventArgs e)
        {
            FlushActivityReload();
        }

        private void ReloadActivities()
        {
            if (_controller == null || _controller.Feed == null) return;
            _activityDirty = false;
            List<ActivityRecord> recs = _controller.Feed.GetRecent(150, _activityFilter);
            List<ActivityVm> vms = new List<ActivityVm>();
            foreach (ActivityRecord r in recs) vms.Add(CreateActivityVm(r));
            _activities.Clear();
            foreach (ActivityVm v in vms) _activities.Add(v);
            EmptyActivity.Visibility = _activities.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ActivityScroll.Visibility = _activities.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void UpdateActivityTimes()
        {
            if (!IsVisible) return;
            foreach (ActivityVm a in _activities)
            {
                a.MetaText = BuildActivityMeta(DisplayFormat.ActivityTime(a.At), a.SourceText);
            }
        }

        private static string BuildActivityMeta(string timeText, string sourceText)
        {
            if (string.IsNullOrEmpty(sourceText)) return timeText ?? "";
            return (timeText ?? "") + "（" + sourceText + "）";
        }

        private static string AddLine(string a, string b)
        {
            if (string.IsNullOrEmpty(a)) return b ?? "";
            if (string.IsNullOrEmpty(b)) return a;
            return a + "\n" + b;
        }

        private string BuildDisplayPath(ActivityRecord r)
        {
            string path = (r.Path ?? "").Replace('/', '\\').TrimStart('\\');
            string folder = string.IsNullOrEmpty(r.FolderLabel) ? r.FolderId : r.FolderLabel;
            if (!string.IsNullOrEmpty(folder) && !string.IsNullOrEmpty(path))
                return folder + "\\" + path;
            return string.IsNullOrEmpty(path) ? (folder ?? "") : path;
        }

        /// <summary>
        /// Expands Syncthing's "~" home-directory shorthand (for example "~", "~\Sync" or
        /// "~/Sync") to an absolute path before resolving or opening a folder.
        /// </summary>
        private static string ExpandUserHomePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            if (path != "~" &&
                !path.StartsWith("~\\", StringComparison.Ordinal) &&
                !path.StartsWith("~/", StringComparison.Ordinal))
                return path;

            // Syncthing's Windows ExpandTilde prioritizes HOMEDRIVE + HOMEPATH over
            // USERPROFILE for backwards compatibility; match that order here.
            string home = "";
            string drive = Environment.GetEnvironmentVariable("HOMEDRIVE");
            string homePath = Environment.GetEnvironmentVariable("HOMEPATH");
            if (!string.IsNullOrEmpty(drive) && !string.IsNullOrEmpty(homePath))
                home = drive.TrimEnd('\\') + "\\" + homePath.TrimStart('\\');
            if (string.IsNullOrEmpty(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrEmpty(home)) home = Environment.GetEnvironmentVariable("USERPROFILE");
            if (string.IsNullOrEmpty(home)) return path;
            if (path == "~") return home;
            return Path.Combine(home, path.Substring(2));
        }

        /// <summary>
        /// Resolves an event path against the configured folder root and verifies that it
        /// stays inside that root. Returns the full file path and its parent directory.
        /// </summary>
        private bool TryResolveActivityPath(ActivityRecord r, out string fullPath, out string folderPath)
        {
            fullPath = "";
            folderPath = "";
            try
            {
                if (_lastSnapshot == null || r == null || string.IsNullOrEmpty(r.Path)) return false;
                string root = "";
                foreach (DockFolder f in _lastSnapshot.Folders)
                {
                    if (string.Equals(f.Id, r.FolderId, StringComparison.OrdinalIgnoreCase)) { root = f.Path; break; }
                }
                if (string.IsNullOrEmpty(root)) return false;
                root = ExpandUserHomePath(root);
                string rootPrefix = Path.GetFullPath(root).TrimEnd('\\') + "\\";
                string rel = (r.Path ?? "").Replace('/', '\\');
                // Preserve absolute UNC/rooted paths; trim only the leading separators of
                // Syncthing's relative event paths. A trailing separator marks a directory.
                if (!rel.StartsWith("\\\\", StringComparison.Ordinal)) rel = rel.TrimStart('\\');
                rel = rel.TrimEnd('\\');
                if (string.IsNullOrEmpty(rel)) return false;
                string full = Path.GetFullPath(Path.Combine(rootPrefix, rel));
                if (!full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) return false;
                string dir = Path.GetDirectoryName(full);
                if (string.IsNullOrEmpty(dir)) return false;
                fullPath = full;
                folderPath = dir;
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Warn("解析同步文件路径失败: " + ex.Message);
                return false;
            }
        }

        private static string BuildExplorerSelectArguments(string filePath)
        {
            return "/select,\"" + (filePath ?? "") + "\"";
        }

        /// <summary>
        /// Opens the folder in File Explorer, selecting the target file or directory when it
        /// exists. Runs on a worker thread so unreachable network paths cannot freeze the UI.
        /// Returns null on success or a user-facing error message on failure.
        /// </summary>
        private static string OpenInExplorer(string folderPath, string selectFile)
        {
            if (string.IsNullOrEmpty(folderPath)) return "文件夹路径为空。";
            try
            {
                if (!Directory.Exists(folderPath)) return "找不到文件夹：" + folderPath;
                bool selectable = !string.IsNullOrEmpty(selectFile) &&
                    (File.Exists(selectFile) || Directory.Exists(selectFile));
                if (selectable)
                {
                    using (Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = BuildExplorerSelectArguments(selectFile),
                        UseShellExecute = true
                    })) { }
                }
                else
                {
                    using (Process.Start(new ProcessStartInfo { FileName = folderPath, UseShellExecute = true })) { }
                }
                return null;
            }
            catch (Exception ex)
            {
                AppLog.Warn("打开文件夹失败: " + ex.Message);
                return "无法打开文件资源管理器：" + ex.Message;
            }
        }

        private ActivityVm CreateActivityVm(ActivityRecord r)
        {
            ActivityVm vm = new ActivityVm();
            vm.At = ActivityFeed.ParseTime(r.At);

            string action = r.Action ?? "";
            string folder = r.FolderLabel;
            if (string.IsNullOrEmpty(folder) && !string.IsNullOrEmpty(r.FolderId)) folder = r.FolderId;
            string name = DisplayFormat.FileNameOf(r.Path);
            string displayPath = BuildDisplayPath(r);

            string sourceText;
            switch (r.Kind)
            {
                case "local":
                    sourceText = "本机" + DescribeFileAction(action);
                    break;
                case "remote":
                    string dev = string.IsNullOrEmpty(r.DeviceName) ? "远程设备" : r.DeviceName;
                    sourceText = dev + DescribeFileAction(action);
                    break;
                case "error":
                    sourceText = "同步失败";
                    break;
                default:
                    sourceText = "";
                    break;
            }

            string title = name;
            if (string.IsNullOrEmpty(title))
                title = string.IsNullOrEmpty(r.Path) ? (string.IsNullOrEmpty(folder) ? "文件变更" : folder) : r.Path;

            // Failure records have no file path. Surface the error summary in the row
            // itself; the tooltip still carries the full error text, resolved path and
            // timestamp.
            string subtitle = displayPath;
            if (r.Kind == "error" && !string.IsNullOrEmpty(r.Error))
                subtitle = DisplayFormat.Shorten(r.Error, 160);

            vm.Title = title;
            vm.Subtitle = subtitle;
            vm.SourceText = sourceText;
            vm.ErrorText = r.Error ?? "";
            vm.MetaText = BuildActivityMeta(DisplayFormat.ActivityTime(vm.At), sourceText);

            string full;
            string folderPath;
            bool hasPath = TryResolveActivityPath(r, out full, out folderPath);
            vm.OpenFilePath = hasPath ? full : "";
            vm.OpenFolderPath = hasPath ? folderPath : "";
            vm.CanOpenFolder = hasPath;
            vm.OpenFolderVisibility = hasPath ? Visibility.Visible : Visibility.Collapsed;
            string tip = string.IsNullOrEmpty(full) ? displayPath : full;
            tip = AddLine(tip, r.Error ?? "");
            DateTimeOffset localAt = vm.At == DateTimeOffset.MinValue ? vm.At : vm.At.ToLocalTime();
            tip = AddLine(tip, localAt.ToString("yyyy-MM-dd HH:mm:ss"));
            vm.Tooltip = tip;
            return vm;
        }

        private static string DescribeFileAction(string action)
        {
            switch ((action ?? "").ToLowerInvariant())
            {
                case "deleted": return "删除";
                default: return "修改";
            }
        }

        private void ActivityRow_ToolTipOpening(object sender, ToolTipEventArgs e)
        {
            FrameworkElement row = sender as FrameworkElement;
            ActivityVm vm = row == null ? null : row.DataContext as ActivityVm;
            // Error rows always keep their tooltip, even when the visible summary is
            // not truncated; the full error text would otherwise be unreachable.
            if (vm != null && !string.IsNullOrEmpty(vm.ErrorText)) return;
            TextBlock path = row == null ? null : FindActivityPathText(row);
            if (!IsTextTrimmed(path)) e.Handled = true;
        }

        private static TextBlock FindActivityPathText(DependencyObject root)
        {
            if (root == null) return null;
            FrameworkElement element = root as FrameworkElement;
            if (element != null)
            {
                TextBlock named = element.FindName("ActivityPathText") as TextBlock;
                if (named != null) return named;
                TextBlock self = element as TextBlock;
                if (self != null && string.Equals(self.Name, "ActivityPathText", StringComparison.Ordinal))
                    return self;
            }
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                TextBlock found = FindActivityPathText(VisualTreeHelper.GetChild(root, i));
                if (found != null) return found;
            }
            return null;
        }

        private static bool IsTextTrimmed(TextBlock textBlock)
        {
            if (textBlock == null || string.IsNullOrEmpty(textBlock.Text) || textBlock.ActualWidth <= 0) return false;
            // TextBlock.IsTextTrimmed is not available on .NET Framework 4.8; compare the
            // untrimmed text width with the width the element actually laid out.
            Typeface typeface = new Typeface(textBlock.FontFamily, textBlock.FontStyle, textBlock.FontWeight, textBlock.FontStretch);
            FormattedText formatted = new FormattedText(
                textBlock.Text,
                CultureInfo.CurrentUICulture,
                textBlock.FlowDirection,
                typeface,
                textBlock.FontSize,
                Brushes.Black,
                VisualTreeHelper.GetDpi(textBlock).PixelsPerDip);
            return formatted.WidthIncludingTrailingWhitespace > textBlock.ActualWidth + 0.5;
        }

        // ---------- filter chips ----------

        private void EnsureFilterChips(List<DockFolder> folders)
        {
            string sig = "";
            foreach (DockFolder f in folders) sig += f.Id + "|" + f.Label + "|" + (f.Path ?? "") + ";";
            if (sig == _chipSignature) return;
            _chipSignature = sig;

            if (!string.IsNullOrEmpty(_activityFilter))
            {
                bool found = false;
                foreach (DockFolder f in folders) if (f.Id == _activityFilter) found = true;
                if (!found) _activityFilter = "";
            }

            FilterChips.Children.Clear();
            _filterButtons.Clear();
            AddChip("全部", "");
            foreach (DockFolder f in folders)
                AddChip(string.IsNullOrEmpty(f.Label) ? f.Id : f.Label, f.Id);
            UpdateChipStyles();
            ReloadActivities();
        }

        private void AddChip(string text, string id)
        {
            Button b = new Button();
            b.Content = text;
            b.Tag = id;
            b.Style = (Style)FindResource("ChipButton");
            b.Margin = new Thickness(0, 0, 8, 0);
            b.Click += FilterChip_Click;
            FilterChips.Children.Add(b);
            _filterButtons.Add(b);
        }

        private void UpdateChipStyles()
        {
            Brush selBg = ThemeManager.GetBrush("Brush.Accent");
            Brush selFg = ThemeManager.GetBrush("Brush.ChipSelectedText");
            Brush normBg = ThemeManager.GetBrush("Brush.SurfaceAlt");
            Brush normFg = ThemeManager.GetBrush("Brush.TextSecondary");
            foreach (Button b in _filterButtons)
            {
                string tag = (b.Tag as string) ?? "";
                bool selected = string.Equals(tag, _activityFilter ?? "", StringComparison.Ordinal);
                b.Background = selected ? selBg : normBg;
                b.Foreground = selected ? selFg : normFg;
            }
        }

        private void FilterChip_Click(object sender, RoutedEventArgs e)
        {
            Button b = sender as Button;
            if (b == null) return;
            string next = (b.Tag as string) ?? "";
            if (string.Equals(next, _activityFilter ?? "", StringComparison.Ordinal)) return;
            _activityFilter = next;
            UpdateChipStyles();
            ReloadActivities();
            ActivityScroll.ScrollToTop();
            AnimateContentIn(ActivityContent);
        }

        // ---------- actions ----------

        private async void StartSyncthing_Click(object sender, RoutedEventArgs e)
        {
            StartButton.IsEnabled = false;
            string err = await _controller.StartSyncthingAsync();
            StartButton.IsEnabled = true;
            if (err != null) _controller.RaiseNotification("无法启动 Syncthing", err, true);
        }

        private async void PauseAll_Click(object sender, RoutedEventArgs e)
        {
            if (_lastSnapshot == null) return;
            bool pause = !_lastSnapshot.AllPaused;
            _pauseBusy = true;
            PauseAllBtn.IsEnabled = false;
            string err = await _controller.PauseAllAsync(pause);
            _pauseBusy = false;
            if (_lastSnapshot != null) PauseAllBtn.IsEnabled = _lastSnapshot.ApiAvailable && _lastSnapshot.SyncthingVersionSupported && _lastSnapshot.Folders.Count > 0;
            if (err != null) _controller.RaiseNotification("操作失败", err, true);
        }

        private async void RescanAll_Click(object sender, RoutedEventArgs e)
        {
            _rescanBusy = true;
            RescanAllBtn.IsEnabled = false;
            string err = await _controller.RescanAllAsync();
            _rescanBusy = false;
            if (_lastSnapshot != null) RescanAllBtn.IsEnabled = _lastSnapshot.ApiAvailable && _lastSnapshot.SyncthingVersionSupported;
            if (err != null) _controller.RaiseNotification("重新扫描失败", err, true);
        }

        private void Pin_Click(object sender, RoutedEventArgs e)
        {
            _isPinned = PinBtn.IsChecked == true;
            Topmost = _isPinned;
        }

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            App app = Application.Current as App;
            if (app != null) app.ShowSettings();
        }

        private void OpenWeb_Click(object sender, RoutedEventArgs e)
        {
            _controller.OpenWebUi();
        }

        private async void FolderToggle_Click(object sender, RoutedEventArgs e)
        {
            Button b = sender as Button;
            if (b == null) return;
            FolderVm vm = b.Tag as FolderVm;
            if (vm == null) return;
            b.IsEnabled = false;
            string err = await _controller.SetFolderPausedAsync(vm.Id, !vm.Paused);
            b.IsEnabled = true;
            if (err != null) _controller.RaiseNotification("操作失败", err, true);
        }

        private async void DeviceToggle_Click(object sender, RoutedEventArgs e)
        {
            Button b = sender as Button;
            if (b == null) return;
            DeviceVm vm = b.Tag as DeviceVm;
            if (vm == null || string.IsNullOrEmpty(vm.Id)) return;
            b.IsEnabled = false;
            string err = await _controller.SetDevicePausedAsync(vm.Id, !vm.Paused);
            b.IsEnabled = true;
            if (err != null) _controller.RaiseNotification("操作失败", err, true);
        }

        private async void FolderRescan_Click(object sender, RoutedEventArgs e)
        {
            Button b = sender as Button;
            if (b == null) return;
            FolderVm vm = b.Tag as FolderVm;
            if (vm == null) return;
            b.IsEnabled = false;
            string err = await _controller.RescanFolderAsync(vm.Id);
            b.IsEnabled = true;
            if (err != null) _controller.RaiseNotification("重新扫描失败", err, true);
        }

        private async void FolderOpen_Click(object sender, RoutedEventArgs e)
        {
            Button b = sender as Button;
            FolderVm vm = b == null ? null : b.Tag as FolderVm;
            if (vm == null || string.IsNullOrWhiteSpace(vm.Path)) return;
            string folder = ExpandUserHomePath(vm.Path);
            b.IsEnabled = false;
            string error = null;
            try { error = await Task.Run(() => OpenInExplorer(folder, null)); }
            catch (Exception ex) { error = "无法打开文件资源管理器：" + ex.Message; }
            finally { b.IsEnabled = true; }
            if (error != null) _controller.RaiseNotification("无法打开文件夹", error, true);
        }

        private async void ActivityOpenFolder_Click(object sender, RoutedEventArgs e)
        {
            Button b = sender as Button;
            ActivityVm vm = b == null ? null : b.Tag as ActivityVm;
            if (vm == null || string.IsNullOrWhiteSpace(vm.OpenFolderPath)) return;
            string folder = vm.OpenFolderPath;
            string file = vm.OpenFilePath;
            b.IsEnabled = false;
            string error = null;
            try { error = await Task.Run(() => OpenInExplorer(folder, file)); }
            catch (Exception ex) { error = "无法打开文件资源管理器：" + ex.Message; }
            finally { b.IsEnabled = true; }
            if (error != null) _controller.RaiseNotification("无法打开文件夹", error, true);
        }
    }
}
