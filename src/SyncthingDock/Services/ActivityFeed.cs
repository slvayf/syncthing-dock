using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SyncthingDock.Models;

namespace SyncthingDock.Services
{
    /// <summary>
    /// In-memory recent-activity feed.
    /// Nothing is written to disk: records come from Syncthing's own event buffers
    /// (initial replay) and the live event stream. Syncthing keeps no persistent
    /// history, so when Syncthing restarts its buffer starts empty again.
    /// </summary>
    public class ActivityFeed
    {
        private const int MaxRecords = 300;

        private readonly object _gate = new object();
        private readonly List<ActivityRecord> _records = new List<ActivityRecord>();
        private readonly HashSet<string> _keys = new HashSet<string>(StringComparer.Ordinal);

        public event Action Changed;

        public static DateTimeOffset ParseTime(string at)
        {
            DateTimeOffset d;
            if (!string.IsNullOrEmpty(at) &&
                DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out d))
                return d;
            return DateTimeOffset.MinValue;
        }

        public void Add(ActivityRecord r)
        {
            if (r == null) return;
            lock (_gate)
            {
                if (string.IsNullOrEmpty(r.Key)) r.Key = Guid.NewGuid().ToString("N");
                if (_keys.Contains(r.Key)) return;
                _keys.Add(r.Key);
                _records.Insert(0, r);
                while (_records.Count > MaxRecords)
                {
                    // The two event streams are replayed concurrently, so arrival order is
                    // not strictly chronological. Evict the oldest timestamp instead of the
                    // last arrival (ties keep the previous remove-from-tail behavior).
                    int oldest = _records.Count - 1;
                    DateTimeOffset oldestAt = ParseTime(_records[oldest].At);
                    for (int i = _records.Count - 2; i >= 0; i--)
                    {
                        DateTimeOffset at = ParseTime(_records[i].At);
                        if (at < oldestAt)
                        {
                            oldestAt = at;
                            oldest = i;
                        }
                    }
                    _keys.Remove(_records[oldest].Key);
                    _records.RemoveAt(oldest);
                }
            }
            Action h = Changed;
            if (h != null) h();
        }

        public List<ActivityRecord> GetRecent(int max, string folderId)
        {
            List<ActivityRecord> result = new List<ActivityRecord>();
            lock (_gate)
            {
                foreach (ActivityRecord r in _records)
                {
                    if (!string.IsNullOrEmpty(folderId) && !string.Equals(r.FolderId, folderId, StringComparison.OrdinalIgnoreCase)) continue;
                    result.Add(r);
                }
            }
            // The main and disk streams are replayed concurrently, so arrival order is not
            // necessarily chronological. OrderByDescending is stable, so equal timestamps
            // keep their arrival order.
            return result.OrderByDescending(r => ParseTime(r.At)).Take(max).ToList();
        }
    }
}
