using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using SyncthingDock.Models;

namespace SyncthingDock.Services
{
    public class NotificationMessage
    {
        public string Title = "";
        public string Text = "";
        public bool IsError;
    }

    public class DockController : IDisposable
    {
        private const int StartupApiWaitSeconds = 20;
        private const int ApiDownReportSeconds = 20;

        private readonly SettingsService _settingsService;
        private readonly SyncthingClient _client;
        private readonly SyncthingProcessManager _processManager;
        private readonly EventStreamService _events;
        private readonly StartupService _startup = new StartupService();

        private ActivityFeed _feed;
        private CancellationTokenSource _loopCts;
        private readonly CancellationTokenSource _shutdownCts = new CancellationTokenSource();
        private int _refreshQueued;
        private int _configGeneration;
        private int _appliedGeneration;
        private int _sessionReset;
        private int _shuttingDown;
        // Serializes Syncthing start and stop paths (startup auto-start, the panel
        // Start button, and exit/shutdown) so they cannot race.
        private readonly SemaphoreSlim _startGate = new SemaphoreSlim(1, 1);
        // Serializes all status refreshes. Actions and events wait for an in-flight
        // refresh instead of being dropped; generation-based cache clears also run here.
        private readonly SemaphoreSlim _refreshGate = new SemaphoreSlim(1, 1);
        // Orders process launches against BeginShutdown so no new Syncthing process can be
        // started once the exit flow has begun.
        private readonly object _lifecycleGate = new object();
        private int _disposed;
        private volatile bool _panelVisible;
        private DockSnapshot _lastSnapshot;
        private string _versionCache = "";
        private List<FolderConfigInfo> _folderConfigs;
        private List<DeviceConfigInfo> _deviceConfigs;
        private DateTime _configsAt = DateTime.MinValue;
        private readonly Dictionary<string, DockFolder> _folderCache = new Dictionary<string, DockFolder>(StringComparer.OrdinalIgnoreCase);
        private DateTime _lastSampleAt = DateTime.MinValue;
        private long _lastInBytes;
        private long _lastOutBytes;
        private double _inRate;
        private double _outRate;
        private string _lastStartTime = "";
        private DateTime _apiDownSince = DateTime.MinValue;
        private string _lastStatusError = "";
        private bool _apiKnown;
        private DateTime _lastNotifyAt = DateTime.MinValue;
        private readonly Dictionary<string, DateTime> _notifySeen = new Dictionary<string, DateTime>();
        private readonly object _notifyGate = new object();
        private readonly object _devicePauseGate = new object();
        private readonly HashSet<string> _devicePauseSuppress = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public AppSettings Settings { get; private set; }
        public ActivityFeed Feed { get { return _feed; } }

        public event Action<DockSnapshot> SnapshotUpdated;
        public event Action HistoryChanged;
        public event Action<NotificationMessage> NotificationRequested;

        public bool PanelVisible
        {
            get { return _panelVisible; }
            set { _panelVisible = value; }
        }

        /// <summary>Set once shutdown begins; no start path may launch Syncthing afterwards.</summary>
        public void BeginShutdown()
        {
            lock (_lifecycleGate) { Interlocked.Exchange(ref _shuttingDown, 1); }
            try { _shutdownCts.Cancel(); } catch { }
        }

        private bool IsShuttingDown { get { return Volatile.Read(ref _shuttingDown) != 0; } }

        public DockController(SettingsService settingsService, AppSettings settings)
        {
            _settingsService = settingsService;
            Settings = settings;
            _client = new SyncthingClient(settings.WebUiUrl, settings.SyncthingConfigPath);
            _processManager = new SyncthingProcessManager(delegate { return ResolveSyncthingExePath(); });
            _events = new EventStreamService(_client);
            _events.EventReceived += OnEventReceived;
        }

        private string ResolveSyncthingExePath()
        {
            SyncthingPathResolution resolution = SyncthingLocator.Resolve(Settings.SyncthingExePath);
            return resolution.Found ? resolution.Path : "";
        }

        private bool IsPathOnlyExecutable()
        {
            SyncthingPathResolution resolution = SyncthingLocator.Resolve(Settings.SyncthingExePath);
            return resolution.Found && string.Equals(resolution.Source, "PATH", StringComparison.OrdinalIgnoreCase);
        }

        public void Start()
        {
            // Recent activity lives in memory only. It is replayed from Syncthing's
            // own event buffers by EventStreamService; no history file is written.
            _feed = new ActivityFeed();
            _feed.Changed += OnFeedChanged;

            try
            {
                // After recovering a damaged settings file, leave the existing Run entry
                // untouched for this run. The repaired defaults were seeded from the
                // current Run state, and a later explicit save will reconcile it.
                if (!AppPaths.IsTestMode && !_settingsService.LastLoadRecovered)
                {
                    // Keep our Run value in sync with the saved setting (also cleans a stale entry
                    // left after a manual settings edit).
                    SetLaunchAtLogin(Settings.LaunchAtLogin);
                }
            }
            catch (Exception ex) { AppLog.Warn("同步开机自启项失败: " + ex.Message); }

            _events.Start();
            _loopCts = new CancellationTokenSource();
            CancellationToken ct = _loopCts.Token;
            Task.Run(new Func<Task>(() => LoopAsync(ct)));
            Task.Run(new Func<Task>(StartupTasksAsync));
        }

        private async Task StartupTasksAsync()
        {
            string error = null;
            if (Settings.StartSyncthingOnLaunch)
            {
                try { error = await StartSyncthingAsync(false).ConfigureAwait(false); }
                catch (Exception ex)
                {
                    AppLog.Error("自动启动 Syncthing 失败", ex);
                    error = "自动启动 Syncthing 失败：" + ex.Message;
                }
            }
            if (!string.IsNullOrEmpty(error) && !IsShuttingDown)
                RaiseNotification("自动启动 Syncthing 失败", error, true, "autostart|" + error);
            try { await RefreshOnceAsync().ConfigureAwait(false); } catch { }
        }

