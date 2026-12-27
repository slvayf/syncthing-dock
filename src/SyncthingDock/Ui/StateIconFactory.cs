using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Media.Imaging;
using WpfMedia = System.Windows.Media;

namespace SyncthingDock.Ui
{
    /// <summary>
    /// Generates state-coloured app icons at runtime:
    ///   synced = green, syncing/scanning/starting = blue (animated), error = red,
    ///   paused = amber, stopped = gray.
    /// The exe's own icon (Assets\app.ico) stays brand-blue; this is for the tray icon
    /// and the state logo on the main panel's status card.
    /// </summary>
    public static class StateIconFactory
    {
        private const int TraySize = 32;
        private const int PanelSize = 64;
        private const int PanelAnimatedFrames = 36;
        private const int TrayAnimatedFrames = 24;
        private const float SyncGlyphInkRatio = 0.55f;
        private const float SyncGlyphViewBoxInkWidth = 200f;
        private const float SyncGlyphViewBoxCenter = 128f;

        // Keep in sync with Icon.ArrowsClockwise in Themes/Styles.xaml
        // (Phosphor Icons Bold arrows-clockwise, MIT).
        private const string SyncGlyphPathData = "M228 48v48a12 12 0 0 1-12 12h-48a12 12 0 0 1 0-24h19l-7.8-7.8a75.55 75.55 0 0 0-53.32-22.26h-.43a75.5 75.5 0 0 0-53.06 21.63a12 12 0 1 1-16.78-17.16a99.38 99.38 0 0 1 69.87-28.47h.52a99.42 99.42 0 0 1 70.2 29.29L204 67V48a12 12 0 0 1 24 0m-44.39 132.43a75.5 75.5 0 0 1-53.09 21.63h-.43a75.55 75.55 0 0 1-53.32-22.26L69 172h19a12 12 0 0 0 0-24H40a12 12 0 0 0-12 12v48a12 12 0 0 0 24 0v-19l7.8 7.8a99.42 99.42 0 0 0 70.2 29.26h.56a99.38 99.38 0 0 0 69.87-28.47a12 12 0 0 0-16.78-17.16Z";

        private static readonly object Gate = new object();
        private static readonly Dictionary<string, Icon[]> TrayCache = new Dictionary<string, Icon[]>();
        private static readonly Dictionary<string, BitmapSource[]> PanelCache = new Dictionary<string, BitmapSource[]>();
        // Icon(Stream) may read from its stream for the lifetime of the icon; keep the
        // backing streams alive alongside the cached icons.
        private static readonly List<Stream> LiveStreams = new List<Stream>();
        private static GraphicsPath _syncGlyphPath;

        public static string NormalizeState(string statusKey)
        {
            string k = (statusKey ?? "").ToLowerInvariant();
            switch (k)
            {
                case "synced":
                case "syncing":
                case "scanning":
                case "starting":
                case "paused":
                case "error":
                case "stopped":
                    return k;
                // Aggregate/activity states reuse the closest visual icon state.
                case "warning":
                    return "paused";
                case "preparing":
                case "waiting":
                case "cleaning":
                    return "syncing";
                default:
                    return "stopped";
            }
        }

        /// <summary>Syncing, scanning and starting are "working" states with a spinning glyph.</summary>
        public static bool IsAnimated(string statusKey)
        {
            string k = NormalizeState(statusKey);
            return k == "syncing" || k == "scanning" || k == "starting";
        }

        public static int GetPanelFrameCount(string statusKey)
        {
            return IsAnimated(statusKey) ? PanelAnimatedFrames : 1;
        }

        public static int GetTrayFrameCount(string statusKey)
        {
            return IsAnimated(statusKey) ? TrayAnimatedFrames : 1;
        }

        /// <summary>Starting/scanning share the same blue rotating badge as syncing.</summary>
        private static string GetVisualState(string statusKey)
        {
            string state = NormalizeState(statusKey);
            if (state == "starting" || state == "scanning") return "syncing";
            return state;
        }

        public static Icon GetTrayIcon(string statusKey, int frame)
        {
            string state = GetVisualState(statusKey);
            lock (Gate)
            {
                Icon[] frames;
                if (!TrayCache.TryGetValue(state, out frames))
                {
                    frames = BuildTrayFrames(state);
                    TrayCache[state] = frames;
                }
                if (frame < 0) frame = 0;
                return frames[frame % frames.Length];
            }
        }

        public static BitmapSource GetPanelImage(string statusKey, int frame)
        {
            string state = GetVisualState(statusKey);
            lock (Gate)
            {
                BitmapSource[] frames;
                if (!PanelCache.TryGetValue(state, out frames))
                {
                    frames = BuildPanelFrames(state);
                    PanelCache[state] = frames;
                }
                if (frame < 0) frame = 0;
                return frames[frame % frames.Length];
            }
        }

        private static Icon[] BuildTrayFrames(string state)
        {
            int count = IsAnimated(state) ? TrayAnimatedFrames : 1;
            Icon[] result = new Icon[count];
            for (int i = 0; i < count; i++)
            {
                using (Bitmap bmp = Render(state, i, TraySize, TrayAnimatedFrames))
                using (MemoryStream png = new MemoryStream())
                {
                    bmp.Save(png, ImageFormat.Png);
                    byte[] ico = WrapPngInIco(png.ToArray(), TraySize);
                    MemoryStream ms = new MemoryStream(ico);
                    LiveStreams.Add(ms);
                    result[i] = new Icon(ms);
                }
            }
            return result;
        }

