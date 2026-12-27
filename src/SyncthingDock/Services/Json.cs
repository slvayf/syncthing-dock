using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace SyncthingDock.Services
{
    public static class Json
    {
        // Bound responses from a possibly misconfigured/remote API endpoint. 64 MiB is
        // far above normal Syncthing config/event payloads while avoiding unbounded RAM use.
        private const int MaxJsonLength = 64 * 1024 * 1024;

        // JavaScriptSerializer construction is not free. All callers use it
        // synchronously, so one instance per thread can be safely reused.
        [ThreadStatic]
        private static JavaScriptSerializer _threadSerializer;

        private static JavaScriptSerializer NewSerializer()
        {
            JavaScriptSerializer s = _threadSerializer;
            if (s != null) return s;
            s = new JavaScriptSerializer();
            s.MaxJsonLength = MaxJsonLength;
            _threadSerializer = s;
            return s;
        }

        public static Dictionary<string, object> ParseObject(string json)
        {
            if (string.IsNullOrEmpty(json)) return new Dictionary<string, object>();
            object o = NewSerializer().DeserializeObject(json);
            Dictionary<string, object> d = o as Dictionary<string, object>;
            return d ?? new Dictionary<string, object>();
        }

        public static object[] ParseArray(string json)
        {
            if (string.IsNullOrEmpty(json)) return new object[0];
            object o = NewSerializer().DeserializeObject(json);
            object[] arr = o as object[];
            return arr ?? new object[0];
        }

        public static string Serialize(object value)
        {
            return NewSerializer().Serialize(value);
        }

        public static string GetStr(IDictionary<string, object> d, string key, string fallback)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
                return Convert.ToString(v, CultureInfo.InvariantCulture);
            return fallback;
        }

        public static long GetLong(IDictionary<string, object> d, string key, long fallback)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return fallback;
            try { return Convert.ToInt64(v, CultureInfo.InvariantCulture); } catch { return fallback; }
        }

        public static bool GetBool(IDictionary<string, object> d, string key, bool fallback)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return fallback;
            if (v is bool) return (bool)v;
            bool b;
            if (bool.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out b)) return b;
            return fallback;
        }

        public static IDictionary<string, object> GetObj(IDictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v)) return v as IDictionary<string, object>;
            return null;
        }

        public static object[] GetArr(IDictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return new object[0];
            object[] arr = v as object[];
            if (arr != null) return arr;
            IEnumerable en = v as IEnumerable;
            if (en == null) return new object[0];
            List<object> list = new List<object>();
            foreach (object o in en) list.Add(o);
            return list.ToArray();
        }
    }
}
