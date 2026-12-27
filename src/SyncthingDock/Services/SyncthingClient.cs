using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using SyncthingDock.Models;

namespace SyncthingDock.Services
{
    public class SyncthingApiException : Exception
    {
        public HttpStatusCode StatusCode { get; private set; }

        public SyncthingApiException(string message, HttpStatusCode status) : base(message)
        {
            StatusCode = status;
        }
    }

    public class SyncthingClient : IDisposable
    {
        // Two event streams keep long-poll connections open. .NET Framework allows
        // only two connections per endpoint by default, so regular polling and user
        // actions would queue behind idle long-polls. Raise the limit before the first
        // request is sent (the static constructor runs before any instance is used).
        private const int RequiredConnectionLimit = 10;

        static SyncthingClient()
        {
            try
            {
                if (ServicePointManager.DefaultConnectionLimit < RequiredConnectionLimit)
                    ServicePointManager.DefaultConnectionLimit = RequiredConnectionLimit;
            }
            catch { }
        }

        private readonly HttpClient _http;
        private readonly object _authGate = new object();
        private string _baseUrl;
        private string _configPath;
        private string _apiKey;
        private DateTime _configStamp;
        private DateTime _apiKeyCheckedAt = DateTime.MinValue;

        public SyncthingClient(string baseUrl, string configPath)
        {
            _http = new HttpClient();
            _http.Timeout = TimeSpan.FromSeconds(120);
            UpdateSettings(baseUrl, configPath);
        }

        public void UpdateSettings(string baseUrl, string configPath)
        {
            lock (_authGate)
            {
                _baseUrl = NormalizeBaseUrl(baseUrl);
                _configPath = configPath;
                // Never send a key read from the previous config path to a new URL.
                _apiKey = "";
                _configStamp = DateTime.MinValue;
                _apiKeyCheckedAt = DateTime.MinValue;
            }
            RefreshApiKeyIfChanged();
        }

        /// <summary>
        /// Returns the http(s) origin (scheme + host + port) used for REST requests and
        /// for opening the Syncthing Web UI. Paths, queries, fragments and userinfo are
        /// not part of the API base URL and are stripped here.
        /// </summary>
        public static string NormalizeBaseUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) url = "http://127.0.0.1:8384";
            url = url.Trim();
            // Only add a scheme to bare host[:port] input; leave other explicit schemes
            // alone so they fail validation instead of being parsed as http://ftp etc.
            if (url.IndexOf("://", StringComparison.Ordinal) < 0) url = "http://" + url;
            Uri uri;
            if (Uri.TryCreate(url, UriKind.Absolute, out uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
                !string.IsNullOrEmpty(uri.Host))
            {
                // Uri.GetLeftPart(Authority) keeps userinfo; build the canonical origin
                // explicitly so credentials are never carried into API calls or the browser.
                string origin = uri.Scheme + "://" + uri.Host;
                if (!uri.IsDefaultPort) origin += ":" + uri.Port.ToString(CultureInfo.InvariantCulture);
                return origin;
            }
            return url.TrimEnd('/');
        }

        private void RefreshApiKeyIfChanged()
        {
            lock (_authGate)
            {
                try
                {
                    // The API key only changes when Syncthing rewrites config.xml (rare).
                    // Checking the file timestamp once a second is plenty and avoids a
                    // filesystem stat on every poll request.
                    DateTime now = DateTime.UtcNow;
                    if (_apiKeyCheckedAt != DateTime.MinValue && (now - _apiKeyCheckedAt).TotalMilliseconds < 1000) return;
                    _apiKeyCheckedAt = now;
                    if (string.IsNullOrEmpty(_configPath) || !File.Exists(_configPath))
                    {
                        _apiKey = "";
                        _configStamp = DateTime.MinValue;
                        return;
                    }
                    DateTime stamp = File.GetLastWriteTimeUtc(_configPath);
                    if (stamp == _configStamp && !string.IsNullOrEmpty(_apiKey)) return;
                    XDocument doc = XDocument.Load(_configPath);
                    string key = "";
                    if (doc.Root != null)
                    {
                        XElement gui = doc.Root.Element("gui");
                        if (gui != null)
                        {
                            XElement k = gui.Element("apikey");
                            if (k != null) key = k.Value.Trim();
                        }
                    }
                    _apiKey = key;
                    _configStamp = stamp;
                    if (string.IsNullOrEmpty(key)) AppLog.Warn("Syncthing 配置里没有找到 gui.apikey: " + _configPath);
                }
                catch (Exception ex)
                {
                    AppLog.Warn("读取 Syncthing API Key 失败: " + ex.Message);
                }
            }
        }

