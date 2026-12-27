using System;
using System.Net;
using System.Net.Http;

namespace SyncthingDock.Services
{
    /// <summary>Translates API/network exceptions into short, user-facing Chinese reasons.</summary>
    public static class SyncthingDiagnostics
    {
        public static string DescribeApiFailure(Exception ex)
        {
            if (ex == null) return "未知错误";

            AggregateException aggregate = ex as AggregateException;
            if (aggregate != null && aggregate.InnerException != null) ex = aggregate.InnerException;

            SyncthingApiException api = ex as SyncthingApiException;
            if (api != null)
            {
                int code = (int)api.StatusCode;
                if (code == 401 || code == 403) return "API Key 无效或无权限";
                if (code == 404) return "API 地址或 Syncthing 版本不匹配";
                if (code >= 500) return "Syncthing 内部错误（HTTP " + code + "）";
                return "Syncthing API 返回 HTTP " + code;
            }

            if (ex is TimeoutException) return "连接 API 超时";
            if (ex is OperationCanceledException) return "请求已取消或超时";

            HttpRequestException http = ex as HttpRequestException;
            if (http != null)
            {
                WebException web = http.InnerException as WebException;
                if (web != null)
                {
                    switch (web.Status)
                    {
                        case WebExceptionStatus.TrustFailure:
                        case WebExceptionStatus.SecureChannelFailure:
                            return "HTTPS 证书校验失败";
                        case WebExceptionStatus.NameResolutionFailure:
                            return "无法解析 API 主机名";
                        case WebExceptionStatus.ConnectFailure:
                            return "无法连接 API 地址（端口未监听或被拒绝）";
                        case WebExceptionStatus.Timeout:
                            return "连接 API 超时";
                    }
                }
                return "无法连接 API 地址";
            }

            string msg = (ex.Message ?? "").Trim();
            if (msg.Length > 80) msg = msg.Substring(0, 80) + "…";
            return string.IsNullOrEmpty(msg) ? "未知错误" : msg;
        }
    }
}
