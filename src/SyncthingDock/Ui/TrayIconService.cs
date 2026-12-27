using System;
using System.Windows.Threading;
using SyncthingDock.Models;

namespace SyncthingDock.Ui
{
    public class TrayIconService : IDisposable
    {
        private readonly System.Windows.Forms.NotifyIcon _icon;
        private readonly DispatcherTimer _animTimer;
        private readonly Action _togglePanel;
        private readonly Action _showPanel;
        private readonly Action _openSettings;
        private readonly Action _exitApp;
        private TrayMenuWindow _menuWindow;
        private string _stateKey = "stopped";
        private string _lastTooltip = "Syncthing Dock";
        private int _frame;
        private bool _disposed;

        public TrayIconService(Action togglePanel, Action showPanel, Action openSettings, Action exitApp)
        {
            _togglePanel = togglePanel;
            _showPanel = showPanel;
            _openSettings = openSettings;
            _exitApp = exitApp;

            _icon = new System.Windows.Forms.NotifyIcon();
            _icon.Icon = StateIconFactory.GetTrayIcon(_stateKey, 0);
            _icon.Text = "Syncthing Dock";
            _icon.MouseClick += OnMouseClick;
            _icon.Visible = true;

            _animTimer = new DispatcherTimer();
            _animTimer.Interval = TimeSpan.FromMilliseconds(40);
            _animTimer.Tick += delegate { AdvanceFrame(); };
        }

        private void OnMouseClick(object sender, System.Windows.Forms.MouseEventArgs e)
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left)
            {
                Action h = _togglePanel;
                if (h != null) h();
            }
            else if (e.Button == System.Windows.Forms.MouseButtons.Right)
            {
                ShowTrayMenu();
            }
        }

        private void ShowTrayMenu()
        {
            if (_disposed) return;
            if (_menuWindow != null)
            {
                try { _menuWindow.Close(); } catch { }
                _menuWindow = null;
                return;
            }

            TrayMenuWindow w = new TrayMenuWindow(_showPanel, _openSettings, _exitApp);
            _menuWindow = w;
            w.Closed += delegate { if (ReferenceEquals(_menuWindow, w)) _menuWindow = null; };
            w.ShowAtTray();
        }

        private void SetIconState(string statusKey)
        {
            string key = StateIconFactory.NormalizeState(statusKey);
            bool animated = StateIconFactory.IsAnimated(key);
            if (key == _stateKey)
            {
                if (animated && !_animTimer.IsEnabled) _animTimer.Start();
                else if (!animated && _animTimer.IsEnabled) _animTimer.Stop();
                return;
            }
            _stateKey = key;
            _frame = 0;
            _icon.Icon = StateIconFactory.GetTrayIcon(key, 0);
            if (animated) _animTimer.Start();
            else _animTimer.Stop();
        }

        private void AdvanceFrame()
        {
            if (_disposed) return;
            _frame = (_frame + 1) % StateIconFactory.GetTrayFrameCount(_stateKey);
            _icon.Icon = StateIconFactory.GetTrayIcon(_stateKey, _frame);
        }

        public void UpdateSnapshot(DockSnapshot s)
        {
            try
            {
                string t = string.IsNullOrEmpty(s.TrayTooltip) ? "Syncthing Dock" : s.TrayTooltip;
                if (t.Length > 63) t = t.Substring(0, 62) + "…";
                // Setting NotifyIcon.Text issues a shell update; only do it when the
                // tooltip actually changed (it usually doesn't on each poll).
                if (t != _lastTooltip)
                {
                    _icon.Text = t;
                    _lastTooltip = t;
                }
            }
            catch { }
            SetIconState(s.StatusKey);
        }

        public void ShowBalloon(string title, string text, bool isError)
        {
            try
            {
                if (string.IsNullOrEmpty(text)) text = title;
                if (text.Length > 240) text = text.Substring(0, 239) + "…";
                _icon.ShowBalloonTip(4500, title, text, isError ? System.Windows.Forms.ToolTipIcon.Warning : System.Windows.Forms.ToolTipIcon.Info);
            }
            catch { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _animTimer.Stop(); } catch { }
            try
            {
                TrayMenuWindow w = _menuWindow;
                _menuWindow = null;
                if (w != null) w.Close();
            }
            catch { }
            try
            {
                _icon.Visible = false;
                _icon.Dispose();
            }
            catch { }
        }
    }
}