        private async Task<string> SendAsync(HttpMethod method, string path, string body, int timeoutSeconds, CancellationToken cancellationToken = default(CancellationToken))
        {
            string baseUrl, apiKey;
            lock (_authGate)
            {
                RefreshApiKeyIfChanged();
                baseUrl = _baseUrl;
                apiKey = _apiKey;
            }
            using (HttpRequestMessage req = new HttpRequestMessage(method, baseUrl + path))
            {
                if (!string.IsNullOrEmpty(apiKey))
                    req.Headers.TryAddWithoutValidation("X-API-Key", apiKey);
                if (body != null)
                    req.Content = new StringContent(body, new UTF8Encoding(false), "application/json");
                using (CancellationTokenSource timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds)))
                using (CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token))
                {
                    try
                    {
                        using (HttpResponseMessage resp = await _http.SendAsync(req, cts.Token).ConfigureAwait(false))
                        {
                            byte[] bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                            string text = Encoding.UTF8.GetString(bytes);
                            if (!resp.IsSuccessStatusCode)
                            {
                                string msg = "Syncthing API " + path + " 返回 " + (int)resp.StatusCode + " " + resp.ReasonPhrase;
                                if (!string.IsNullOrEmpty(text) && text.Length < 300) msg += ": " + text;
                                throw new SyncthingApiException(msg, resp.StatusCode);
                            }
                            return text;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        if (cancellationToken.IsCancellationRequested) throw;
                        throw new TimeoutException("Syncthing API 超时: " + path);
                    }
                }
            }
        }

        private Task<string> GetAsync(string path, int timeoutSeconds, CancellationToken cancellationToken = default(CancellationToken))
        {
            return SendAsync(HttpMethod.Get, path, null, timeoutSeconds, cancellationToken);
        }

        public async Task<SyncthingStatusInfo> GetStatusAsync(CancellationToken cancellationToken = default(CancellationToken))
        {
            string json = await GetAsync("/rest/system/status", 6, cancellationToken).ConfigureAwait(false);
            IDictionary<string, object> d = Json.ParseObject(json);
            SyncthingStatusInfo s = new SyncthingStatusInfo();
            s.MyId = Json.GetStr(d, "myID", "");
            s.StartTime = Json.GetStr(d, "startTime", "");
            return s;
        }

        public async Task<SyncthingVersionInfo> GetVersionAsync()
        {
            string json = await GetAsync("/rest/system/version", 6).ConfigureAwait(false);
            IDictionary<string, object> d = Json.ParseObject(json);
            SyncthingVersionInfo v = new SyncthingVersionInfo();
            v.Version = Json.GetStr(d, "version", "");
            return v;
        }

        public async Task<ConnectionsInfo> GetConnectionsAsync()
        {
            string json = await GetAsync("/rest/system/connections", 6).ConfigureAwait(false);
            IDictionary<string, object> root = Json.ParseObject(json);
            ConnectionsInfo info = new ConnectionsInfo();
            IDictionary<string, object> total = Json.GetObj(root, "total");
            if (total != null)
            {
                info.InBytesTotal = Json.GetLong(total, "inBytesTotal", 0);
                info.OutBytesTotal = Json.GetLong(total, "outBytesTotal", 0);
            }
            IDictionary<string, object> conns = Json.GetObj(root, "connections");
            if (conns != null)
            {
                foreach (KeyValuePair<string, object> kv in conns)
                {
                    IDictionary<string, object> cd = kv.Value as IDictionary<string, object>;
                    if (cd == null) continue;
                    ConnectionInfo c = new ConnectionInfo();
                    c.DeviceId = kv.Key;
                    c.Connected = Json.GetBool(cd, "connected", false);
                    c.Address = Json.GetStr(cd, "address", "");
                    c.ClientVersion = Json.GetStr(cd, "clientVersion", "");
                    info.Devices.Add(c);
                }
            }
            return info;
        }

        public async Task<List<FolderConfigInfo>> GetFoldersAsync()
        {
            string json = await GetAsync("/rest/config/folders", 8).ConfigureAwait(false);
            object[] arr = Json.ParseArray(json);
            List<FolderConfigInfo> list = new List<FolderConfigInfo>();
            foreach (object o in arr)
            {
                IDictionary<string, object> d = o as IDictionary<string, object>;
                if (d == null) continue;
                FolderConfigInfo f = new FolderConfigInfo();
                f.Id = Json.GetStr(d, "id", "");
                f.Label = Json.GetStr(d, "label", "");
                f.Path = Json.GetStr(d, "path", "");
                f.Paused = Json.GetBool(d, "paused", false);
                if (d.ContainsKey("devices"))
                {
                    f.DevicesKnown = true;
                    foreach (object oDev in Json.GetArr(d, "devices"))
                    {
                        IDictionary<string, object> dd = oDev as IDictionary<string, object>;
                        if (dd == null) continue;
                        string deviceId = Json.GetStr(dd, "deviceID", "");
                        if (!string.IsNullOrEmpty(deviceId)) f.DeviceIds.Add(deviceId);
                    }
                }
                if (!string.IsNullOrEmpty(f.Id)) list.Add(f);
            }
            return list;
        }

        public async Task<List<DeviceConfigInfo>> GetDevicesAsync()
        {
            string json = await GetAsync("/rest/config/devices", 8).ConfigureAwait(false);
            object[] arr = Json.ParseArray(json);
            List<DeviceConfigInfo> list = new List<DeviceConfigInfo>();
            foreach (object o in arr)
            {
                IDictionary<string, object> d = o as IDictionary<string, object>;
                if (d == null) continue;
                DeviceConfigInfo dev = new DeviceConfigInfo();
                dev.Id = Json.GetStr(d, "deviceID", "");
                dev.Name = Json.GetStr(d, "name", "");
                dev.Paused = Json.GetBool(d, "paused", false);
                if (!string.IsNullOrEmpty(dev.Id)) list.Add(dev);
            }
            return list;
        }

        public async Task<FolderStatusInfo> GetFolderStatusAsync(string folderId)
        {
            string json = await GetAsync("/rest/db/status?folder=" + Uri.EscapeDataString(folderId), 8).ConfigureAwait(false);
            IDictionary<string, object> d = Json.ParseObject(json);
            FolderStatusInfo s = new FolderStatusInfo();
            s.State = Json.GetStr(d, "state", "");
            s.GlobalFiles = Json.GetLong(d, "globalFiles", 0);
            s.GlobalDirectories = Json.GetLong(d, "globalDirectories", 0);
            s.GlobalBytes = Json.GetLong(d, "globalBytes", 0);
            s.LocalFiles = Json.GetLong(d, "localFiles", 0);
            s.LocalDirectories = Json.GetLong(d, "localDirectories", 0);
            s.LocalBytes = Json.GetLong(d, "localBytes", 0);
            s.NeedFiles = Json.GetLong(d, "needFiles", 0);
            s.NeedTotalItems = Json.GetLong(d, "needTotalItems", -1);
            if (s.NeedTotalItems < 0)
            {
                s.NeedTotalItems = s.NeedFiles
                    + Json.GetLong(d, "needDeletes", 0)
                    + Json.GetLong(d, "needDirectories", 0)
                    + Json.GetLong(d, "needSymlinks", 0);
            }
            if (s.NeedTotalItems < s.NeedFiles) s.NeedTotalItems = s.NeedFiles;
            s.NeedBytes = Json.GetLong(d, "needBytes", 0);
            s.ReceiveOnlyTotalItems = Json.GetLong(d, "receiveOnlyTotalItems", 0);
            s.Errors = Json.GetLong(d, "errors", 0);
            s.PullErrors = Json.GetLong(d, "pullErrors", 0);
            s.Error = Json.GetStr(d, "error", "");
            return s;
        }

        /// <summary>All events currently buffered in Syncthing's memory (since process start).</summary>
        public Task<string> GetAllEventsAsync()
        {
            return GetAsync("/rest/events?since=0&timeout=0", 30);
        }

        public Task<string> GetEventsAsync(long since, int serverTimeoutSeconds)
        {
            string path = "/rest/events?since=" + since.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                          "&timeout=" + serverTimeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return GetAsync(path, serverTimeoutSeconds + 12);
        }

        public Task<string> GetDiskEventsAsync(long since, int serverTimeoutSeconds)
        {
            string path = "/rest/events/disk?since=" + since.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                          "&timeout=" + serverTimeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return GetAsync(path, serverTimeoutSeconds + 12);
        }

        public async Task ShutdownAsync()
        {
            await SendAsync(HttpMethod.Post, "/rest/system/shutdown", null, 10).ConfigureAwait(false);
        }

        public async Task SetFolderPausedAsync(string folderId, bool paused)
        {
            string body = "{\"paused\":" + (paused ? "true" : "false") + "}";
            await SendAsync(new HttpMethod("PATCH"), "/rest/config/folders/" + Uri.EscapeDataString(folderId), body, 10).ConfigureAwait(false);
        }

        /// <summary>Pause/resume one remote device via Syncthing's system pause/resume API.</summary>
        public async Task SetDevicePausedAsync(string deviceId, bool paused)
        {
            string path = (paused ? "/rest/system/pause?device=" : "/rest/system/resume?device=") +
                          Uri.EscapeDataString(deviceId);
            await SendAsync(HttpMethod.Post, path, null, 10).ConfigureAwait(false);
        }

        /// <summary>Trigger a rescan of all folders (folderId null/empty) or one folder.</summary>
        public async Task ScanAsync(string folderId)
        {
            string path = "/rest/db/scan";
            if (!string.IsNullOrEmpty(folderId)) path += "?folder=" + Uri.EscapeDataString(folderId);
            await SendAsync(HttpMethod.Post, path, null, 10).ConfigureAwait(false);
        }

        public void Dispose()
        {
            try { _http.Dispose(); } catch { }
        }
    }
}