        private static BitmapSource[] BuildPanelFrames(string state)
        {
            int count = IsAnimated(state) ? PanelAnimatedFrames : 1;
            BitmapSource[] result = new BitmapSource[count];
            for (int i = 0; i < count; i++)
            {
                using (Bitmap bmp = Render(state, i, PanelSize, PanelAnimatedFrames))
                using (MemoryStream png = new MemoryStream())
                {
                    bmp.Save(png, ImageFormat.Png);
                    png.Position = 0;
                    BitmapImage img = new BitmapImage();
                    img.BeginInit();
                    img.CacheOption = BitmapCacheOption.OnLoad;
                    img.StreamSource = png;
                    img.EndInit();
                    img.Freeze();
                    result[i] = img;
                }
            }
            return result;
        }

        private static Bitmap Render(string state, int frame, int size, int animatedFrames)
        {
            Color from, to;
            GetColors(state, out from, out to);

            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.Clear(Color.Transparent);

                float r = size * 0.235f;
                float d = r * 2f;
                using (GraphicsPath path = new GraphicsPath())
                {
                    path.AddArc(0, 0, d, d, 180, 90);
                    path.AddArc(size - d, 0, d, d, 270, 90);
                    path.AddArc(size - d, size - d, d, d, 0, 90);
                    path.AddArc(0, size - d, d, d, 90, 90);
                    path.CloseFigure();

                    RectangleF rect = new RectangleF(0, 0, size, size);
                    using (LinearGradientBrush bg = new LinearGradientBrush(rect, from, to, 45f))
                        g.FillPath(bg, path);

                    // soft top highlight, same look as the brand icon
                    using (LinearGradientBrush hl = new LinearGradientBrush(rect, Color.FromArgb(46, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                        g.FillPath(hl, path);
                }

                GraphicsState glyphState = g.Save();
                g.TranslateTransform(size / 2f, size / 2f);
                if (IsAnimated(state) && frame != 0)
                {
                    float angle = 360f * frame / animatedFrames;
                    g.RotateTransform(angle);
                }
                float glyphScale = (size * SyncGlyphInkRatio) / SyncGlyphViewBoxInkWidth;
                g.TranslateTransform(-SyncGlyphViewBoxCenter * glyphScale, -SyncGlyphViewBoxCenter * glyphScale);
                g.ScaleTransform(glyphScale, glyphScale);
                g.FillPath(Brushes.White, GetSyncGlyphPath());
                g.Restore(glyphState);
            }
            return bmp;
        }

        /// <summary>
        /// Flattens the shared Phosphor arrows-clockwise geometry once for GDI+ drawing
        /// so the badge matches the top-bar rescan button.
        /// </summary>
        private static GraphicsPath GetSyncGlyphPath()
        {
            if (_syncGlyphPath != null) return _syncGlyphPath;

            WpfMedia.Geometry geometry = WpfMedia.Geometry.Parse(SyncGlyphPathData);
            WpfMedia.PathGeometry flat = geometry.GetFlattenedPathGeometry(0.05, WpfMedia.ToleranceType.Absolute);
            FillMode fillMode = flat.FillRule == WpfMedia.FillRule.Nonzero ? FillMode.Winding : FillMode.Alternate;
            GraphicsPath path = new GraphicsPath(fillMode);
            foreach (WpfMedia.PathFigure figure in flat.Figures)
            {
                List<PointF> points = new List<PointF>();
                points.Add(new PointF((float)figure.StartPoint.X, (float)figure.StartPoint.Y));
                foreach (WpfMedia.PathSegment segment in figure.Segments)
                {
                    WpfMedia.PolyLineSegment poly = segment as WpfMedia.PolyLineSegment;
                    if (poly != null)
                    {
                        foreach (System.Windows.Point p in poly.Points)
                            points.Add(new PointF((float)p.X, (float)p.Y));
                        continue;
                    }
                    WpfMedia.LineSegment line = segment as WpfMedia.LineSegment;
                    if (line != null)
                        points.Add(new PointF((float)line.Point.X, (float)line.Point.Y));
                }
                if (points.Count >= 3) path.AddPolygon(points.ToArray());
            }
            _syncGlyphPath = path;
            return path;
        }

        private static void GetColors(string state, out Color from, out Color to)
        {
            switch (state)
            {
                case "synced":
                    from = Color.FromArgb(34, 197, 94);
                    to = Color.FromArgb(13, 148, 102);
                    break;
                case "error":
                    from = Color.FromArgb(248, 113, 113);
                    to = Color.FromArgb(185, 28, 28);
                    break;
                case "paused":
                    from = Color.FromArgb(245, 158, 11);
                    to = Color.FromArgb(180, 83, 9);
                    break;
                case "syncing":
                    from = Color.FromArgb(14, 165, 233);
                    to = Color.FromArgb(99, 102, 241);
                    break;
                default: // stopped
                    from = Color.FromArgb(148, 163, 184);
                    to = Color.FromArgb(71, 85, 105);
                    break;
            }
        }

        /// <summary>Wrap a PNG payload as a single-image ICO (PNG-compressed entry).</summary>
        private static byte[] WrapPngInIco(byte[] png, int size)
        {
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((ushort)0); // reserved
                bw.Write((ushort)1); // type: icon
                bw.Write((ushort)1); // count
                bw.Write((byte)(size >= 256 ? 0 : size));
                bw.Write((byte)(size >= 256 ? 0 : size));
                bw.Write((byte)0); // palette
                bw.Write((byte)0); // reserved
                bw.Write((ushort)1); // planes
                bw.Write((ushort)32); // bpp
                bw.Write((uint)png.Length);
                bw.Write((uint)(6 + 16));
                bw.Write(png);
                bw.Flush();
                return ms.ToArray();
            }
        }
    }
}
