using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace SyncthingDock.Ui
{
    /// <summary>
    /// Borderless, themed tray menu window.
    /// A real activated window is used (instead of a ContextMenu) so that clicking
    /// anywhere outside reliably deactivates/closes it, and so we can anchor it
    /// above the tray icon ourselves.
    /// </summary>
    public class TrayMenuWindow : Window
    {
        private readonly Border _card;

        public TrayMenuWindow(Action openPanel, Action openSettings, Action exitApp)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            SizeToContent = SizeToContent.WidthAndHeight;
            Title = "Syncthing Dock 菜单";
            Opacity = 0;

            Border outer = new Border();
            outer.Margin = new Thickness(12);
            outer.Background = Brushes.Transparent;

            _card = new Border();
            _card.MinWidth = 210;
            _card.CornerRadius = new CornerRadius(12);
            _card.BorderThickness = new Thickness(1);
            _card.Padding = new Thickness(4);
            _card.Focusable = true;
            _card.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
            _card.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
            DropShadowEffect shadow = new DropShadowEffect();
            shadow.Color = Colors.Black;
            shadow.BlurRadius = 24;
            shadow.ShadowDepth = 3;
            shadow.Direction = 270;
            shadow.Opacity = 0.28;
            _card.Effect = shadow;

            StackPanel stack = new StackPanel();
            _card.Child = stack;
            outer.Child = _card;
            Content = outer;

            AddItem(stack, "Icon.AppWindow", "打开", openPanel);
            AddSeparator(stack);
            AddItem(stack, "Icon.GearSix", "设置", openSettings);
            AddItem(stack, "Icon.SignOut", "退出", exitApp);

            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    Close();
                }
            };
            Deactivated += delegate(object sender, EventArgs e) { try { Close(); } catch { } };
            Loaded += delegate { try { _card.Focus(); } catch { } };
        }

        public void ShowAtTray()
        {
            Show();
            UpdateLayout();
            PositionNearTray();
            Opacity = 1;
            Activate();
        }

        private void PositionNearTray()
        {
            try
            {
                Rect wa = SystemParameters.WorkArea; // device-independent pixels
                double dpiX = 1, dpiY = 1;
                try
                {
                    DpiScale dpi = VisualTreeHelper.GetDpi(this);
                    if (dpi.DpiScaleX > 0) dpiX = dpi.DpiScaleX;
                    if (dpi.DpiScaleY > 0) dpiY = dpi.DpiScaleY;
                }
                catch { }

                System.Drawing.Point p = System.Windows.Forms.Cursor.Position; // physical pixels
                double cx = p.X / dpiX;
                double cy = p.Y / dpiY;
                double w = ActualWidth;
                double h = ActualHeight;

                // Anchor to the right edge near the pointer/tray icon: the menu grows
                // to the left, like a native tray menu, instead of starting at the
                // pointer and extending off to the right.
                double right = Math.Min(cx + 22, wa.Right + 2);
                double left = Math.Max(wa.Left + 2, right - w);

                // Normally the taskbar is at the bottom: open right above it. If
                // there is no room above (taskbar at the top), open below the cursor.
                double bottom = Math.Min(cy + 8, wa.Bottom + 2);
                double top = bottom - h;
                if (top < wa.Top + 2) top = Math.Min(cy + 16, wa.Bottom - h - 2);

                Left = left;
                Top = top;
            }
            catch { }
        }

        private void AddItem(StackPanel host, string iconKey, string text, Action action)
        {
            Button b = new Button();
            Style st = Application.Current.TryFindResource("TrayMenuButton") as Style;
            if (st != null) b.Style = st;

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            IconElement icon = new IconElement();
            icon.Width = 12.5;
            icon.Height = 12.5;
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            icon.VerticalAlignment = VerticalAlignment.Center;
            icon.Icon = Application.Current.TryFindResource(iconKey) as Geometry;
            icon.SetResourceReference(IconElement.FillProperty, "Brush.TextSecondary");

            TextBlock label = new TextBlock();
            label.Text = text;
            label.FontSize = 12.5;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
            Grid.SetColumn(label, 1);

            g.Children.Add(icon);
            g.Children.Add(label);
            b.Content = g;
            b.Click += delegate
            {
                try { Close(); } catch { }
                if (action != null) action();
            };
            host.Children.Add(b);
        }

        private void AddSeparator(StackPanel host)
        {
            Border line = new Border();
            line.Height = 1;
            line.Margin = new Thickness(10, 4, 10, 4);
            line.SetResourceReference(Border.BackgroundProperty, "Brush.Border");
            host.Children.Add(line);
        }

    }
}
