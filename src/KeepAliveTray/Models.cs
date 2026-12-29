using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace KeepAliveTray
{
    public static class JsonUtil
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private static JavaScriptSerializer CreateSerializer()
        {
            var s = new JavaScriptSerializer();
            s.MaxJsonLength = 16 * 1024 * 1024;
            return s;
        }

        public static Dictionary<string, object> ReadDictionary(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return null;
            try
            {
                string raw;
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var sr = new StreamReader(fs, Encoding.UTF8, true))
                {
                    raw = sr.ReadToEnd();
                }
                if (string.IsNullOrEmpty(raw)) return null;
                raw = raw.TrimStart('\uFEFF').Trim();
                if (raw.Length == 0) return null;
                object obj = CreateSerializer().DeserializeObject(raw);
                return obj as Dictionary<string, object>;
            }
            catch
            {
                return null;
            }
        }

        public static Dictionary<string, object> ParseDictionary(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            try
            {
                object obj = CreateSerializer().DeserializeObject(raw.TrimStart('\uFEFF'));
                return obj as Dictionary<string, object>;
            }
            catch
            {
                return null;
            }
        }

        public static bool WriteAtomic(string filePath, object obj)
        {
            try
            {
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                string raw = CreateSerializer().Serialize(obj);
                string formatted = PrettyPrintJson(raw);
                string tmp = filePath + ".tmp";
                File.WriteAllText(tmp, formatted, Utf8NoBom);
                if (File.Exists(filePath))
                {
                    File.Replace(tmp, filePath, null);
                }
                else
                {
                    File.Move(tmp, filePath);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string PrettyPrintJson(string json)
        {
            var sb = new StringBuilder(json.Length + 64);
            int indent = 0;
            bool inString = false;
            bool escaped = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    sb.Append(c);
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }
                switch (c)
                {
                    case '"':
                        inString = true;
                        sb.Append(c);
                        break;
                    case '{':
                    case '[':
                        sb.Append(c);
                        if (i + 1 < json.Length && json[i + 1] != '}' && json[i + 1] != ']')
                        {
                            indent++;
                            sb.Append(Environment.NewLine);
                            sb.Append(' ', indent * 2);
                        }
                        break;
                    case '}':
                    case ']':
                        if (i > 0 && json[i - 1] != '{' && json[i - 1] != '[')
                        {
                            indent = Math.Max(0, indent - 1);
                            sb.Append(Environment.NewLine);
                            sb.Append(' ', indent * 2);
                        }
                        sb.Append(c);
                        break;
                    case ',':
                        sb.Append(c);
                        sb.Append(Environment.NewLine);
                        sb.Append(' ', indent * 2);
                        break;
                    case ':':
                        sb.Append(": ");
                        break;
                    default:
                        if (!char.IsWhiteSpace(c)) sb.Append(c);
                        break;
                }
            }
            sb.Append(Environment.NewLine);
            return sb.ToString();
        }

        public static string GetString(Dictionary<string, object> dict, string key, string fallback)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return fallback;
            return Convert.ToString(dict[key], CultureInfo.InvariantCulture);
        }

        public static int GetInt(Dictionary<string, object> dict, string key, int fallback)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return fallback;
            try { return Convert.ToInt32(dict[key], CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        public static int? GetNullableInt(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return null;
            try { return Convert.ToInt32(dict[key], CultureInfo.InvariantCulture); }
            catch { return null; }
        }

        public static double GetDouble(Dictionary<string, object> dict, string key, double fallback)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return fallback;
            try { return Convert.ToDouble(dict[key], CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        public static bool GetBool(Dictionary<string, object> dict, string key, bool fallback)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return fallback;
            if (dict[key] is bool) return (bool)dict[key];
            try { return Convert.ToBoolean(dict[key], CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        public static Dictionary<string, object> GetDict(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key)) return null;
            return dict[key] as Dictionary<string, object>;
        }

        public static List<object> GetList(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return new List<object>();
            var arr = dict[key] as object[];
            if (arr != null) return new List<object>(arr);
            var al = dict[key] as ArrayList;
            if (al != null)
            {
                var res = new List<object>(al.Count);
                foreach (object item in al) res.Add(item);
                return res;
            }
            var list = dict[key] as List<object>;
            return list ?? new List<object>();
        }

        public static List<int> GetIntList(Dictionary<string, object> dict, string key)
        {
            var raw = GetList(dict, key);
            var res = new List<int>(raw.Count);
            foreach (object item in raw)
            {
                if (item == null) continue;
                try { res.Add(Convert.ToInt32(item, CultureInfo.InvariantCulture)); }
                catch { }
            }
            return res;
        }
    }

    public sealed class AppConfig
    {
        public int Port { get; set; }
        public int PingSec { get; set; }
        public string Upstream { get; set; }
        public string Theme { get; set; }
        public bool InjectUpstreamEnv { get; set; }
        public bool AutoExitWithAgy { get; set; }
        public int AutoExitGraceSec { get; set; }

        public AppConfig()
        {
            Port = 18765;
            PingSec = 10;
            Upstream = "auto";
            Theme = "light-sky";
            InjectUpstreamEnv = true;
            AutoExitWithAgy = true;
            AutoExitGraceSec = 10;
        }

        public static AppConfig Load(string settingsPath, int cliPortOverride)
        {
            var cfg = new AppConfig();
            var saved = JsonUtil.ReadDictionary(settingsPath);
            if (saved != null)
            {
                int p = JsonUtil.GetInt(saved, "port", 0);
                if (p >= 1024 && p <= 65535) cfg.Port = p;

                int ping = JsonUtil.GetInt(saved, "pingSec", 0);
                if (ping >= 5 && ping <= 120) cfg.PingSec = ping;

                string up = JsonUtil.GetString(saved, "upstream", string.Empty);
                if (!string.IsNullOrEmpty(up)) cfg.Upstream = up;

                string th = JsonUtil.GetString(saved, "theme", string.Empty);
                if (!string.IsNullOrEmpty(th)) cfg.Theme = th;

                if (saved.ContainsKey("injectUpstreamEnv") && saved["injectUpstreamEnv"] != null)
                {
                    cfg.InjectUpstreamEnv = JsonUtil.GetBool(saved, "injectUpstreamEnv", true);
                }

                if (saved.ContainsKey("autoExitWithAgy") && saved["autoExitWithAgy"] != null)
                {
                    cfg.AutoExitWithAgy = JsonUtil.GetBool(saved, "autoExitWithAgy", true);
                }

                int grace = JsonUtil.GetInt(saved, "autoExitGraceSec", 0);
                if (grace >= 3 && grace <= 300) cfg.AutoExitGraceSec = grace;
            }

            if (cliPortOverride > 0)
            {
                cfg.Port = cliPortOverride;
            }
            else
            {
                string envPort = Environment.GetEnvironmentVariable("H2_PROXY_PORT");
                int parsed;
                if (!string.IsNullOrEmpty(envPort) && int.TryParse(envPort, out parsed) && parsed > 0)
                {
                    cfg.Port = parsed;
                }
            }
            return cfg;
        }

        public bool Save(string settingsPath)
        {
            var dict = new Dictionary<string, object>();
            dict["port"] = Port;
            dict["pingSec"] = PingSec;
            dict["upstream"] = Upstream;
            dict["theme"] = Theme;
            dict["injectUpstreamEnv"] = InjectUpstreamEnv;
            dict["autoExitWithAgy"] = AutoExitWithAgy;
            dict["autoExitGraceSec"] = AutoExitGraceSec;
            return JsonUtil.WriteAtomic(settingsPath, dict);
        }
    }

    public sealed class UpstreamEndpoint
    {
        public string Scheme { get; set; }
        public string Host { get; set; }
        public int Port { get; set; }
        public string Url { get; set; }
    }

    public sealed class ProxyTelemetry
    {
        public int Pid { get; set; }
        public string Status { get; set; }
        public int Port { get; set; }
        public int PingIntervalSec { get; set; }
        public string ActiveOrigin { get; set; }
        public int? LastPingMs { get; set; }
        public int ActiveStreams { get; set; }
        public int TotalRequests { get; set; }
        public int OkRequests { get; set; }
        public int ErrRequests { get; set; }
        public int ReconnectCount { get; set; }
        public string LastEvent { get; set; }
        public List<int> PingHistory { get; set; }

        public ProxyTelemetry()
        {
            Status = "listening";
            ActiveOrigin = string.Empty;
            LastEvent = string.Empty;
            PingHistory = new List<int>();
        }

        public static ProxyTelemetry FromDict(Dictionary<string, object> d)
        {
            if (d == null) return null;
            var t = new ProxyTelemetry();
            t.Pid = JsonUtil.GetInt(d, "pid", 0);
            t.Status = JsonUtil.GetString(d, "status", "listening");
            t.Port = JsonUtil.GetInt(d, "port", 18765);
            t.PingIntervalSec = JsonUtil.GetInt(d, "pingIntervalSec", 10);
            t.ActiveOrigin = JsonUtil.GetString(d, "activeOrigin", string.Empty);
            t.LastPingMs = JsonUtil.GetNullableInt(d, "lastPingMs");
            t.ActiveStreams = JsonUtil.GetInt(d, "activeStreams", 0);
            t.TotalRequests = JsonUtil.GetInt(d, "totalRequests", 0);
            t.OkRequests = JsonUtil.GetInt(d, "okRequests", 0);
            t.ErrRequests = JsonUtil.GetInt(d, "errRequests", 0);
            t.ReconnectCount = JsonUtil.GetInt(d, "reconnectCount", 0);
            t.LastEvent = JsonUtil.GetString(d, "lastEvent", string.Empty);
            t.PingHistory = JsonUtil.GetIntList(d, "pingHistory");
            return t;
        }
    }

    public sealed class StartProxyResult
    {
        public bool Ok { get; set; }
        public string Reason { get; set; }

        public StartProxyResult(bool ok, string reason)
        {
            Ok = ok;
            Reason = reason;
        }
    }

    public sealed class LaunchOptions
    {
        public int Port { get; set; }
        public bool NoAutoLaunch { get; set; }
        public bool OpenPanel { get; set; }
        public bool InstallShortcutsOnly { get; set; }
        public string InstanceSuffix { get; set; }
        public bool SelfTestUi { get; set; }
        public string WatchProcessName { get; set; }
        public string WatchUpdaterProcessName { get; set; }
        public int AutoExitGraceSec { get; set; }

        public LaunchOptions()
        {
            InstanceSuffix = string.Empty;
            WatchProcessName = "Antigravity";
            WatchUpdaterProcessName = string.Empty;
            AutoExitGraceSec = 0;
        }

        public static LaunchOptions Parse(string[] args)
        {
            var opts = new LaunchOptions();
            if (args == null) return opts;
            for (int i = 0; i < args.Length; i++)
            {
                string a = (args[i] ?? string.Empty).Trim();
                string low = a.ToLowerInvariant();
                if (low == "--no-launch" || low == "-noautolaunch" || low == "--minimized")
                {
                    opts.NoAutoLaunch = true;
                }
                else if (low == "--panel" || low == "--open-panel" || low == "-openpanel")
                {
                    opts.OpenPanel = true;
                }
                else if (low == "--install-shortcuts" || low == "-installshortcutsonly")
                {
                    opts.InstallShortcutsOnly = true;
                }
                else if (low == "--self-test-ui")
                {
                    opts.SelfTestUi = true;
                }
                else if ((low == "--port" || low == "-port") && i + 1 < args.Length)
                {
                    int p;
                    if (int.TryParse(args[++i], out p) && p > 0) opts.Port = p;
                }
                else if ((low == "--instance-suffix" || low == "-instancesuffix") && i + 1 < args.Length)
                {
                    opts.InstanceSuffix = args[++i] ?? string.Empty;
                }
                else if ((low == "--watch-process" || low == "-watchprocessname") && i + 1 < args.Length)
                {
                    string wp = (args[++i] ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(wp)) opts.WatchProcessName = wp;
                }
                else if ((low == "--watch-updater" || low == "-watchupdaterprocessname") && i + 1 < args.Length)
                {
                    opts.WatchUpdaterProcessName = (args[++i] ?? string.Empty).Trim();
                }
                else if ((low == "--auto-exit-grace" || low == "-autoexitgracesec") && i + 1 < args.Length)
                {
                    int g;
                    if (int.TryParse(args[++i], out g) && g >= 2 && g <= 300) opts.AutoExitGraceSec = g;
                }
            }
            return opts;
        }
    }
}
