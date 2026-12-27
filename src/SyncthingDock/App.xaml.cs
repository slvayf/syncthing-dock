using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using SyncthingDock.Models;
using SyncthingDock.Services;
using SyncthingDock.Ui;

namespace SyncthingDock
{
    public partial class App : Application
    {
        private Mutex _mutex;
        private EventWaitHandle _showEvent;
        private SettingsService _settingsService;
        private AppSettings _settings;
        private DockController _controller;
        private MainWindow _mainWindow;
        private TrayIconService _tray;
        private readonly Queue<NotificationMessage> _pendingNotifications = new Queue<NotificationMessage>();
        private bool _exiting;
        private int _pendingShow;

        public bool IsExiting { get { return _exiting; } }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            AppLog.Info("==== Syncthing Dock 启动 ====");
            DispatcherUnhandledException += OnDispatcherUnhandledException;

            // --data-dir is a dev/test switch. A low-integrity instance needs it;
            // a normal launch from a low-integrity location hits the guard below.
            bool hasDataDirArg = AppPaths.HasDataDirArg(e.Args);
            bool lowIntegrity = IntegrityCheck.IsLowIntegrity();
            // Check this BEFORE AppPaths.Initialize: a Low-integrity process cannot create
            // the data directory, and we want the guard to have zero filesystem side effects.
            if (lowIntegrity && !hasDataDirArg)
            {
                MessageBox.Show(
                    "Syncthing Dock 正在以「低完整性（Low integrity）」权限运行。\n\n" +
                    "常见原因：exe 文件带有低完整性标签（可能继承自受限目录或工作区），Windows 因此降低了进程权限。\n\n" +
                    "低权限下无法保存设置、写入开机自启，也无法正常启动 Syncthing 和显示托盘图标。\n\n" +
                    "请将 SyncthingDock.exe 复制到本地普通目录（例如 %LOCALAPPDATA%\\Programs\\SyncthingDock）后再运行。\n\n" +
                    "从源码运行时，也可以运行 tools\\install.ps1 安装并启动。",
                    "Syncthing Dock", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown(1);
                return;
            }

            try
            {
                AppPaths.Initialize(e.Args);
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法初始化数据目录：\n" + ex.Message, "Syncthing Dock");
                Shutdown(1);
                return;
            }

            bool created;
            // Only a Low-integrity test instance gets its own mutex suffix.
            // A normal-integrity process always shares the normal single-instance mutex,
            // even if someone passes --data-dir.
            bool isTestInstance = lowIntegrity && hasDataDirArg;
            string instanceSuffix = isTestInstance ? ".test" : "";
            try
            {
                // Create/open the wake-up event before taking the single-instance mutex so a
                // second instance can never find the mutex before the event exists.
                try
                {
                    _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset,
                        @"Local\SyncthingDock.ShowPanel" + instanceSuffix);
                }
                catch { }

                _mutex = new Mutex(true, @"Local\SyncthingDock.SingleInstance" + instanceSuffix, out created);
                if (!created)
                {
                    // A duplicate auto-start (--minimized) must not pop up the panel.
                    if (_showEvent != null && !AppPaths.StartMinimized)
                    {
                        try { _showEvent.Set(); } catch { }
                    }
                    Shutdown();
                    return;
                }
                if (_showEvent != null) StartShowListener();
            }
            catch (Exception ex)
            {
                AppLog.Error("单实例初始化失败", ex);
                MessageBox.Show("Syncthing Dock 启动失败：\n" + ex.Message, "Syncthing Dock", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
                return;
            }

            try
            {
                _settingsService = new SettingsService(AppPaths.SettingsPath);
                _settings = _settingsService.Load();
                SettingsService.Normalize(_settings);
                bool settingsRecovered = _settingsService.LastLoadRecovered;
                bool settingsRepairSaved = false;
                if (settingsRecovered)
                {
                    // A damaged file is backed up once and then repaired with defaults so it
                    // won't be backed up again on every launch. Seed LaunchAtLogin from the
                    // current Run entry so recovery never silently changes autostart.
                    try
                    {
                        if (!AppPaths.IsTestMode) _settings.LaunchAtLogin = new StartupService().IsRegistered();
                        if (!string.IsNullOrEmpty(_settingsService.LastRecoveryBackupPath))
                        {
                            _settingsService.Save(_settings);
                            settingsRepairSaved = true;
                        }
                    }
                    catch (Exception ex) { AppLog.Warn("恢复默认设置并写回失败: " + ex.Message); }
                }
                else if (_settingsService.LastLoadFileMissing ||
                         _settingsService.LastLoadWindowWidthNeedsBackfill ||
                         _settingsService.LastLoadWindowHeightNeedsBackfill)
                {
                    // First run or old config missing window fields: write the defaults back so
                    // WindowWidth/WindowHeight (500/820) exist in settings.json from the start.
                    if (_settingsService.LastLoadFileMissing && !AppPaths.IsTestMode)
                    {
                        try { _settings.LaunchAtLogin = new StartupService().IsRegistered(); }
                        catch (Exception ex) { AppLog.Warn("初始化开机自启状态失败: " + ex.Message); }
                    }
                    try { _settingsService.Save(_settings); }
                    catch (Exception ex) { AppLog.Warn("写入初始设置失败: " + ex.Message); }
                }

                TryAutoDetectSyncthingExePath(!settingsRecovered || settingsRepairSaved);

                ThemeManager.Init();
                ThemeManager.Apply(_settings.Theme);

                _controller = new DockController(_settingsService, _settings);
                _controller.SnapshotUpdated += OnSnapshotUpdated;
                _controller.NotificationRequested += OnNotificationRequested;
                _controller.Start();

                _mainWindow = new MainWindow(_controller);
                _tray = new TrayIconService(TogglePanel, ShowPanelFromMenu, ShowSettings, ExitApp);
                if (settingsRecovered) ShowSettingsRecoveryNotice(settingsRepairSaved);
                FlushPendingNotifications();

                ThemeManager.ThemeChanged += OnThemeChanged;
                SessionEnding += OnSessionEnding;

                _controller.RequestRefresh();
                if (Interlocked.Exchange(ref _pendingShow, 0) != 0 || !AppPaths.StartMinimized)
                    _mainWindow.ShowPanel();
            }
            catch (Exception ex)
            {
                AppLog.Error("启动失败", ex);
                MessageBox.Show("Syncthing Dock 启动失败：\n" + ex.Message, "Syncthing Dock", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
            }
        }

        private void TryAutoDetectSyncthingExePath(bool persist)
        {
            try
            {
                SyncthingPathResolution resolution = SyncthingLocator.Resolve(_settings.SyncthingExePath);
                if (!resolution.Found) return;
                if (string.Equals(resolution.Path, _settings.SyncthingExePath ?? "", StringComparison.OrdinalIgnoreCase)) return;
                // PATH is only a manual/suggestion source: never auto-persist it and never
                // let it silently become the login auto-start target.
                if (string.Equals(resolution.Source, "PATH", StringComparison.OrdinalIgnoreCase))
                {
                    AppLog.Info("仅在 PATH 中找到 Syncthing，未自动采用: " + resolution.Path);
                    return;
                }

                AppLog.Info("自动检测到 Syncthing 可执行文件（" + resolution.Source + "）: " + resolution.Path);
                _settings.SyncthingExePath = resolution.Path;
                if (!persist)
                {
                    AppLog.Warn("设置恢复尚未完成，自动检测路径仅在本次运行使用，不写回设置文件");
                    return;
                }
                try { _settingsService.Save(_settings); }
                catch (Exception ex) { AppLog.Warn("保存自动检测的 Syncthing 路径失败: " + ex.Message); }
            }
            catch (Exception ex) { AppLog.Warn("自动检测 Syncthing 可执行文件失败: " + ex.Message); }
        }

        private void StartShowListener()
        {
            Thread t = new Thread(delegate()
            {
                while (true)
                {
                    try
                    {
                        if (!_showEvent.WaitOne()) break;
                    }
                    catch { break; }
                    try
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (_exiting) return;
                            if (_mainWindow != null) _mainWindow.ShowPanel();
                            else Interlocked.Exchange(ref _pendingShow, 1);
                        }));
                    }
                    catch { break; }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private void OnSnapshotUpdated(DockSnapshot s)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action<DockSnapshot>(OnSnapshotUpdated), s);
                return;
            }
            if (_tray != null) _tray.UpdateSnapshot(s);
        }

        private void OnNotificationRequested(NotificationMessage n)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action<NotificationMessage>(OnNotificationRequested), n);
                return;
            }
            if (n == null || _exiting) return;
            if (_tray == null)
            {
                _pendingNotifications.Enqueue(n);
                return;
            }
            _tray.ShowBalloon(n.Title, n.Text, n.IsError);
        }

        private void FlushPendingNotifications()
        {
            if (_tray == null) return;
            while (_pendingNotifications.Count > 0)
            {
                NotificationMessage n = _pendingNotifications.Dequeue();
                if (n != null) _tray.ShowBalloon(n.Title, n.Text, n.IsError);
            }
        }

        private void ShowSettingsRecoveryNotice(bool repairSaved)
        {
            if (_tray == null || _settingsService == null) return;
            string backup = _settingsService.LastRecoveryBackupPath;
            string backupName = string.IsNullOrEmpty(backup) ? null : Path.GetFileName(backup);
            string title;
            string text;
            if (!string.IsNullOrEmpty(backupName) && repairSaved)
            {
                title = "Syncthing Dock 设置已恢复";
                text = "settings.json 无法读取或解析，已备份为 " + backupName +
                       " 并恢复默认设置。开机自启状态保持原样，请在设置中检查并保存。";
            }
            else if (!string.IsNullOrEmpty(backupName))
            {
                title = "Syncthing Dock 设置文件异常";
                text = "settings.json 无法读取或解析，已备份为 " + backupName +
                       " 并回退默认设置，但无法写回设置文件。请检查配置目录权限；本次未改动开机自启项。";
            }
            else
            {
                title = "Syncthing Dock 设置文件异常";
                text = "settings.json 无法读取或解析，已回退默认设置，但原文件备份失败且未覆盖原文件。请检查配置目录权限；本次未改动开机自启项。";
            }
            _tray.ShowBalloon(title, text, true);
        }

        private void OnThemeChanged()
        {
            if (_mainWindow != null) _mainWindow.RefreshForTheme();
        }

        private void TogglePanel()
        {
            if (_exiting || _mainWindow == null) return;
            if (_mainWindow.IsVisible)
            {
                _mainWindow.HidePanel();
                return;
            }
            if ((DateTime.UtcNow - _mainWindow.LastHiddenAt).TotalMilliseconds < 350) return;
            _mainWindow.ShowPanel();
        }

        /// <summary>Tray menu "打开": always show (no deactivation debounce).</summary>
        private void ShowPanelFromMenu()
        {
            if (!_exiting && _mainWindow != null) _mainWindow.ShowPanel();
        }

        public void ShowSettings()
        {
            if (_mainWindow == null || _exiting) return;
            bool wasVisible = _mainWindow.IsVisible;
            _mainWindow.HidePanel();
            SettingsWindow w = new SettingsWindow(_controller);
            w.ShowDialog();
            if (wasVisible && !_exiting) _mainWindow.ShowPanel();
        }

        public async void ExitApp()
        {
            if (_exiting) return;
            _exiting = true;
            AppLog.Info("==== 退出 ====");
            if (_controller != null) _controller.BeginShutdown();
            try
            {
                if (_mainWindow != null) _mainWindow.HidePanel();
                // Remove the tray immediately so the user cannot reopen the panel while a
                // potentially long stop operation is running.
                try { if (_tray != null) { _tray.Dispose(); _tray = null; } } catch { }
                if (_controller != null && _controller.Settings != null && _controller.Settings.StopSyncthingOnExit)
                {
                    try
                    {
                        string stopError = await _controller.StopSyncthingAsync();
                        if (stopError != null) AppLog.Warn("退出时停止 Syncthing 未完成: " + stopError);
                    }
                    catch (Exception ex) { AppLog.Warn("退出时停止 Syncthing 失败: " + ex.Message); }
                }
            }
            catch (Exception ex) { AppLog.Warn("退出流程异常: " + ex.Message); }
            try { if (_tray != null) { _tray.Dispose(); _tray = null; } } catch { }
            try { if (_controller != null) _controller.Dispose(); } catch { }
            Shutdown();
        }

        private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
        {
            AppLog.Info("检测到系统注销/关机");
            try
            {
                if (_controller != null && _controller.Settings != null && _controller.Settings.StopSyncthingOnExit)
                {
                    _controller.BeginShutdown();
                    try
                    {
                        Task t = _controller.StopSyncthingAsync();
                        t.Wait(5000);
                    }
                    catch { }
                }
            }
            catch { }
            try { if (_tray != null) { _tray.Dispose(); _tray = null; } } catch { }
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            AppLog.Error("UI 未处理异常", e.Exception);
            e.Handled = true;
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { if (_tray != null) { _tray.Dispose(); _tray = null; } } catch { }
            try { if (_controller != null) { _controller.Dispose(); _controller = null; } } catch { }
            try { if (_showEvent != null) _showEvent.Dispose(); } catch { }
            try
            {
                if (_mutex != null)
                {
                    try { _mutex.ReleaseMutex(); } catch { }
                    _mutex.Dispose();
                }
            }
            catch { }
            base.OnExit(e);
        }
    }
}
