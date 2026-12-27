using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using SyncthingDock.Models;
using SyncthingDock.Services;
using SyncthingDock.Ui;

namespace SyncthingDock
{
    public partial class SettingsWindow : Window
    {
        private readonly DockController _controller;

        public SettingsWindow(DockController controller)
        {
            InitializeComponent();
            try
            {
                double waW = SystemParameters.WorkArea.Width;
                double waH = SystemParameters.WorkArea.Height;
                if (waW > 0) MaxWidth = Math.Max(MinWidth, waW - 16);
                if (waH > 0) MaxHeight = Math.Max(MinHeight, waH - 16);
            }
            catch { }
            _controller = controller;
            SupportedSyncthingText.Text = SyncthingSupport.MinimumSupportedVersionText + " 及以上";
            UpdateWindowSizeText();
            Loaded += OnLoaded;
            SourceInitialized += delegate { ApplyTitleBarTheme(); };
            ThemeManager.ThemeChanged += OnThemeChanged;
            Closed += delegate { ThemeManager.ThemeChanged -= OnThemeChanged; };
        }

        private void OnThemeChanged()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(ApplyTitleBarTheme));
                return;
            }
            ApplyTitleBarTheme();
        }

        private void ApplyTitleBarTheme()
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;
                int dark = ThemeManager.IsDark ? 1 : 0;
                NativeMethods.DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
                int corner = 2;
                NativeMethods.DwmSetWindowAttribute(hwnd, 33, ref corner, sizeof(int));
            }
            catch { }
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            AppSettings s = _controller.Settings;
            ToggleLaunch.IsChecked = s.LaunchAtLogin;
            ToggleStartSyncthing.IsChecked = s.StartSyncthingOnLaunch;
            ToggleStopOnExit.IsChecked = s.StopSyncthingOnExit;
            ToggleNotifyError.IsChecked = s.NotifyOnError;
            ToggleNotifyComplete.IsChecked = s.NotifyOnSyncComplete;
            ExePathBox.Text = s.SyncthingExePath;
            ConfigPathBox.Text = s.SyncthingConfigPath;
            WebUrlBox.Text = s.WebUiUrl;
            AutoFillExePathIfMissing();
            UpdateWindowSizeText();

            try
            {
                System.Diagnostics.FileVersionInfo fv = System.Diagnostics.FileVersionInfo.GetVersionInfo(
                    System.Reflection.Assembly.GetExecutingAssembly().Location);
                string ver = string.IsNullOrEmpty(fv.ProductVersion) ? ("v" + fv.FileVersion) : fv.ProductVersion;
                VersionText.Text = "Syncthing Dock " + ver;
            }
            catch { }
            await UpdateApiStatusAsync();
        }

        private void AutoFillExePathIfMissing()
        {
            try
            {
                if (File.Exists(ExePathBox.Text)) return;
                SyncthingPathResolution detected = SyncthingLocator.Resolve(ExePathBox.Text);
                if (detected.Found) ExePathBox.Text = detected.Path;
            }
            catch { }
        }

        private void UpdateWindowSizeText()
        {
            if (_controller == null || _controller.Settings == null) return;
            WindowSizeText.Text = "宽 " + _controller.Settings.WindowWidth + " DIP，高 " + _controller.Settings.WindowHeight + " DIP";
        }

        private async Task UpdateApiStatusAsync()
        {
            // The controller does not expose its latest snapshot publicly; check the API directly on load.
            ApiStatusText.ToolTip = null;
            try
            {
                using (SyncthingClient c = new SyncthingClient(_controller.Settings.WebUiUrl, _controller.Settings.SyncthingConfigPath))
                {
                    SyncthingStatusInfo st = await c.GetStatusAsync();
                    SyncthingVersionInfo v = null;
                    try { v = await c.GetVersionAsync(); } catch { }
                    string version = v == null ? "" : (v.Version ?? "");
                    SyncthingSupportState support = SyncthingSupport.Evaluate(version);
                    if (support == SyncthingSupportState.Supported)
                    {
                        ApiDot.Fill = ThemeManager.GetBrush("Brush.Success");
                        string status = "已连接";
                        if (!string.IsNullOrEmpty(version)) status += "，Syncthing " + version;
                        if (!string.IsNullOrEmpty(st.MyId)) status += "，实例标识 " + DisplayFormat.ShortId(st.MyId);
                        ApiStatusText.Text = status;
                    }
                    else
                    {
                        ApiDot.Fill = ThemeManager.GetBrush("Brush.Warning");
                        string compactRequirement = "需要 " + SyncthingSupport.MinimumSupportedVersionText + "+";
                        if (!string.IsNullOrEmpty(version))
                            ApiStatusText.Text = "已连接，Syncthing " + version + "（" + compactRequirement + "）";
                        else
                            ApiStatusText.Text = "已连接，但无法确认版本（" + compactRequirement + "）";
                        ApiStatusText.ToolTip = SyncthingSupport.RequirementText + "。重新扫描、暂停/继续等操作已禁用。";
                    }
                }
                return;
            }
            catch (Exception ex)
            {
                string reason = SyncthingDiagnostics.DescribeApiFailure(ex);
                ApiDot.Fill = ThemeManager.GetBrush("Brush.Neutral");
                ApiStatusText.Text = "连接失败：" + reason;
                ApiStatusText.ToolTip = "请确认 Syncthing 正在运行，并检查设置中的 Web UI/API 地址、配置文件路径与 API Key。";
                return;
            }
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog();
            dlg.Title = "选择 syncthing.exe";
            dlg.Filter = "Syncthing 可执行文件 (syncthing.exe)|syncthing.exe|所有文件 (*.*)|*.*";
            try
            {
                string current = ExePathBox.Text;
                if (!string.IsNullOrEmpty(current))
                {
                    string dir = Path.GetDirectoryName(current);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dlg.InitialDirectory = dir;
                }
            }
            catch { }
            if (dlg.ShowDialog(this) == true) ExePathBox.Text = dlg.FileName;
        }

        private void BrowseConfig_Click(object sender, RoutedEventArgs e)
        {
            Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog();
            dlg.Title = "选择 Syncthing 配置文件";
            dlg.Filter = "Syncthing 配置文件 (config.xml)|config.xml|XML 文件 (*.xml)|*.xml|所有文件 (*.*)|*.*";
            try
            {
                string current = ConfigPathBox.Text;
                if (!string.IsNullOrEmpty(current))
                {
                    string dir = Path.GetDirectoryName(current);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dlg.InitialDirectory = dir;
                }
            }
            catch { }
            if (dlg.ShowDialog(this) == true) ConfigPathBox.Text = dlg.FileName;
        }

        private void OpenSyncthingConfigDir_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string dir = Path.GetDirectoryName(ConfigPathBox.Text);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    using (Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true })) { }
                }
            }
            catch (Exception ex) { FooterHint.Text = "打开失败：" + ex.Message; }
        }

        private void OpenAppConfigDir_Click(object sender, RoutedEventArgs e)
        {
            _controller.OpenAppConfigFolder();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            string exe = (ExePathBox.Text ?? "").Trim();
            if (exe.Length == 0) exe = SyncthingLocator.DefaultExePath;
            if (exe.Length == 0 || !File.Exists(exe))
            {
                string missing = exe.Length == 0
                    ? "当前未填写 Syncthing 可执行文件路径。"
                    : "找不到 Syncthing 可执行文件，请检查路径：\n" + exe;
                MessageBoxResult choice = MessageBox.Show(this,
                    missing + "\n\n仍要保存吗？\n保存后仍可通过 API 连接已运行或远程的 Syncthing，但无法自动启动或强制结束 Syncthing 进程。",
                    "Syncthing 可执行文件", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (choice != MessageBoxResult.Yes)
                {
                    ExePathBox.Focus();
                    return;
                }
            }
            string cfg = (ConfigPathBox.Text ?? "").Trim();
            if (cfg.Length == 0)
            {
                MessageBox.Show(this, "请填写 Syncthing 配置文件路径。", "设置", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string url = (WebUrlBox.Text ?? "").Trim();
            if (url.Length == 0)
            {
                MessageBox.Show(this, "请填写 Syncthing 网页 / API 地址。", "设置", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string normalizedUrl;
            string urlError;
            if (!TryNormalizeWebUiUrl(url, out normalizedUrl, out urlError))
            {
                MessageBox.Show(this, urlError, "设置", MessageBoxButton.OK, MessageBoxImage.Warning);
                WebUrlBox.Focus();
                return;
            }
            url = normalizedUrl;

            AppSettings next = new AppSettings();
            next.LaunchAtLogin = ToggleLaunch.IsChecked == true;
            next.StartSyncthingOnLaunch = ToggleStartSyncthing.IsChecked == true;
            next.StopSyncthingOnExit = ToggleStopOnExit.IsChecked == true;
            next.NotifyOnError = ToggleNotifyError.IsChecked == true;
            next.NotifyOnSyncComplete = ToggleNotifyComplete.IsChecked == true;
            next.SyncthingExePath = exe;
            next.SyncthingConfigPath = cfg;
            next.WebUiUrl = url;
            next.Theme = _controller.Settings.Theme;
            next.WindowWidth = _controller.Settings.WindowWidth;
            next.WindowHeight = _controller.Settings.WindowHeight;

            try
            {
                if (next.LaunchAtLogin != _controller.Settings.LaunchAtLogin && next.LaunchAtLogin)
                {
                    MessageBoxResult r = MessageBox.Show(this,
                        BuildStartupConfirmationText(next.StartSyncthingOnLaunch),
                        "开机自启", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
                    if (r != MessageBoxResult.Yes) return;
                }
                _controller.UpdateSettings(next);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "保存设置失败：\n" + ex.Message, "设置", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            try { ThemeManager.Apply(next.Theme); } catch { }
            Close();
        }

        private static string BuildStartupConfirmationText(bool startSyncthingOnLaunch)
        {
            string autoStartLine = startSyncthingOnLaunch
                ? "• Syncthing 若未运行会自动拉起，已在运行则不会重复启动"
                : "• 不会自动启动 Syncthing";
            return "启用后将添加 Syncthing Dock 的开机自启项：\n\n" +
                   "• 只在当前用户下登记 Syncthing Dock 的自启项\n" +
                   "• 开机后本软件会隐藏启动\n" +
                   autoStartLine + "\n\n" +
                   "确定继续吗？";
        }

        private static bool TryNormalizeWebUiUrl(string input, out string normalized, out string error)
        {
            normalized = "";
            error = "Syncthing 网页 / API 地址必须是 http:// 或 https:// 开头的完整地址，只能包含协议、主机和端口，不能带路径、查询、片段或用户名密码，例如 http://127.0.0.1:8384。";
            string url = (input ?? "").Trim();
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                string.IsNullOrEmpty(uri.Host) ||
                !string.IsNullOrEmpty(uri.UserInfo) ||
                uri.AbsolutePath != "/" ||
                !string.IsNullOrEmpty(uri.Query) ||
                !string.IsNullOrEmpty(uri.Fragment))
                return false;
            normalized = SyncthingClient.NormalizeBaseUrl(url);
            return true;
        }
    }

    internal static class NativeMethods
    {
        [System.Runtime.InteropServices.DllImport("dwmapi.dll", PreserveSig = true)]
        internal static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    }
}
