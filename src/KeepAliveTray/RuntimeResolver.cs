using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace KeepAliveTray
{
    public sealed class EngineRuntime
    {
        public string Mode { get; set; } // "sea" | "node" | "electron"
        public string ExecutablePath { get; set; }
        public bool UseElectron { get; set; }
        public string CmdPath { get; set; }
        public string RunnerJsPath { get; set; }
        public string PluginsInspectJsPath { get; set; }
        public string RuntimeDir { get; set; }

        public bool IsStandaloneSea
        {
            get { return string.Equals(Mode, "sea", StringComparison.OrdinalIgnoreCase); }
        }

        public ProcessStartInfo CreateRelayStartInfo(
            string logPath,
            string statePath,
            List<string> forwardArgs,
            string workingDir)
        {
            var args = new List<string>();
            if (IsStandaloneSea)
            {
                args.Add("relay");
                args.Add("--log-file");
                args.Add(logPath);
                args.Add("--state-file");
                args.Add(statePath);
            }
            else
            {
                args.Add(RunnerJsPath);
                args.Add(CmdPath);
                args.Add("--log-file");
                args.Add(logPath);
                args.Add("--state-file");
                args.Add(statePath);
            }
            if (forwardArgs != null) args.AddRange(forwardArgs);

            var psi = new ProcessStartInfo();
            psi.FileName = ExecutablePath;
            psi.Arguments = NativeMethods.BuildArguments(args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WorkingDirectory = !string.IsNullOrEmpty(workingDir) && Directory.Exists(workingDir)
                ? workingDir
                : AppDomain.CurrentDomain.BaseDirectory;

            if (UseElectron)
            {
                psi.EnvironmentVariables["ELECTRON_RUN_AS_NODE"] = "1";
            }
            else if (psi.EnvironmentVariables.ContainsKey("ELECTRON_RUN_AS_NODE"))
            {
                psi.EnvironmentVariables.Remove("ELECTRON_RUN_AS_NODE");
            }

            return psi;
        }

        public ProcessStartInfo CreatePluginsScanStartInfo(string outJsonPath)
        {
            var args = new List<string>();
            if (IsStandaloneSea)
            {
                args.Add("plugins");
                args.Add("--out");
                args.Add(outJsonPath);
            }
            else
            {
                args.Add(PluginsInspectJsPath);
                args.Add("--out");
                args.Add(outJsonPath);
            }

            var psi = new ProcessStartInfo();
            psi.FileName = ExecutablePath;
            psi.Arguments = NativeMethods.BuildArguments(args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WorkingDirectory = !string.IsNullOrEmpty(RuntimeDir) && Directory.Exists(RuntimeDir)
                ? RuntimeDir
                : AppDomain.CurrentDomain.BaseDirectory;

            if (UseElectron)
            {
                psi.EnvironmentVariables["ELECTRON_RUN_AS_NODE"] = "1";
            }
            else if (psi.EnvironmentVariables.ContainsKey("ELECTRON_RUN_AS_NODE"))
            {
                psi.EnvironmentVariables.Remove("ELECTRON_RUN_AS_NODE");
            }
            return psi;
        }
    }

    public static class RuntimeResolver
    {
        public static string ReadEmbeddedText(string resourceName)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(resourceName))
            {
                if (s == null) return null;
                using (var sr = new StreamReader(s, Encoding.UTF8, true))
                {
                    return sr.ReadToEnd();
                }
            }
        }

        public static byte[] ReadEmbeddedBytes(string resourceName)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(resourceName))
            {
                if (s == null) return null;
                using (var ms = new MemoryStream())
                {
                    s.CopyTo(ms);
                    return ms.ToArray();
                }
            }
        }

        public static string FindAntigravityExe()
        {
            string envExe = Environment.GetEnvironmentVariable("ANTIGRAVITY_EXE");
            if (!string.IsNullOrEmpty(envExe))
            {
                string trimmed = envExe.Trim().Trim('"');
                if (File.Exists(trimmed)) return trimmed;
            }

            try
            {
                Process[] procs = Process.GetProcessesByName("Antigravity");
                foreach (Process p in procs)
                {
                    try
                    {
                        string path = p.MainModule != null ? p.MainModule.FileName : null;
                        if (!string.IsNullOrEmpty(path) && File.Exists(path)) return path;
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(appData))
            {
                string agyNodeCmd = Path.Combine(appData, "Antigravity", "bin", "agy-node.cmd");
                if (File.Exists(agyNodeCmd))
                {
                    try
                    {
                        string txt = File.ReadAllText(agyNodeCmd, Encoding.UTF8);
                        Match m = Regex.Match(txt, "\"([^\"\\r\\n]+Antigravity\\.exe)\"", RegexOptions.IgnoreCase);
                        if (m.Success && File.Exists(m.Groups[1].Value)) return m.Groups[1].Value;
                    }
                    catch { }
                }
            }

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string[] candidates = new[]
            {
                Path.Combine(localAppData, "Programs", "Antigravity", "Antigravity.exe"),
                Path.Combine(localAppData, "Programs", "antigravity", "Antigravity.exe"),
                Path.Combine(progFiles, "Antigravity", "Antigravity.exe"),
            };
            foreach (string c in candidates)
            {
                if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c;
            }

            RegistryKey[] hives = new[] { Registry.CurrentUser, Registry.LocalMachine };
            foreach (RegistryKey hive in hives)
            {
                try
                {
                    using (RegistryKey uninst = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall"))
                    {
                        if (uninst == null) continue;
                        foreach (string subName in uninst.GetSubKeyNames())
                        {
                            try
                            {
                                using (RegistryKey sub = uninst.OpenSubKey(subName))
                                {
                                    if (sub == null) continue;
                                    string icon = sub.GetValue("DisplayIcon") as string;
                                    if (!string.IsNullOrEmpty(icon) && icon.IndexOf("Antigravity.exe", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        string exe = icon.Split(',')[0].Trim().Trim('"');
                                        if (File.Exists(exe)) return exe;
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }

            return null;
        }

        public static string FindExecutableInPath(string exeName)
        {
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            string[] dirs = pathEnv.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawDir in dirs)
            {
                try
                {
                    string d = rawDir.Trim().Trim('"');
                    if (d.Length == 0) continue;
                    string candidate = Path.Combine(d, exeName);
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }
            return null;
        }

        public static string ExtractEmbeddedRuntimeFiles(string dataDir, out string cmdPath, out string runnerPath, out string pluginsPath)
        {
            byte[] cmdBytes = ReadEmbeddedBytes("Antigravity_H2_KeepAlive.cmd");
            byte[] runnerBytes = ReadEmbeddedBytes("run-keepalive-node.cjs");
            byte[] pluginsBytes = ReadEmbeddedBytes("plugins-inspect.mjs");

            if (cmdBytes != null && runnerBytes != null && pluginsBytes != null)
            {
                string hashTag;
                using (SHA256 sha = SHA256.Create())
                {
                    sha.TransformBlock(cmdBytes, 0, cmdBytes.Length, null, 0);
                    sha.TransformBlock(runnerBytes, 0, runnerBytes.Length, null, 0);
                    sha.TransformFinalBlock(pluginsBytes, 0, pluginsBytes.Length);
                    var sb = new StringBuilder(12);
                    for (int i = 0; i < 6; i++) sb.Append(sha.Hash[i].ToString("x2"));
                    hashTag = sb.ToString();
                }

                string rtDir = Path.Combine(dataDir, "runtime", hashTag);
                Directory.CreateDirectory(rtDir);
                cmdPath = Path.Combine(rtDir, "Antigravity_H2_KeepAlive.cmd");
                runnerPath = Path.Combine(rtDir, "run-keepalive-node.cjs");
                pluginsPath = Path.Combine(rtDir, "plugins-inspect.mjs");

                WriteIfDifferent(cmdPath, cmdBytes);
                WriteIfDifferent(runnerPath, runnerBytes);
                WriteIfDifferent(pluginsPath, pluginsBytes);
                return rtDir;
            }

            // Fallback to files next to executable / repo layout
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            cmdPath = Path.Combine(baseDir, "Antigravity_H2_KeepAlive.cmd");
            runnerPath = Path.Combine(baseDir, "tray", "run-keepalive-node.cjs");
            pluginsPath = Path.Combine(baseDir, "tray", "plugins-inspect.mjs");
            return baseDir;
        }

        private static void WriteIfDifferent(string targetPath, byte[] desired)
        {
            try
            {
                if (File.Exists(targetPath))
                {
                    byte[] existing = File.ReadAllBytes(targetPath);
                    if (existing.Length == desired.Length)
                    {
                        bool same = true;
                        for (int i = 0; i < existing.Length; i++)
                        {
                            if (existing[i] != desired[i]) { same = false; break; }
                        }
                        if (same) return;
                    }
                }
            }
            catch { }

            string tmp = targetPath + ".tmp";
            File.WriteAllBytes(tmp, desired);
            if (File.Exists(targetPath)) File.Replace(tmp, targetPath, null);
            else File.Move(tmp, targetPath);
        }

        public static EngineRuntime ResolveEngineRuntime(string dataDir, string agyExe)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;

            // 1. Standalone sibling SEA engine (zero external Node/Antigravity dependency)
            string seaPath = Path.Combine(baseDir, "engine", "h2-engine.exe");
            if (File.Exists(seaPath))
            {
                var rt = new EngineRuntime();
                rt.Mode = "sea";
                rt.ExecutablePath = seaPath;
                rt.UseElectron = false;
                rt.RuntimeDir = Path.GetDirectoryName(seaPath);
                return rt;
            }

            // 2. System node.exe or Antigravity.exe (ELECTRON_RUN_AS_NODE=1)
            string nodeExe = FindExecutableInPath("node.exe");
            bool useElectron = false;
            string runtimeExe = nodeExe;
            if (string.IsNullOrEmpty(runtimeExe) && !string.IsNullOrEmpty(agyExe) && File.Exists(agyExe))
            {
                runtimeExe = agyExe;
                useElectron = true;
            }
            if (string.IsNullOrEmpty(runtimeExe))
            {
                return null;
            }

            string cmdPath, runnerPath, pluginsPath;
            string rtDir = ExtractEmbeddedRuntimeFiles(dataDir, out cmdPath, out runnerPath, out pluginsPath);

            var lite = new EngineRuntime();
            lite.Mode = useElectron ? "electron" : "node";
            lite.ExecutablePath = runtimeExe;
            lite.UseElectron = useElectron;
            lite.CmdPath = cmdPath;
            lite.RunnerJsPath = runnerPath;
            lite.PluginsInspectJsPath = pluginsPath;
            lite.RuntimeDir = rtDir;
            return lite;
        }

        public static bool TestLocalPortOpen(string targetHost, int targetPort, int timeoutMs)
        {
            if (string.IsNullOrEmpty(targetHost) || targetPort <= 0 || targetPort > 65535) return false;
            using (var client = new TcpClient())
            {
                try
                {
                    IAsyncResult ar = client.BeginConnect(targetHost, targetPort, null, null);
                    if (ar.AsyncWaitHandle.WaitOne(timeoutMs, false))
                    {
                        client.EndConnect(ar);
                        return true;
                    }
                    return false;
                }
                catch
                {
                    return false;
                }
            }
        }

        public static string GetDetectedWindowsProxy(int selfPort)
        {
            string[] envNames = new[] { "HTTPS_PROXY", "https_proxy", "HTTP_PROXY", "http_proxy", "ALL_PROXY", "all_proxy" };
            foreach (string envName in envNames)
            {
                string ev = Environment.GetEnvironmentVariable(envName);
                string parsed = TryNormalizeProxyUrl(ev, selfPort);
                if (!string.IsNullOrEmpty(parsed)) return parsed;
            }

            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings"))
                {
                    if (key == null) return null;
                    object enableObj = key.GetValue("ProxyEnable");
                    if (enableObj == null || Convert.ToInt32(enableObj) != 1) return null;
                    string raw = key.GetValue("ProxyServer") as string;
                    if (string.IsNullOrEmpty(raw)) return null;
                    raw = raw.Trim();
                    string candidate = string.Empty;
                    if (raw.Contains("=") && !raw.Contains("://"))
                    {
                        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (string part in raw.Split(';'))
                        {
                            int idx = part.IndexOf('=');
                            if (idx > 0)
                            {
                                string k = part.Substring(0, idx).Trim();
                                string v = part.Substring(idx + 1).Trim();
                                if (v.Length > 0) map[k] = v;
                            }
                        }
                        if (map.ContainsKey("https")) candidate = "http://" + map["https"];
                        else if (map.ContainsKey("http")) candidate = "http://" + map["http"];
                        else if (map.ContainsKey("socks")) candidate = "socks5://" + map["socks"];
                    }
                    else
                    {
                        candidate = raw;
                    }
                    return TryNormalizeProxyUrl(candidate, selfPort);
                }
            }
            catch
            {
                return null;
            }
        }

        public static string TryNormalizeProxyUrl(string raw, int selfPort)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string s = raw.Trim();
            if (s.Length == 0) return null;
            if (s.Equals("direct", StringComparison.OrdinalIgnoreCase) || s.Equals("none", StringComparison.OrdinalIgnoreCase)) return null;
            if (s.IndexOf("://", StringComparison.Ordinal) < 0) s = "http://" + s;
            try
            {
                Uri u = new Uri(s);
                if (string.IsNullOrEmpty(u.Host) || u.Port <= 0) return null;
                bool isLocal = u.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
                    || u.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
                if (isLocal && u.Port == selfPort) return null;
                string scheme = u.Scheme.StartsWith("socks", StringComparison.OrdinalIgnoreCase) ? "socks5" : "http";
                return scheme + "://" + u.Host + ":" + u.Port;
            }
            catch
            {
                return null;
            }
        }

        public static int FindOpenLocalProxyPort()
        {
            int[] ports = new[] { 7897, 7890, 10809, 10808, 1080 };
            foreach (int p in ports)
            {
                if (TestLocalPortOpen("127.0.0.1", p, 80)) return p;
            }
            return 0;
        }

        public static UpstreamEndpoint ResolveEffectiveUpstreamForIdeEnv(AppConfig config, int selfPort)
        {
            if (config == null || !config.InjectUpstreamEnv) return null;
            string cfgUp = (config.Upstream ?? string.Empty).Trim();
            string rawUrl;
            if (cfgUp.Equals("direct", StringComparison.OrdinalIgnoreCase) || cfgUp.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            else if (cfgUp.Length == 0 || cfgUp.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                rawUrl = GetDetectedWindowsProxy(selfPort);
            }
            else
            {
                rawUrl = TryNormalizeProxyUrl(cfgUp, selfPort);
            }
            if (string.IsNullOrEmpty(rawUrl)) return null;

            try
            {
                Uri u = new Uri(rawUrl);
                if (string.IsNullOrEmpty(u.Host) || u.Port <= 0) return null;
                bool isLocal = u.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
                    || u.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
                if (isLocal && u.Port == selfPort) return null;
                if (!TestLocalPortOpen(u.Host, u.Port, 250)) return null;
                string scheme = u.Scheme.StartsWith("socks", StringComparison.OrdinalIgnoreCase) ? "socks5" : "http";
                var ep = new UpstreamEndpoint();
                ep.Scheme = scheme;
                ep.Host = u.Host;
                ep.Port = u.Port;
                ep.Url = scheme + "://" + u.Host + ":" + u.Port;
                return ep;
            }
            catch
            {
                return null;
            }
        }

        public static string MergeNoProxyBypassList(string existingValue)
        {
            var items = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] req = new[] { "localhost", "127.0.0.1", "::1" };
            foreach (string r in req)
            {
                if (seen.Add(r)) items.Add(r);
            }
            if (!string.IsNullOrEmpty(existingValue))
            {
                foreach (string part in existingValue.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string t = part.Trim();
                    if (t.Length > 0 && seen.Add(t)) items.Add(t);
                }
            }
            return string.Join(",", items.ToArray());
        }
    }
}
