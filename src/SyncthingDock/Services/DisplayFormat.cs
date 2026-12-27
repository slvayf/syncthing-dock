using System;
using System.Globalization;

namespace SyncthingDock.Services
{
    public static class DisplayFormat
    {
        public static string Bytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            if (bytes < 1024) return bytes.ToString("0", CultureInfo.InvariantCulture) + " B";
            double v = bytes;
            // Values are divided by 1024, so use IEC binary unit labels (KiB/MiB/GiB/TiB).
            string[] units = { "KiB", "MiB", "GiB", "TiB" };
            int i = -1;
            while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
            string text = v.ToString(v >= 100 ? "0" : "0.##", CultureInfo.InvariantCulture);
            // Values just below a unit boundary (e.g. 1,048,575 B) round to "1024".
            // Promote to the next unit instead of displaying "1024 KiB".
            if (text == "1024" && i < units.Length - 1)
            {
                v /= 1024;
                i++;
                text = v.ToString(v >= 100 ? "0" : "0.##", CultureInfo.InvariantCulture);
            }
            return text + " " + units[i];
        }

        public static string Speed(double bytesPerSecond)
        {
            if (bytesPerSecond < 1) return "0 B/s";
            double v = bytesPerSecond;
            string[] units = { "B/s", "KB/s", "MB/s", "GB/s" };
            int i = 0;
            if (v < 1024)
            {
                string small = v.ToString("0", CultureInfo.InvariantCulture);
                if (small != "1024") return small + " " + units[i];
                // 1023.5..1023.999 B/s rounds to "1024 B/s"; promote to KB/s.
                v /= 1024;
                i = 1;
            }
            else
            {
                while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
            }
            string text = v.ToString(v >= 100 ? "0" : "0.#", CultureInfo.InvariantCulture);
            // Same boundary case as Bytes, but with one decimal for speeds.
            if (text == "1024" && i < units.Length - 1)
            {
                v /= 1024;
                i++;
                text = v.ToString(v >= 100 ? "0" : "0.#", CultureInfo.InvariantCulture);
            }
            return text + " " + units[i];
        }

        /// <summary>Exact local time for the activity list: HH:mm:ss today, MM-dd HH:mm:ss same year, full date otherwise.</summary>
        public static string ActivityTime(DateTimeOffset at)
        {
            if (at == DateTimeOffset.MinValue) return "";
            DateTimeOffset local = at.ToLocalTime();
            DateTimeOffset now = DateTimeOffset.Now;
            if (local.Date == now.Date) return local.ToString("HH:mm:ss");
            if (local.Year == now.Year) return local.ToString("MM-dd HH:mm:ss");
            return local.ToString("yyyy-MM-dd HH:mm:ss");
        }

        public static string Shorten(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "";
            if (text.Length <= max) return text;
            if (max <= 1) return text.Substring(0, max);
            return text.Substring(0, max - 1) + "…";
        }

        public static string FileNameOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            int i = path.LastIndexOfAny(new[] { '\\', '/' });
            return i < 0 ? path : path.Substring(i + 1);
        }

        /// <summary>Syncthing's short device identifier: the first hyphen-separated block (7 chars).</summary>
        public static string ShortId(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            int i = id.IndexOf('-');
            return i > 0 ? id.Substring(0, i) : id;
        }

    }
}
