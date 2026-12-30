using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace SyncthingDock.Ui
{
    public static class ThemeManager
    {
        private static string _setting = "auto";
        private static bool _initialized;

        public static bool IsDark { get; private set; }
        public static event Action ThemeChanged;

        public static void Init()
        {
            if (_initialized) return;
            _initialized = true;
            try { SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged; } catch { }
        }

        private static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (_setting != "auto") return;
            Application app = Application.Current;
            if (app == null || app.Dispatcher == null) return;
            app.Dispatcher.BeginInvoke(new Action(delegate { Apply("auto"); }));
        }

        private static bool SystemPrefersDark()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("AppsUseLightTheme");
                        if (v is int) return ((int)v) == 0;
                    }
                }
            }
            catch { }
            return false;
        }

        public static void Apply(string setting)
        {
            if (string.IsNullOrEmpty(setting)) setting = "auto";
            _setting = setting;
            IsDark = setting == "dark" || (setting == "auto" && SystemPrefersDark());

            ResourceDictionary r = Application.Current.Resources;
            if (IsDark)
            {
                r["Brush.Window"] = Gradient("#1B2028", "#12161C");
                r["Brush.WindowBorder"] = Solid("#343D4B");
                r["Brush.Surface"] = Solid("#1D232C");
                r["Brush.SurfaceHover"] = Solid("#2A323E");
                r["Brush.SurfaceAlt"] = Solid("#252C37");
                r["Brush.Border"] = Solid("#2E3744");
                r["Brush.BorderStrong"] = Solid("#445063");
                r["Brush.Text"] = Solid("#F2F5FA");
                r["Brush.TextSecondary"] = Solid("#AAB6C8");
                r["Brush.TextMuted"] = Solid("#7A879B");
                r["Brush.Accent"] = Solid("#4DB2FF");
                r["Brush.AccentHover"] = Solid("#73C3FF");
                r["Brush.Success"] = Solid("#42D69E");
                r["Brush.SuccessSoft"] = Solid("#113B2E");
                r["Brush.Warning"] = Solid("#F5BC4B");
                r["Brush.WarningSoft"] = Solid("#413410");
                r["Brush.Danger"] = Solid("#FF7B7B");
                r["Brush.DangerSoft"] = Solid("#472222");
                r["Brush.Syncing"] = Solid("#76ADFF");
                r["Brush.SyncingSoft"] = Solid("#1C2F4E");
                r["Brush.Neutral"] = Solid("#98A6BA");
                r["Brush.NeutralSoft"] = Solid("#2B3442");
                r["Brush.OnAccent"] = Solid("#0B1620");
                r["Brush.ChipSelectedText"] = Solid("#0B1620");
                r["Brush.RowHover"] = Solid("#253A52");
                r["Brush.RowHoverBorder"] = Solid("#3F6C9B");
            }
            else
            {
                r["Brush.Window"] = Gradient("#FAFCFF", "#F1F5FB");
                r["Brush.WindowBorder"] = Solid("#E1E8F2");
                r["Brush.Surface"] = Solid("#FFFFFF");
                r["Brush.SurfaceHover"] = Solid("#EEF4FB");
                r["Brush.SurfaceAlt"] = Solid("#F1F5FA");
                r["Brush.Border"] = Solid("#E3E9F2");
                r["Brush.BorderStrong"] = Solid("#C5D0DF");
                r["Brush.Text"] = Solid("#0D1726");
                r["Brush.TextSecondary"] = Solid("#4E5E73");
                r["Brush.TextMuted"] = Solid("#8593A6");
                r["Brush.Accent"] = Solid("#0A84E8");
                r["Brush.AccentHover"] = Solid("#0868B8");
                r["Brush.Success"] = Solid("#0D9B6A");
                r["Brush.SuccessSoft"] = Solid("#D9F5E9");
                r["Brush.Warning"] = Solid("#C37C05");
                r["Brush.WarningSoft"] = Solid("#FCF0CF");
                r["Brush.Danger"] = Solid("#D83B3B");
                r["Brush.DangerSoft"] = Solid("#FCE1E1");
                r["Brush.Syncing"] = Solid("#2767E0");
                r["Brush.SyncingSoft"] = Solid("#DEE9FF");
                r["Brush.Neutral"] = Solid("#64748B");
                r["Brush.NeutralSoft"] = Solid("#E8EDF4");
                r["Brush.OnAccent"] = Solid("#FFFFFF");
                r["Brush.ChipSelectedText"] = Solid("#FFFFFF");
                r["Brush.RowHover"] = Solid("#DFEDFD");
                r["Brush.RowHoverBorder"] = Solid("#B3D4F7");
            }

            Action h = ThemeChanged;
            if (h != null) h();
        }

        public static Brush GetBrush(string key)
        {
            try
            {
                object v = Application.Current.Resources[key];
                Brush b = v as Brush;
                if (b != null) return b;
            }
            catch { }
            return Brushes.Gray;
        }

        private static SolidColorBrush Solid(string hex)
        {
            Color c = (Color)ColorConverter.ConvertFromString(hex);
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private static LinearGradientBrush Gradient(string top, string bottom)
        {
            LinearGradientBrush b = new LinearGradientBrush();
            b.StartPoint = new Point(0.25, 0);
            b.EndPoint = new Point(0.75, 1);
            b.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(top), 0));
            b.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(bottom), 1));
            b.Freeze();
            return b;
        }
    }
}