        private async Task LoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try { await RefreshOnceAsync().ConfigureAwait(false); }
                catch (Exception ex) { AppLog.Warn("刷新状态失败: " + ex.Message); }
                // Hidden panels don't need progress/rate updates every second: state changes
                // still arrive through the event stream and trigger a coalesced refresh.
                int delay = _panelVisible ? 1200 : 5000;
                try { await Task.Delay(delay, ct).ConfigureAwait(false); }
                catch { break; }
            }
        }

        private void OnFeedChanged()
        {
            Action h = HistoryChanged;
            if (h != null) h();
        }

        public void RequestRefresh()
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            // Event bursts (startup replay, bulk sync) only need one follow-up refresh.
            if (Interlocked.Exchange(ref _refreshQueued, 1) == 1) return;
            Task.Run(new Func<Task>(async delegate
            {
                try
                {
                    await Task.Delay(70).ConfigureAwait(false);
                    await _refreshGate.WaitAsync().ConfigureAwait(false);
                    // Release the queued flag while holding the gate: events that arrive
                    // during the refresh must schedule another pass instead of being lost.
                    Interlocked.Exchange(ref _refreshQueued, 0);
                    try { await RefreshCoreAsync().ConfigureAwait(false); }
                    finally { _refreshGate.Release(); }
                }
                catch { Interlocked.Exchange(ref _refreshQueued, 0); }
            }));
        }

        public async Task RefreshOnceAsync()
        {
            await _refreshGate.WaitAsync().ConfigureAwait(false);
            try { await RefreshCoreAsync().ConfigureAwait(false); }
            finally { _refreshGate.Release(); }
        }

        private void InvalidateConfigCache()
        {
            Interlocked.Increment(ref _configGeneration);
        }

        private async Task RefreshCoreAsync()
        {
            try
            {
                int gen = Volatile.Read(ref _configGeneration);
                if (Interlocked.Exchange(ref _sessionReset, 0) != 0)
                {
                    // API endpoint/config path changed: drop everything tied to the old endpoint.
                    _lastStartTime = "";
                    _folderCache.Clear();
                    _lastSampleAt = DateTime.MinValue;
                    _lastInBytes = 0;
                    _lastOutBytes = 0;
                    _inRate = 0;
                    _outRate = 0;
                    _apiDownSince = DateTime.MinValue;
                    _lastStatusError = "";
                    _apiKnown = false;
                    _folderConfigs = null;
                    _deviceConfigs = null;
                    _configsAt = DateTime.MinValue;
                    _versionCache = "";
                    _appliedGeneration = gen;
                }
                else if (_appliedGeneration != gen)
                {
                    // Config caches were invalidated by an action or by Syncthing's own
                    // config events. Clear them here, inside the refresh gate, so background
                    // readers never observe a half-cleared cache. The version is kept: a config
                    // change does not imply a different Syncthing build.
                    _folderConfigs = null;
                    _deviceConfigs = null;
                    _configsAt = DateTime.MinValue;
                    _appliedGeneration = gen;
                }

                DockSnapshot s = new DockSnapshot();
                SyncthingStatusInfo status = null;
                Exception statusError = null;
                try { status = await _client.GetStatusAsync().ConfigureAwait(false); }
                catch (Exception ex) { status = null; statusError = ex; }
                bool api = status != null;
                s.ApiAvailable = api;
                // When the API answers, Syncthing is obviously running; skip the
                // comparatively costly process lookup on the normal path.
                s.ProcessRunning = api || _processManager.IsRunning();

                if (api)
                {
                    _apiKnown = true;
                    _apiDownSince = DateTime.MinValue;
                    _lastStatusError = "";
                }
                else if (s.ProcessRunning)
                {
                    if (_apiDownSince == DateTime.MinValue) _apiDownSince = DateTime.UtcNow;
                    _lastStatusError = SyncthingDiagnostics.DescribeApiFailure(statusError);
                }
                else
                {
                    _apiDownSince = DateTime.MinValue;
                    _lastStatusError = "";
                    _apiKnown = false;
                }

                List<DockFolder> folders = new List<DockFolder>();
                List<DockDevice> devices = new List<DockDevice>();
                ConnectionsInfo conns = null;
                SyncthingSupportState supportState = SyncthingSupportState.Unknown;
                List<FolderConfigInfo> folderConfigs = _folderConfigs;
                List<DeviceConfigInfo> deviceConfigs = _deviceConfigs;
                string foldersLoadError = "";
                string devicesLoadError = "";
                bool devicesLoadFailed = false;

                if (api)
                {
                    s.MyDeviceId = status.MyId ?? "";
                    string startTime = status.StartTime ?? "";
                    if (_lastStartTime != startTime)
                    {
                        _lastStartTime = startTime;
                        _events.RequestResync();
                        _folderConfigs = null;
                        _deviceConfigs = null;
                        _configsAt = DateTime.MinValue;
                        _versionCache = "";
                        _folderCache.Clear();
                        _lastSampleAt = DateTime.MinValue;
                        _lastInBytes = 0;
                        _lastOutBytes = 0;
                        _inRate = 0;
                        _outRate = 0;
                        AppLog.Info("检测到 Syncthing 启动时间变化: " + startTime);
                    }

                    string version = _versionCache;
                    if (string.IsNullOrEmpty(version))
                    {
                        try
                        {
                            SyncthingVersionInfo v = await _client.GetVersionAsync().ConfigureAwait(false);
                            string fetched = v == null ? "" : (v.Version ?? "");
                            if (!string.IsNullOrEmpty(fetched))
                            {
                                version = fetched;
                                if (Volatile.Read(ref _configGeneration) == gen) _versionCache = fetched;
                            }
                        }
                        catch { }
                    }
                    s.SyncthingVersion = version;
                    supportState = SyncthingSupport.Evaluate(version);

                    bool needConfigs = _folderConfigs == null || (DateTime.UtcNow - _configsAt).TotalSeconds > 20;
                    if (needConfigs)
                    {
                        List<FolderConfigInfo> fetchedFolders = null;
                        List<DeviceConfigInfo> fetchedDevices = null;
                        string folderError = "";
                        string deviceError = "";
                        bool foldersOk = false;
                        bool devicesOk = false;
                        try
                        {
                            fetchedFolders = await _client.GetFoldersAsync().ConfigureAwait(false);
                            foldersOk = fetchedFolders != null;
                            if (!foldersOk) folderError = "未返回文件夹配置";
                        }
                        catch (Exception ex)
                        {
                            folderError = SyncthingDiagnostics.DescribeApiFailure(ex);
                            AppLog.Warn("读取 Syncthing 文件夹配置失败: " + ex.Message);
                        }
                        try
                        {
                            fetchedDevices = await _client.GetDevicesAsync().ConfigureAwait(false);
                            devicesOk = fetchedDevices != null;
                            if (!devicesOk) deviceError = "未返回设备配置";
                        }
                        catch (Exception ex)
                        {
                            deviceError = SyncthingDiagnostics.DescribeApiFailure(ex);
                            AppLog.Warn("读取 Syncthing 设备配置失败: " + ex.Message);
                        }

                        bool canCommit = Volatile.Read(ref _configGeneration) == gen;
                        if (canCommit)
                        {
                            if (foldersOk) _folderConfigs = fetchedFolders;
                            if (devicesOk) _deviceConfigs = fetchedDevices;
                            if (foldersOk && devicesOk) _configsAt = DateTime.UtcNow;
                        }

                        folderConfigs = foldersOk ? fetchedFolders : _folderConfigs;
                        deviceConfigs = devicesOk ? fetchedDevices : _deviceConfigs;
                        foldersLoadError = foldersOk ? "" : folderError;
                        devicesLoadFailed = !devicesOk;
                        devicesLoadError = devicesOk ? "" : deviceError;
                    }
                    else
                    {
                        folderConfigs = _folderConfigs;
                        deviceConfigs = _deviceConfigs;
                    }
                    s.FoldersLoadError = foldersLoadError;
                    s.DevicesLoadFailed = devicesLoadFailed;
                    s.DevicesLoadError = devicesLoadError;

                    try { conns = await _client.GetConnectionsAsync().ConfigureAwait(false); } catch { conns = null; }

                    if (deviceConfigs != null)
                    {
                        foreach (DeviceConfigInfo d in deviceConfigs)
                        {
                            if (d.Id == s.MyDeviceId)
                            {
                                s.MyDeviceName = d.Name ?? "";
                                continue;
                            }
                            DockDevice dd = new DockDevice();
                            dd.Id = d.Id;
                            dd.Name = string.IsNullOrEmpty(d.Name) ? DisplayFormat.ShortId(d.Id) : d.Name;
                            dd.Paused = d.Paused;
                            dd.ConnectionKnown = conns != null;
                            if (conns != null)
                            {
                                foreach (ConnectionInfo c in conns.Devices)
                                {
                                    if (c.DeviceId != d.Id) continue;
                                    dd.Connected = c.Connected;
                                    dd.Address = c.Address ?? "";
                                    dd.ClientVersion = c.ClientVersion ?? "";
                                    break;
                                }
                            }
                            devices.Add(dd);
                        }
                    }
                    if (string.IsNullOrEmpty(s.MyDeviceName)) s.MyDeviceName = "本机";

                    if (folderConfigs != null)
                    {
                        foreach (FolderConfigInfo fc in folderConfigs)
                        {
                            DockFolder df = new DockFolder();
                            df.Id = fc.Id;
                            df.Label = string.IsNullOrEmpty(fc.Label) ? fc.Id : fc.Label;
                            df.Path = fc.Path ?? "";
                            df.Paused = fc.Paused;
                            FolderStatusInfo fs = null;
                            try { fs = await _client.GetFolderStatusAsync(fc.Id).ConfigureAwait(false); } catch { }
                            df.State = ResolveEffectiveFolderState(fc, fs, s.MyDeviceId);
                            if (fs != null)
                            {
                                df.GlobalFiles = fs.GlobalFiles;
                                df.GlobalDirectories = fs.GlobalDirectories;
                                df.LocalFiles = fs.LocalFiles;
                                df.LocalDirectories = fs.LocalDirectories;
                                df.NeedFiles = fs.NeedFiles;
                                df.NeedTotalItems = fs.NeedTotalItems;
                                df.GlobalBytes = fs.GlobalBytes;
                                df.LocalBytes = fs.LocalBytes;
                                df.NeedBytes = fs.NeedBytes;
                                df.ReceiveOnlyTotalItems = fs.ReceiveOnlyTotalItems;
                                df.Errors = fs.Errors;
                                df.PullErrors = fs.PullErrors;
                                df.Error = fs.Error ?? "";
                                df.Progress = ComputeProgress(df);
                            }
                            else
                            {
                                df.Progress = 0;
                            }
                            // While a folder is paused, /rest/db/status has no summary. Keep showing
                            // the numbers we saw just before it was paused.
                            if (df.Paused && df.GlobalFiles == 0 && df.GlobalBytes == 0 && df.GlobalDirectories == 0)
                            {
                                DockFolder cachedFolder;
                                if (_folderCache.TryGetValue(fc.Id, out cachedFolder))
                                {
                                    df.GlobalFiles = cachedFolder.GlobalFiles;
                                    df.GlobalDirectories = cachedFolder.GlobalDirectories;
                                    df.GlobalBytes = cachedFolder.GlobalBytes;
                                    df.LocalFiles = cachedFolder.LocalFiles;
                                    df.LocalDirectories = cachedFolder.LocalDirectories;
                                    df.LocalBytes = cachedFolder.LocalBytes;
                                    df.NeedFiles = cachedFolder.NeedFiles;
                                    df.NeedTotalItems = cachedFolder.NeedTotalItems;
                                    df.NeedBytes = cachedFolder.NeedBytes;
                                    df.ReceiveOnlyTotalItems = cachedFolder.ReceiveOnlyTotalItems;
                                    df.Progress = cachedFolder.Progress;
                                }
                            }
                            else if (df.GlobalFiles > 0 || df.GlobalBytes > 0 || df.GlobalDirectories > 0)
                            {
                                _folderCache[fc.Id] = df;
                            }
                            folders.Add(df);
                        }
                    }
                }
                else
                {
                    if (_lastSnapshot != null)
                    {
                        foreach (DockFolder f in _lastSnapshot.Folders)
                        {
                            DockFolder nf = new DockFolder();
                            nf.Id = f.Id;
                            nf.Label = f.Label;
                            nf.Path = f.Path;
                            nf.Paused = f.Paused;
                            nf.State = "offline";
                            nf.GlobalFiles = f.GlobalFiles;
                            nf.GlobalDirectories = f.GlobalDirectories;
                            nf.GlobalBytes = f.GlobalBytes;
                            nf.LocalBytes = f.LocalBytes;
                            nf.LocalFiles = f.LocalFiles;
                            nf.LocalDirectories = f.LocalDirectories;
                            nf.NeedFiles = f.NeedFiles;
                            nf.NeedTotalItems = f.NeedTotalItems;
                            nf.NeedBytes = f.NeedBytes;
                            nf.ReceiveOnlyTotalItems = f.ReceiveOnlyTotalItems;
                            nf.Errors = f.Errors;
                            nf.PullErrors = f.PullErrors;
                            nf.Error = f.Error;
                            nf.Progress = f.Progress;
                            folders.Add(nf);
                        }
                        s.MyDeviceId = _lastSnapshot.MyDeviceId;
                        s.MyDeviceName = _lastSnapshot.MyDeviceName;
                    }
                    s.SyncthingVersion = _versionCache;
                }

                s.Folders = folders;
                s.Devices = devices;
                s.SyncthingVersionSupported = api && supportState == SyncthingSupportState.Supported;

                if (conns != null)
                {
                    DateTime nowUtc = DateTime.UtcNow;
                    if (_lastSampleAt != DateTime.MinValue)
                    {
                        double dt = (nowUtc - _lastSampleAt).TotalSeconds;
                        if (dt >= 0.15)
                        {
                            double inBps = 0, outBps = 0;
                            if (conns.InBytesTotal >= _lastInBytes) inBps = (conns.InBytesTotal - _lastInBytes) / dt;
                            if (conns.OutBytesTotal >= _lastOutBytes) outBps = (conns.OutBytesTotal - _lastOutBytes) / dt;
                            _inRate = _inRate * 0.3 + inBps * 0.7;
                            _outRate = _outRate * 0.3 + outBps * 0.7;
                        }
                    }
                    _lastSampleAt = nowUtc;
                    _lastInBytes = conns.InBytesTotal;
                    _lastOutBytes = conns.OutBytesTotal;
                }
                else
                {
                    _lastSampleAt = DateTime.MinValue;
                    _inRate = 0;
                    _outRate = 0;
                }
                s.InBytesPerSecond = _inRate;
                s.OutBytesPerSecond = _outRate;

                bool anyStopped = false, anyErrorCounts = false, anyUnknown = false, anyUnshared = false;
                bool anyOutOfSync = false, anyLocalAdditions = false;
                bool anySyncing = false, anySyncPreparing = false, anySyncWaiting = false;
                bool anyScanning = false, anyScanWaiting = false, anyCleaning = false, anyCleanWaiting = false;
                long outOfSyncItems = 0, localAdditionItems = 0;
                int unknownCount = 0, unsharedCount = 0;

                foreach (DockFolder f in folders)
                {
                    s.TotalBytes += f.GlobalBytes > 0 ? f.GlobalBytes : f.LocalBytes;
                    s.TotalNeedItems += f.NeedTotalItems;
                    s.TotalNeedBytes += f.NeedBytes;
                    string st = (f.State ?? "").ToLowerInvariant();
                    // Paused config is refreshed every 20s and also immediately on config
                    // events, while /rest/db/status reflects a pause immediately; count either
                    // so the aggregate never calls paused folders "up to date" in between.
                    if (f.Paused || st == "paused") s.PausedCount++;
                    if (st == "error" || f.Errors > 0 || f.PullErrors > 0)
                    {
                        if (string.IsNullOrEmpty(s.LastError))
                            s.LastError = string.IsNullOrEmpty(f.Error) ? "文件夹「" + f.Label + "」报告错误" : f.Error;
                        if (st == "error") anyStopped = true;
                        else anyErrorCounts = true;
                    }
                    switch (st)
                    {
                        case "syncing": anySyncing = true; break;
                        case "sync-preparing": anySyncPreparing = true; break;
                        case "sync-waiting": anySyncWaiting = true; break;
                        case "scanning": anyScanning = true; break;
                        case "scan-waiting": anyScanWaiting = true; break;
                        case "cleaning": anyCleaning = true; break;
                        case "clean-waiting": anyCleanWaiting = true; break;
                        case "out-of-sync": anyOutOfSync = true; outOfSyncItems += f.NeedTotalItems; break;
                        case "local-additions": anyLocalAdditions = true; localAdditionItems += f.ReceiveOnlyTotalItems; break;
                        case "unshared": anyUnshared = true; unsharedCount++; break;
                        case "unknown": anyUnknown = true; unknownCount++; break;
                    }
                }
                int folderCount = folders.Count;
                s.AllPaused = folderCount > 0 && s.PausedCount == folderCount;
                s.SomePaused = s.PausedCount > 0 && !s.AllPaused;
                if (s.TotalBytes > 0)
                    s.OverallProgress = Math.Max(0, Math.Min(100, (s.TotalBytes - s.TotalNeedBytes) * 100.0 / s.TotalBytes));
                else
                    s.OverallProgress = s.TotalNeedItems == 0 ? 100 : 0;

                if (!api)
                {
                    if (s.ProcessRunning)
                    {
                        double downSeconds = _apiDownSince == DateTime.MinValue
                            ? 0
                            : (DateTime.UtcNow - _apiDownSince).TotalSeconds;
                        if (downSeconds >= ApiDownReportSeconds)
                        {
                            string reason = string.IsNullOrEmpty(_lastStatusError) ? "无法连接 Syncthing API" : _lastStatusError;
                            s.StatusKey = "error";
                            s.StatusTitle = "API 连接失败";
                            s.StatusSubtitle = DisplayFormat.Shorten(reason + " · 请检查 API 地址与 API Key", 72);
                            s.StatusTooltip = "无法访问 Syncthing API（" + SyncthingClient.NormalizeBaseUrl(Settings.WebUiUrl) + "）：" + reason +
                                "。请确认 Syncthing 正在运行，并检查设置中的 Web UI/API 地址、配置文件路径与 API Key。";
                        }
                        else
                        {
                            s.StatusKey = "starting";
                            s.StatusTitle = _apiKnown ? "正在重新连接 Syncthing…" : "正在启动 Syncthing…";
                            s.StatusSubtitle = _apiKnown ? "等待 Syncthing 本地接口恢复" : "等待 Syncthing 本地接口就绪";
                        }
                    }
                    else
                    {
                        s.StatusKey = "stopped";
                        s.StatusTitle = "Syncthing 未运行";
                        // The title and the Start button already explain the state and next step.
                        s.StatusSubtitle = "";
                    }
                }
                else if (anyStopped)
                {
                    s.StatusKey = "error";
                    s.StatusTitle = "同步已停止";
                    s.StatusSubtitle = DisplayFormat.Shorten(s.LastError, 72);
                }
                else if (anyErrorCounts)
                {
                    s.StatusKey = "error";
                    s.StatusTitle = "同步出错";
                    s.StatusSubtitle = DisplayFormat.Shorten(s.LastError, 72);
                }
                else if (anyUnshared)
                {
                    s.StatusKey = "warning";
                    s.StatusTitle = "存在未共享文件夹";
                    s.StatusSubtitle = unsharedCount.ToString(CultureInfo.InvariantCulture) + " 个文件夹尚未共享给远程设备";
                }
                else if (anyUnknown || folderConfigs == null)
                {
                    s.StatusKey = "warning";
                    s.StatusTitle = "文件夹状态未知";
                    s.StatusSubtitle = unknownCount > 0
                        ? unknownCount.ToString(CultureInfo.InvariantCulture) + " 个文件夹状态尚未就绪"
                        : "未能读取 Syncthing 文件夹配置";
                    if (folderConfigs == null)
                    {
                        string reason = string.IsNullOrEmpty(s.FoldersLoadError) ? "请检查 Syncthing API 与权限" : s.FoldersLoadError;
                        s.StatusTooltip = "无法读取 Syncthing 文件夹配置：" + reason + "。";
                    }
                }
                else if (anySyncing)
                {
                    s.StatusKey = "syncing";
                    s.StatusTitle = "正在同步…";
                    if (s.TotalNeedItems > 0)
                        s.StatusSubtitle = "还剩 " + s.TotalNeedItems.ToString("N0", CultureInfo.InvariantCulture) + " 项 · " + Math.Round(s.OverallProgress).ToString("0", CultureInfo.InvariantCulture) + "%";
                    else
                        s.StatusSubtitle = "正在传输变更…";
                }
                else if (anySyncPreparing)
                {
                    s.StatusKey = "preparing";
                    s.StatusTitle = "正在准备同步…";
                    s.StatusSubtitle = "Syncthing 正在收集需要同步的变更";
                }
                else if (anySyncWaiting)
                {
                    s.StatusKey = "waiting";
                    s.StatusTitle = "等待同步…";
                    s.StatusSubtitle = "Syncthing 正在等待其它文件夹空闲";
                }
                else if (anyScanning)
                {
                    s.StatusKey = "scanning";
                    s.StatusTitle = "正在扫描文件…";
                    s.StatusSubtitle = "Syncthing 正在扫描文件夹";
                }
                else if (anyScanWaiting)
                {
                    s.StatusKey = "waiting";
                    s.StatusTitle = "等待扫描…";
                    s.StatusSubtitle = "Syncthing 正在等待其它文件夹空闲后扫描";
                }
                else if (anyCleaning)
                {
                    s.StatusKey = "cleaning";
                    s.StatusTitle = "正在清理旧版本…";
                    s.StatusSubtitle = "Syncthing 正在清理旧版本文件";
                }
                else if (anyCleanWaiting)
                {
                    s.StatusKey = "waiting";
                    s.StatusTitle = "等待清理…";
                    s.StatusSubtitle = "Syncthing 正在等待清理旧版本";
                }
                else if (s.AllPaused)
                {
                    s.StatusKey = "paused";
                    s.StatusTitle = "已暂停同步";
                    s.StatusSubtitle = "所有文件夹均已暂停";
                }
                else if (anyOutOfSync)
                {
                    s.StatusKey = "warning";
                    s.StatusTitle = "有 " + outOfSyncItems.ToString("N0", CultureInfo.InvariantCulture) + " 项未同步";
                    s.StatusSubtitle = "Syncthing 当前空闲" + (s.SomePaused ? " · " + s.PausedCount.ToString(CultureInfo.InvariantCulture) + " 个已暂停" : "");
                }
                else if (anyLocalAdditions)
                {
                    s.StatusKey = "warning";
                    s.StatusTitle = localAdditionItems > 0
                        ? "有 " + localAdditionItems.ToString("N0", CultureInfo.InvariantCulture) + " 项本地添加"
                        : "存在本地添加项";
                    s.StatusSubtitle = "仅接收文件夹存在本地更改，尚未同步到远程" + (s.SomePaused ? " · " + s.PausedCount.ToString(CultureInfo.InvariantCulture) + " 个已暂停" : "");
                }
                else
                {
                    s.StatusKey = "synced";
                    s.StatusTitle = "已是最新";
                    s.StatusSubtitle = s.SomePaused ? s.PausedCount.ToString(CultureInfo.InvariantCulture) + " 个已暂停" : "";
                }
                if (api && supportState != SyncthingSupportState.Supported)
                {
                    s.StatusKey = "error";
                    if (supportState == SyncthingSupportState.Unsupported)
                    {
                        s.StatusTitle = "版本不受支持";
                        s.StatusSubtitle = "需要 " + SyncthingSupport.MinimumSupportedVersionText + "+ · 当前 " + s.SyncthingVersion;
                        s.StatusTooltip = "Syncthing " + s.SyncthingVersion + " 不受支持；" + SyncthingSupport.RequirementText + "。重新扫描、暂停/继续等操作已禁用。";
                    }
                    else
                    {
                        s.StatusTitle = "无法确认版本";
                        s.StatusSubtitle = "需要 " + SyncthingSupport.MinimumSupportedVersionText + " 或更高版本";
                        s.StatusTooltip = "无法从 Syncthing 读取版本信息；" + SyncthingSupport.RequirementText + "。重新扫描、暂停/继续等操作已禁用。";
                    }
                }
                bool staleConfig = Volatile.Read(ref _configGeneration) != gen;
                s.TrayTooltip = DisplayFormat.Shorten("Syncthing Dock " + s.StatusTitle, 62);
                _lastSnapshot = s;

                Action<DockSnapshot> h = SnapshotUpdated;
                if (h != null) h(s);
                // A config event arrived while this refresh was in flight; its caches were
                // not committed, so fetch them again for the next snapshot.
                if (staleConfig) RequestRefresh();
            }
            catch (Exception ex)
            {
                AppLog.Warn("刷新状态失败: " + ex.Message);
                throw;
            }
        }

        private static double ComputeProgress(DockFolder f)
        {
            if (f.GlobalBytes > 0)
                return Math.Max(0, Math.Min(100, (f.GlobalBytes - f.NeedBytes) * 100.0 / f.GlobalBytes));
            if (f.GlobalFiles > 0)
                return Math.Max(0, Math.Min(100, (f.GlobalFiles - f.NeedFiles) * 100.0 / f.GlobalFiles));
            return 100;
        }

        private static bool IsSharedWithRemote(FolderConfigInfo fc, string myDeviceId)
        {
            if (!fc.DevicesKnown) return true;
            foreach (string id in fc.DeviceIds)
            {
                if (!string.IsNullOrEmpty(id) &&
                    !string.Equals(id, myDeviceId ?? "", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Mirrors Syncthing's GUI folderStatus() logic: use the API state while a folder is
        /// active, and derive Out of Sync / Local Additions / Unshared when it is idle.
        /// </summary>
        private static string ResolveEffectiveFolderState(FolderConfigInfo fc, FolderStatusInfo fs, string myDeviceId)
        {
            if (fc.Paused) return "paused";
            if (fs == null) return "unknown";
            string st = (fs.State ?? "").Trim().ToLowerInvariant();
            if (st == "error" || st == "stopped") return "error";
            if (st == "paused") return "paused";
            if (st != "idle")
            {
                switch (st)
                {
                    case "scanning":
                    case "scan-waiting":
                    case "sync-preparing":
                    case "sync-waiting":
                    case "syncing":
                    case "cleaning":
                    case "clean-waiting":
                    case "unknown":
                        return st;
                    default:
                        return "unknown";
                }
            }
            if (fs.NeedTotalItems > 0) return "out-of-sync";
            if (fs.ReceiveOnlyTotalItems > 0) return "local-additions";
            if (!IsSharedWithRemote(fc, myDeviceId)) return "unshared";
            return "idle";
        }

        private string LookupFolderLabel(string folderId)
        {
            if (!string.IsNullOrEmpty(folderId) && _folderConfigs != null)
            {
                foreach (FolderConfigInfo f in _folderConfigs)
                    if (string.Equals(f.Id, folderId, StringComparison.OrdinalIgnoreCase))
                        return string.IsNullOrEmpty(f.Label) ? f.Id : f.Label;
            }
            return folderId ?? "";
        }

        private string ResolveDeviceName(string idOrShort)
        {
            if (string.IsNullOrEmpty(idOrShort)) return "远程设备";
            if (_deviceConfigs != null)
            {
                foreach (DeviceConfigInfo d in _deviceConfigs)
                {
                    if (d.Id.StartsWith(idOrShort, StringComparison.OrdinalIgnoreCase) ||
                        idOrShort.StartsWith(d.Id, StringComparison.OrdinalIgnoreCase))
                        return string.IsNullOrEmpty(d.Name) ? DisplayFormat.ShortId(d.Id) : d.Name;
                }
            }
            return idOrShort.Length > 7 ? idOrShort.Substring(0, 7) : idOrShort;
        }

        private static string MakeEventKey(SyncthingEvent e)
        {
            return e.Type + "|" + e.GlobalId.ToString(CultureInfo.InvariantCulture) + "|" + e.Time.UtcTicks.ToString(CultureInfo.InvariantCulture);
        }

        private void OnEventReceived(SyncthingEvent e)
        {
            if (e == null) return;
            try
            {
                switch (e.Type)
                {
                    case "LocalChangeDetected":
                    case "RemoteChangeDetected":
                        HandleDiskChange(e);
                        return; // the feed notifies the UI; the regular poll covers status
                    case "ItemFinished":
                        HandleItemFinished(e, e.IsReplay);
                        return;
                    case "FolderErrors":
                        HandleFolderErrors(e, e.IsReplay);
                        break;
                    case "Failure":
                        HandleFailure(e, e.IsReplay);
                        break;
                    case "ConfigSaved":
                    case "FolderPaused":
                    case "FolderResumed":
                        InvalidateConfigCache();
                        break;
                    case "DevicePaused":
                    case "DeviceResumed":
                        if (!e.IsReplay)
                        {
                            string pausedDevice = Json.GetStr(e.Data, "device", "");
                            SetDevicePauseSuppressed(pausedDevice, e.Type == "DevicePaused");
                        }
                        InvalidateConfigCache();
                        break;
                    case "DeviceConnected":
                    case "DeviceDisconnected":
                        HandleDeviceEvent(e, e.IsReplay);
                        break;
                    case "StateChanged":
                        HandleStateChanged(e, e.IsReplay);
                        break;
                    default:
                        return;
                }
                RequestRefresh();
            }
            catch (Exception ex)
            {
                AppLog.Error("处理事件失败: " + e.Type + " :: " + ex.Message);
            }
        }

        private void HandleDiskChange(SyncthingEvent e)
        {
            if (_feed == null) return;
            IDictionary<string, object> d = e.Data;
            string action = Json.GetStr(d, "action", "");
            string folderId = Json.GetStr(d, "folder", "");
            string folderLabel = Json.GetStr(d, "label", "");
            if (string.IsNullOrEmpty(folderLabel)) folderLabel = LookupFolderLabel(folderId);
            string path = Json.GetStr(d, "path", "");
            if (string.IsNullOrEmpty(path)) return;
            string shortDev = Json.GetStr(d, "modifiedBy", "");
            bool local = e.Type == "LocalChangeDetected";
            ActivityRecord r = new ActivityRecord();
            r.Key = MakeEventKey(e);
            r.At = e.Time.ToString("o");
            r.Kind = local ? "local" : "remote";
            r.Action = action;
            r.FolderId = folderId;
            r.FolderLabel = folderLabel;
            r.Path = path;
            r.DeviceName = local ? "本机" : ResolveDeviceName(shortDev);
            _feed.Add(r);
        }

        private void HandleItemFinished(SyncthingEvent e, bool isReplay)
        {
            if (_feed == null) return;
            string error = Json.GetStr(e.Data, "error", "");
            if (string.IsNullOrEmpty(error)) return;
            string folderId = Json.GetStr(e.Data, "folder", "");
            string label = LookupFolderLabel(folderId);
            string item = Json.GetStr(e.Data, "item", "");
            ActivityRecord r = new ActivityRecord();
            r.Key = MakeEventKey(e);
            r.At = e.Time.ToString("o");
            r.Kind = "error";
            r.Action = Json.GetStr(e.Data, "action", "error");
            r.FolderId = folderId;
            r.FolderLabel = label;
            r.Path = item;
            r.DeviceName = "本机";
            r.Error = error;
            _feed.Add(r);
            if (!isReplay)
                NotifyError("同步失败", "「" + label + "」" + DisplayFormat.Shorten(item, 48) + "：" + DisplayFormat.Shorten(error, 120), "item|" + item + "|" + error);
        }

        private void HandleFolderErrors(SyncthingEvent e, bool isReplay)
        {
            if (_feed == null) return;
            string folderId = Json.GetStr(e.Data, "folder", "");
            string label = LookupFolderLabel(folderId);
            object[] errs = Json.GetArr(e.Data, "errors");
            string firstText = null;
            if (errs.Length == 0)
            {
                string s = Json.GetStr(e.Data, "error", "");
                if (!string.IsNullOrEmpty(s)) firstText = s;
            }
            foreach (object o in errs)
            {
                IDictionary<string, object> ed = o as IDictionary<string, object>;
                if (ed == null) continue;
                string path = Json.GetStr(ed, "path", "");
                string error = Json.GetStr(ed, "error", "");
                ActivityRecord r = new ActivityRecord();
                r.Key = MakeEventKey(e) + "|" + path;
                r.At = e.Time.ToString("o");
                r.Kind = "error";
                r.Action = "error";
                r.FolderId = folderId;
                r.FolderLabel = label;
                r.Path = path;
                r.Error = error;
                _feed.Add(r);
                if (firstText == null) firstText = string.IsNullOrEmpty(path) ? error : path + "：" + error;
            }
            if (!isReplay && !string.IsNullOrEmpty(firstText))
                NotifyError("同步出错", "「" + label + "」" + DisplayFormat.Shorten(firstText, 140), "foldererrors|" + folderId);
        }

        private void HandleFailure(SyncthingEvent e, bool isReplay)
        {
            if (_feed == null) return;
            string error = Json.GetStr(e.Data, "error", "");
            if (string.IsNullOrEmpty(error)) error = e.DataText ?? "";
            if (string.IsNullOrEmpty(error)) error = "Syncthing 报告了一个错误";
            string folderId = Json.GetStr(e.Data, "folder", "");
            string label = string.IsNullOrEmpty(folderId) ? "Syncthing" : LookupFolderLabel(folderId);
            ActivityRecord r = new ActivityRecord();
            r.Key = MakeEventKey(e);
            r.At = e.Time.ToString("o");
            r.Kind = "error";
            r.Action = "error";
            r.FolderId = folderId;
            r.FolderLabel = label;
            r.Error = error;
            _feed.Add(r);
            if (!isReplay)
                NotifyError("Syncthing 报错", DisplayFormat.Shorten(error, 150), "failure|" + error);
        }

        private void HandleDeviceEvent(SyncthingEvent e, bool isReplay)
        {
            IDictionary<string, object> d = e.Data;
            string id = Json.GetStr(d, "id", "");
            string name = Json.GetStr(d, "deviceName", "");
            if (string.IsNullOrEmpty(name)) name = ResolveDeviceName(id);
            bool connected = e.Type == "DeviceConnected";
            // Device connect/disconnect events are not added to "最近同步"
            // (device state lives in the 设备 tab); keep the disconnect notification.

            if (connected)
            {
                if (!isReplay) SetDevicePauseSuppressed(id, false);
                return;
            }
            if (isReplay) return;
            if (IsDevicePausedInConfig(id) || IsDevicePauseSuppressed(id)) return;
            if (string.IsNullOrEmpty(id))
            {
                NotifyError("设备已断开", name + " 的连接已断开", "device-disconnected|" + id);
                return;
            }
            // A pause (for example from Syncthing's own Web UI) also produces a
            // DeviceDisconnected event. Verify the current state shortly after the event
            // so pausing a device is not reported as an unexpected disconnect.
            Task.Run(new Func<Task>(() => VerifyDeviceDisconnectedAsync(id, name)));
        }

        private async Task VerifyDeviceDisconnectedAsync(string deviceId, string name)
        {
            try { await Task.Delay(300).ConfigureAwait(false); }
            catch { return; }
            if (IsShuttingDown) return;

            bool paused = false;
            bool configKnown = false;
            try
            {
                List<DeviceConfigInfo> configs = await _client.GetDevicesAsync().ConfigureAwait(false);
                if (configs != null)
                {
                    configKnown = true;
                    foreach (DeviceConfigInfo d in configs)
                    {
                        if (string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase))
                        {
                            paused = d.Paused;
                            break;
                        }
                    }
                }
            }
            catch { }
            if (paused) return;
            if (IsDevicePauseSuppressed(deviceId) || IsDevicePausedInConfig(deviceId)) return;
            // API verification failed; do not turn an unverifiable event into a false alarm.
            if (!configKnown) return;

            bool connected = false;
            bool connectionsKnown = false;
            try
            {
                ConnectionsInfo conns = await _client.GetConnectionsAsync().ConfigureAwait(false);
                if (conns != null)
                {
                    connectionsKnown = true;
                    foreach (ConnectionInfo c in conns.Devices)
                    {
                        if (string.Equals(c.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
                        {
                            connected = c.Connected;
                            break;
                        }
                    }
                }
            }
            catch { }
            if (!connectionsKnown || connected || IsShuttingDown) return;
            try { NotifyError("设备已断开", name + " 的连接已断开", "device-disconnected|" + deviceId); }
            catch (Exception ex) { AppLog.Warn("设备断开通知失败: " + ex.Message); }
        }

        private void HandleStateChanged(SyncthingEvent e, bool isReplay)
        {
            if (isReplay) return;
            string from = Json.GetStr(e.Data, "from", "");
            string to = Json.GetStr(e.Data, "to", "");
            if (to == "idle" && from == "syncing" && Settings.NotifyOnSyncComplete)
            {
                string folderId = Json.GetStr(e.Data, "folder", "");
                Task.Run(new Func<Task>(() => NotifySyncCompleteIfUpToDateAsync(folderId)));
            }
        }

        private async Task NotifySyncCompleteIfUpToDateAsync(string folderId)
        {
            try
            {
                if (string.IsNullOrEmpty(folderId)) return;
                FolderStatusInfo st = await _client.GetFolderStatusAsync(folderId).ConfigureAwait(false);
                if (st == null) return;
                // A syncing -> idle transition is not enough: Syncthing is only truly Up to Date
                // when the state is idle and there are no pending/local-only items or failed pulls.
                if (!string.Equals((st.State ?? "").Trim(), "idle", StringComparison.OrdinalIgnoreCase)) return;
                if (st.NeedTotalItems > 0 || st.ReceiveOnlyTotalItems > 0 || st.Errors > 0 || st.PullErrors > 0) return;

                FolderConfigInfo cfg = null;
                List<FolderConfigInfo> configs = _folderConfigs;
                if (configs != null)
                {
                    foreach (FolderConfigInfo f in configs)
                    {
                        if (string.Equals(f.Id, folderId, StringComparison.OrdinalIgnoreCase)) { cfg = f; break; }
                    }
                }
                if (cfg != null)
                {
                    if (cfg.Paused) return;
                    DockSnapshot snap = _lastSnapshot;
                    string myId = snap == null ? "" : (snap.MyDeviceId ?? "");
                    if (!IsSharedWithRemote(cfg, myId)) return;
                }

                if (IsShuttingDown || Settings == null || !Settings.NotifyOnSyncComplete) return;
                string label = LookupFolderLabel(folderId);
                RaiseNotification("同步完成", "「" + label + "」已完成同步", false, "synccomplete|" + folderId);
            }
            catch (Exception ex) { AppLog.Warn("检查同步完成状态失败: " + ex.Message); }
        }

        private void NotifyError(string title, string text, string dedupeKey)
        {
            if (!Settings.NotifyOnError) return;
            RaiseNotification(title, text, true, dedupeKey);
        }

        public void RaiseNotification(string title, string text, bool isError)
        {
            RaiseNotification(title, text, isError, null);
        }

        private void RaiseNotification(string title, string text, bool isError, string dedupeKey)
        {
            DateTime now = DateTime.UtcNow;
            lock (_notifyGate)
            {
                DateTime seen;
                // Throttle first: a notification dropped by the 1.5s global throttle must
                // not consume its 30s dedupe slot.
                if ((now - _lastNotifyAt).TotalSeconds < 1.5) return;
                if (dedupeKey != null && _notifySeen.TryGetValue(dedupeKey, out seen) && (now - seen).TotalSeconds < 30) return;
                if (dedupeKey != null) _notifySeen[dedupeKey] = now;
                _lastNotifyAt = now;
                if (_notifySeen.Count > 200) _notifySeen.Clear();
            }
            Action<NotificationMessage> h = NotificationRequested;
            if (h != null) h(new NotificationMessage { Title = title, Text = text, IsError = isError });
        }

        // ---------- actions ----------

        /// <summary>
        /// Start Syncthing. allowPathLaunch is false for the automatic login start so a
        /// PATH-only executable is never silently launched at login; manual Start keeps PATH.
        /// </summary>
        public async Task<string> StartSyncthingAsync(bool allowPathLaunch = true)
        {
            await _startGate.WaitAsync().ConfigureAwait(false);
            string result = null;
            try { result = await StartSyncthingCoreAsync(allowPathLaunch).ConfigureAwait(false); }
            finally { _startGate.Release(); }
            // Refresh after releasing the start gate so shutdown never waits on an
            // extra status round-trip once the start attempt has finished. A failed
            // attempt returns immediately; the regular refresh loop picks up the
            // resulting state without extending the 20-second start wait.
            if (!IsShuttingDown && result == null)
            {
                try { await RefreshOnceAsync().ConfigureAwait(false); } catch { }
            }
            return result;
        }

        private async Task<string> StartSyncthingCoreAsync(bool allowPathLaunch)
        {
            string result = null;
            bool processDied = false;
            try
            {
                using (CancellationTokenSource deadline = new CancellationTokenSource(TimeSpan.FromSeconds(StartupApiWaitSeconds)))
                using (CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(_shutdownCts.Token, deadline.Token))
                {
                    CancellationToken ct = linked.Token;
                    Stopwatch sw = Stopwatch.StartNew();

                    if (IsShuttingDown) return "正在退出，已取消启动 Syncthing";

                    SyncthingStatusInfo st = null;
                    try { st = await _client.GetStatusAsync(ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { }
                    catch { }

                    if (st == null && !ct.IsCancellationRequested)
                    {
                        if (IsShuttingDown) return "正在退出，已取消启动 Syncthing";
                        if (!_processManager.IsRunning())
                        {
                            string launchError = null;
                            lock (_lifecycleGate)
                            {
                                if (IsShuttingDown)
                                {
                                    launchError = "正在退出，已取消启动 Syncthing";
                                }
                                else if (!allowPathLaunch && IsPathOnlyExecutable())
                                {
                                    launchError = "未自动启动 Syncthing：当前仅在 PATH 中找到可执行文件。请在设置中确认可执行文件路径，或手动点击「启动 Syncthing」。";
                                }
                                else if (string.IsNullOrEmpty(_processManager.ExePath))
                                {
                                    launchError = "未找到 Syncthing 可执行文件。请安装 Syncthing，或在设置中选择 syncthing.exe 的路径。";
                                }
                                else
                                {
                                    try { _processManager.Start(); }
                                    catch (Exception ex)
                                    {
                                        AppLog.Error("启动 Syncthing 失败", ex);
                                        launchError = "启动 Syncthing 失败：" + ex.Message;
                                    }
                                }
                            }
                            if (launchError != null) return launchError;
                        }

                        int attempts = 0;
                        while (!ct.IsCancellationRequested)
                        {
                            if (IsShuttingDown) break;
                            try { st = await _client.GetStatusAsync(ct).ConfigureAwait(false); }
                            catch (OperationCanceledException) { break; }
                            catch { st = null; }
                            if (st != null) break;

                            attempts++;
                            if (attempts > 6 && !_processManager.IsRunning())
                            {
                                processDied = true;
                                break;
                            }

                            long remaining = StartupApiWaitSeconds * 1000L - sw.ElapsedMilliseconds;
                            if (remaining <= 0) break;
                            try { await Task.Delay((int)Math.Min(400L, remaining), ct).ConfigureAwait(false); }
                            catch (OperationCanceledException) { break; }
                        }
                    }

                    if (st == null)
                    {
                        if (IsShuttingDown) result = "正在退出，已取消启动 Syncthing";
                        else if (processDied) result = "Syncthing 启动失败：进程未能保持运行。请检查 Syncthing 程序路径、配置和日志。";
                        else result = "Syncthing 启动超时：本地 API 在 " + StartupApiWaitSeconds.ToString(CultureInfo.InvariantCulture) + " 秒内未就绪。请检查 Syncthing 程序路径、Web UI/API 地址、配置文件与 API Key。";
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("启动 Syncthing 失败", ex);
                result = IsShuttingDown ? "正在退出，已取消启动 Syncthing" : "启动 Syncthing 失败：" + ex.Message;
            }
            return result;
        }

        public async Task<string> StopSyncthingAsync()
        {
            await _startGate.WaitAsync().ConfigureAwait(false);
            try { return await StopSyncthingCoreAsync().ConfigureAwait(false); }
            finally { _startGate.Release(); }
        }

        private async Task<string> StopSyncthingCoreAsync()
        {
            try
            {
                try { await _client.ShutdownAsync().ConfigureAwait(false); }
                catch (Exception ex) { AppLog.Info("shutdown API 未成功（可能已停止）: " + ex.Message); }
                bool exited = await _processManager.WaitForExitAsync(15000).ConfigureAwait(false);
                if (!exited)
                {
                    _processManager.KillConfigured();
                    exited = await _processManager.WaitForExitAsync(5000).ConfigureAwait(false);
                }
                await RefreshOnceAsync().ConfigureAwait(false);
                if (!exited)
                {
                    AppLog.Warn("停止 Syncthing 超时：进程仍在运行（强制结束也未成功）");
                    return "停止 Syncthing 超时：进程仍在运行（强制结束也未成功）。";
                }
                return null;
            }
            catch (Exception ex)
            {
                AppLog.Error("停止 Syncthing 失败", ex);
                return "停止 Syncthing 失败：" + ex.Message;
            }
        }

        private string VersionSupportError()
        {
            SyncthingSupportState state = SyncthingSupport.Evaluate(_versionCache);
            if (state == SyncthingSupportState.Supported) return null;
            if (state == SyncthingSupportState.Unsupported)
                return "Syncthing " + _versionCache + " 不受支持；" + SyncthingSupport.RequirementText + "。";
            return "尚未确认 Syncthing 版本；" + SyncthingSupport.RequirementText + "。";
        }

        public async Task<string> SetFolderPausedAsync(string folderId, bool paused)
        {
            string versionError = VersionSupportError();
            if (versionError != null) return versionError;
            try
            {
                await _client.SetFolderPausedAsync(folderId, paused).ConfigureAwait(false);
                InvalidateConfigCache();
                await Task.Delay(250).ConfigureAwait(false);
                await RefreshOnceAsync().ConfigureAwait(false);
                return null;
            }
            catch (Exception ex)
            {
                AppLog.Warn("切换文件夹暂停状态失败: " + ex.Message);
                InvalidateConfigCache();
                RequestRefresh();
                return (paused ? "暂停" : "继续") + "同步失败：" + SyncthingDiagnostics.DescribeApiFailure(ex);
            }
        }

        /// <summary>
        /// Pause/resume one remote device. Device disconnect events triggered by our own
        /// pause action must not surface as "设备已断开" notifications.
        /// </summary>
        public async Task<string> SetDevicePausedAsync(string deviceId, bool paused)
        {
            string versionError = VersionSupportError();
            if (versionError != null) return versionError;
            if (string.IsNullOrEmpty(deviceId)) return "找不到要操作的设备";
            bool suppressed = false;
            try
            {
                if (paused)
                {
                    SetDevicePauseSuppressed(deviceId, true);
                    suppressed = true;
                }
                await _client.SetDevicePausedAsync(deviceId, paused).ConfigureAwait(false);
                InvalidateConfigCache();
                await Task.Delay(250).ConfigureAwait(false);
                await RefreshOnceAsync().ConfigureAwait(false);
                if (!paused) SetDevicePauseSuppressed(deviceId, false);
                return null;
            }
            catch (Exception ex)
            {
                if (suppressed) SetDevicePauseSuppressed(deviceId, false);
                AppLog.Warn("切换设备暂停状态失败: " + ex.Message);
                InvalidateConfigCache();
                RequestRefresh();
                return (paused ? "暂停" : "继续") + "设备失败：" + SyncthingDiagnostics.DescribeApiFailure(ex);
            }
        }

        private bool IsDevicePausedInConfig(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId) || _deviceConfigs == null) return false;
            foreach (DeviceConfigInfo d in _deviceConfigs)
            {
                if (!d.Paused || string.IsNullOrEmpty(d.Id)) continue;
                if (string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase) ||
                    d.Id.StartsWith(deviceId, StringComparison.OrdinalIgnoreCase) ||
                    deviceId.StartsWith(d.Id, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private void SetDevicePauseSuppressed(string deviceId, bool suppressed)
        {
            if (string.IsNullOrEmpty(deviceId)) return;
            lock (_devicePauseGate)
            {
                if (suppressed) _devicePauseSuppress.Add(deviceId);
                else _devicePauseSuppress.Remove(deviceId);
            }
        }

        private bool IsDevicePauseSuppressed(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId)) return false;
            lock (_devicePauseGate)
            {
                if (_devicePauseSuppress.Contains(deviceId)) return true;
                foreach (string id in _devicePauseSuppress)
                {
                    if (id.StartsWith(deviceId, StringComparison.OrdinalIgnoreCase) ||
                        deviceId.StartsWith(id, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                return false;
            }
        }

        public async Task<string> PauseAllAsync(bool paused)
        {
            string versionError = VersionSupportError();
            if (versionError != null) return versionError;
            bool changedAny = false;
            try
            {
                List<FolderConfigInfo> folders = null;
                try { folders = await _client.GetFoldersAsync().ConfigureAwait(false); }
                catch (Exception ex)
                {
                    AppLog.Warn("读取 Syncthing 文件夹列表失败: " + ex.Message);
                    return "读取文件夹列表失败：" + SyncthingDiagnostics.DescribeApiFailure(ex);
                }
                if (folders == null) return "读取文件夹列表失败：未返回数据";
                if (folders.Count == 0) return "没有可操作的文件夹";
                foreach (FolderConfigInfo f in folders)
                {
                    await _client.SetFolderPausedAsync(f.Id, paused).ConfigureAwait(false);
                    changedAny = true;
                }
                InvalidateConfigCache();
                await Task.Delay(350).ConfigureAwait(false);
                await RefreshOnceAsync().ConfigureAwait(false);
                return null;
            }
            catch (Exception ex)
            {
                if (changedAny)
                {
                    InvalidateConfigCache();
                    RequestRefresh();
                }
                AppLog.Warn("批量切换暂停状态失败: " + ex.Message);
                return (paused ? "全部暂停" : "全部继续") + "失败：" + SyncthingDiagnostics.DescribeApiFailure(ex);
            }
        }

        public Task<string> RescanAllAsync()
        {
            return RescanAsync("", null);
        }

        public Task<string> RescanFolderAsync(string folderId)
        {
            return RescanAsync(folderId, LookupFolderLabel(folderId));
        }

        private async Task<string> RescanAsync(string folderId, string label)
        {
            string versionError = VersionSupportError();
            if (versionError != null) return versionError;
            try
            {
                await _client.ScanAsync(folderId).ConfigureAwait(false);
                await Task.Delay(350).ConfigureAwait(false);
                await RefreshOnceAsync().ConfigureAwait(false);
                return null;
            }
            catch (Exception ex)
            {
                AppLog.Warn("重新扫描失败: " + ex.Message);
                string what = string.IsNullOrEmpty(folderId) ? "全部重新扫描" : "重新扫描「" + (label ?? folderId) + "」";
                return what + "失败：" + SyncthingDiagnostics.DescribeApiFailure(ex);
            }
        }

        public void OpenWebUi()
        {
            try
            {
                string target = SyncthingClient.NormalizeBaseUrl(Settings.WebUiUrl);
                using (Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true })) { }
            }
            catch (Exception ex)
            {
                AppLog.Warn("打开 Syncthing 网页失败: " + ex.Message);
                RaiseNotification("无法打开网页", ex.Message, true);
            }
        }

        public void OpenAppConfigFolder()
        {
            try { using (Process.Start(new ProcessStartInfo { FileName = AppPaths.DataDir, UseShellExecute = true })) { } }
            catch (Exception ex) { AppLog.Warn("打开配置目录失败: " + ex.Message); }
        }

        /// <summary>Persist the main panel size chosen by dragging its edges/corners.</summary>
        public void SaveWindowSize(int width, int height)
        {
            if (Settings == null || width <= 0 || height <= 0) return;
            if (Settings.WindowWidth == width && Settings.WindowHeight == height) return;
            Settings.WindowWidth = width;
            Settings.WindowHeight = height;
            try { _settingsService.Save(Settings); }
            catch (Exception ex) { AppLog.Warn("保存窗口大小失败: " + ex.Message); }
        }

        /// <summary>Apply a new settings object (from the settings window). Throws on failure.</summary>
        public void UpdateSettings(AppSettings next)
        {
            SettingsService.Normalize(next);

            bool oldLaunch = Settings.LaunchAtLogin;
            bool newLaunch = next.LaunchAtLogin;

            // Apply the Run value first; if persisting settings then fails, roll it back
            // and leave the in-memory Settings/client untouched. Test instances never
            // touch the real HKCU Run entry.
            if (!AppPaths.IsTestMode)
            {
                try
                {
                    SetLaunchAtLogin(newLaunch);
                }
                catch (Exception ex)
                {
                    AppLog.Error("应用开机自启设置失败", ex);
                    throw new InvalidOperationException("设置开机自启失败：" + ex.Message, ex);
                }
            }
            try
            {
                _settingsService.Save(next);
            }
            catch (Exception ex)
            {
                if (!AppPaths.IsTestMode)
                {
                    try
                    {
                        SetLaunchAtLogin(oldLaunch);
                    }
                    catch { }
                }
                throw new InvalidOperationException("写入 settings.json 失败：" + ex.Message, ex);
            }

            // Only an API endpoint or API-key-source change starts a new API session.
            // Saving unrelated settings must keep paused-folder statistics and rate data.
            bool endpointChanged =
                !string.Equals(SyncthingClient.NormalizeBaseUrl(Settings.WebUiUrl), SyncthingClient.NormalizeBaseUrl(next.WebUiUrl), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals((Settings.SyncthingConfigPath ?? "").Trim(), (next.SyncthingConfigPath ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
            Settings = next;
            if (endpointChanged)
            {
                _client.UpdateSettings(next.WebUiUrl, next.SyncthingConfigPath);
                // Do not mutate refresh-owned caches from the UI thread. The next refresh
                // (inside the refresh gate) applies this reset and reloads everything.
                Interlocked.Exchange(ref _sessionReset, 1);
                InvalidateConfigCache();
            }
            RequestRefresh();
        }

        private void SetLaunchAtLogin(bool enabled)
        {
            if (enabled) _startup.RegisterApp(AppPaths.ExecutablePath);
            else _startup.UnregisterApp();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            BeginShutdown();
            try { if (_loopCts != null) _loopCts.Cancel(); } catch { }
            try { _events.Dispose(); } catch { }
            try { _client.Dispose(); } catch { }
        }
    }
}
