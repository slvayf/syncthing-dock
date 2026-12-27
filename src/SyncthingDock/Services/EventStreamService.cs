using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace SyncthingDock.Services
{
    public class SyncthingEvent
    {
        public long Id;
        public long GlobalId;
        public string Type = "";
        public DateTimeOffset Time;
        public Dictionary<string, object> Data = new Dictionary<string, object>();
        /// <summary>Text payload for events whose data field is a plain string (for example Failure).</summary>
        public string DataText = "";
        /// <summary>True for events emitted while replaying Syncthing's buffered history (don't notify).</summary>
        public bool IsReplay;
    }

    /// <summary>
    /// Two long-polling loops: the regular event stream (state / device / item
    /// events) and the disk event stream (LocalChangeDetected / RemoteChangeDetected).
    /// The disk stream has its own id sequence, so the two loops track separate cursors.
    /// </summary>
    public class EventStreamService : IDisposable
    {
        // A longer long-poll window means fewer idle HTTP round trips while still
        // delivering events immediately when Syncthing has any.
        private const int LongPollSeconds = 30;

        private readonly SyncthingClient _client;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private long _lastMainId;
        private long _lastDiskId;
        private int _mainResyncGen = 1;
        private int _diskResyncGen = 1;
        private int _mainDoneGen;
        private int _diskDoneGen;
        private int _disposed;

        public event Action<SyncthingEvent> EventReceived;

        public EventStreamService(SyncthingClient client)
        {
            _client = client;
        }

        public void Start()
        {
            Task.Run(new Func<Task>(MainLoopAsync));
            Task.Run(new Func<Task>(DiskLoopAsync));
        }

        public void RequestResync()
        {
            Interlocked.Increment(ref _mainResyncGen);
            Interlocked.Increment(ref _diskResyncGen);
        }

        private async Task MainLoopAsync()
        {
            CancellationToken ct = _cts.Token;
            while (!ct.IsCancellationRequested)
            {
                bool failed = false;
                try
                {
                    int mainGen = Volatile.Read(ref _mainResyncGen);
                    if (mainGen != _mainDoneGen)
                    {
                        // Replay everything Syncthing still has in its in-memory event buffer.
                        // This is the only "history" source: nothing is persisted by this app.
                        string allJson = await _client.GetAllEventsAsync().ConfigureAwait(false);
                        object[] allArr = Json.ParseArray(allJson);
                        long last = 0;
                        foreach (object o in allArr)
                        {
                            SyncthingEvent e = ParseEvent(o);
                            if (e == null) continue;
                            e.IsReplay = true;
                            if (e.Id > last) last = e.Id;
                            Raise(e);
                        }
                        _lastMainId = last;
                        _mainDoneGen = mainGen;
                        AppLog.Info("事件流(主)已回放 " + allArr.Length.ToString(CultureInfo.InvariantCulture) + " 条 lastId=" + last.ToString(CultureInfo.InvariantCulture));
                        await Task.Delay(120, ct).ConfigureAwait(false);
                        continue;
                    }

                    string json = await _client.GetEventsAsync(_lastMainId, LongPollSeconds).ConfigureAwait(false);
                    object[] arr = Json.ParseArray(json);
                    foreach (object o in arr)
                    {
                        SyncthingEvent e = ParseEvent(o);
                        if (e == null) continue;
                        if (e.Id > _lastMainId) _lastMainId = e.Id;
                        Raise(e);
                    }
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) break;
                    Interlocked.Increment(ref _mainResyncGen);
                    failed = true;
                    AppLog.Warn("主事件流中断，稍后重连: " + ex.Message);
                }
                if (failed)
                {
                    try { await Task.Delay(1500, ct).ConfigureAwait(false); } catch { break; }
                }
            }
        }

        private async Task DiskLoopAsync()
        {
            CancellationToken ct = _cts.Token;
            while (!ct.IsCancellationRequested)
            {
                bool failed = false;
                try
                {
                    int diskGen = Volatile.Read(ref _diskResyncGen);
                    if (diskGen != _diskDoneGen)
                    {
                        string json = await _client.GetDiskEventsAsync(0, 0).ConfigureAwait(false);
                        object[] arr = Json.ParseArray(json);
                        long last = 0;
                        foreach (object o in arr)
                        {
                            SyncthingEvent e = ParseEvent(o);
                            if (e == null) continue;
                            e.IsReplay = true;
                            if (e.Id > last) last = e.Id;
                            Raise(e);
                        }
                        _lastDiskId = last;
                        _diskDoneGen = diskGen;
                        AppLog.Info("事件流(disk)已回放 " + arr.Length.ToString(CultureInfo.InvariantCulture) + " 条 lastId=" + last.ToString(CultureInfo.InvariantCulture));
                        await Task.Delay(120, ct).ConfigureAwait(false);
                        continue;
                    }

                    string json2 = await _client.GetDiskEventsAsync(_lastDiskId, LongPollSeconds).ConfigureAwait(false);
                    object[] arr2 = Json.ParseArray(json2);
                    foreach (object o in arr2)
                    {
                        SyncthingEvent e = ParseEvent(o);
                        if (e == null) continue;
                        if (e.Id > _lastDiskId) _lastDiskId = e.Id;
                        Raise(e);
                    }
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) break;
                    Interlocked.Increment(ref _diskResyncGen);
                    failed = true;
                    AppLog.Warn("disk 事件流中断，稍后重连: " + ex.Message);
                }
                if (failed)
                {
                    try { await Task.Delay(1500, ct).ConfigureAwait(false); } catch { break; }
                }
            }
        }

        private static SyncthingEvent ParseEvent(object o)
        {
            IDictionary<string, object> d = o as IDictionary<string, object>;
            if (d == null) return null;
            SyncthingEvent e = new SyncthingEvent();
            e.Id = Json.GetLong(d, "id", 0);
            e.GlobalId = Json.GetLong(d, "globalID", e.Id);
            e.Type = Json.GetStr(d, "type", "");
            string timeRaw = Json.GetStr(d, "time", "");
            DateTimeOffset t;
            if (DateTimeOffset.TryParse(timeRaw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out t))
                e.Time = t;
            else
                e.Time = DateTimeOffset.Now;
            object dv;
            if (d.TryGetValue("data", out dv))
            {
                IDictionary<string, object> data = dv as IDictionary<string, object>;
                if (data != null)
                {
                    e.Data = new Dictionary<string, object>(data);
                }
                else
                {
                    string text = dv as string;
                    if (text != null) e.DataText = text;
                }
            }
            return e;
        }

        private void Raise(SyncthingEvent e)
        {
            Action<SyncthingEvent> h = EventReceived;
            if (h == null) return;
            try { h(e); }
            catch (Exception ex) { AppLog.Error("事件处理异常: " + e.Type + " :: " + ex.Message); }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try { _cts.Cancel(); } catch { }
        }
    }
}
