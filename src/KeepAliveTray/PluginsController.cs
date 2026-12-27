using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace KeepAliveTray
{
    public sealed class PluginsController
    {
        private readonly Window _window;
        private readonly Dictionary<string, object> _ui;
        private readonly ThemeManager _theme;
        private readonly EngineRuntime _runtime;
        private readonly string _agyExe;
        private readonly string _dataDir;
        private readonly string _pluginsCachePath;

        public Dictionary<string, object> PluginsData { get; private set; }
        public bool ScanBusy { get; private set; }
        private Process _scanProc;
        private Process _cliActionProc;
        private string _cliActionOutput = string.Empty;
        private string _cliActionLabel = string.Empty;

        public PluginsController(
            Window window,
            Dictionary<string, object> ui,
            ThemeManager theme,
            EngineRuntime runtime,
            string agyExe,
            string dataDir,
            string pluginsCachePath)
        {
            _window = window;
            _ui = ui;
            _theme = theme;
            _runtime = runtime;
            _agyExe = agyExe;
            _dataDir = dataDir;
            _pluginsCachePath = pluginsCachePath;
        }

        private T Ctrl<T>(string name) where T : class
        {
            object obj;
            return _ui.TryGetValue(name, out obj) ? obj as T : null;
        }

        public void StartPluginsScan()
        {
            if (ScanBusy || _runtime == null) return;
            ScanBusy = true;
            TextBlock summary = Ctrl<TextBlock>("TxtPluginSummary");
            if (summary != null) summary.Text = "正在扫描插件与 Sidecar 状态...";

            try
            {
                ProcessStartInfo psi = _runtime.CreatePluginsScanStartInfo(_pluginsCachePath);
                _scanProc = Process.Start(psi);
            }
            catch
            {
                ScanBusy = false;
                if (summary != null) summary.Text = "插件扫描启动失败，请点击刷新重试";
            }
        }

        public void PollAsyncJobs()
        {
            if (ScanBusy && _scanProc != null && _scanProc.HasExited)
            {
                ScanBusy = false;
                try { _scanProc.Dispose(); } catch { }
                _scanProc = null;
                var parsed = JsonUtil.ReadDictionary(_pluginsCachePath);
                if (parsed != null)
                {
                    PluginsData = parsed;
                    RenderPluginsList();
                }
                else
                {
                    TextBlock summary = Ctrl<TextBlock>("TxtPluginSummary");
                    if (summary != null) summary.Text = "插件扫描失败，请点击刷新重试";
                }
            }

            if (_cliActionProc != null && _cliActionProc.HasExited)
            {
                int code = _cliActionProc.ExitCode;
                try { _cliActionProc.Dispose(); } catch { }
                _cliActionProc = null;
                string outMsg = string.Empty;
                if (!string.IsNullOrEmpty(_cliActionOutput) && File.Exists(_cliActionOutput))
                {
                    try { outMsg = File.ReadAllText(_cliActionOutput, Encoding.UTF8).Trim(); } catch { }
                }
                if (code == 0)
                {
                    _theme.ShowPluginToast("完成：" + _cliActionLabel + "\n" + outMsg, false);
                }
                else
                {
                    _theme.ShowPluginToast("执行失败 (" + code + ")：" + outMsg, true);
                }
                StartPluginsScan();
            }
        }

        public void StartPrismCliAction(string cliPath, string actionName, string label)
        {
            if (_cliActionProc != null && !_cliActionProc.HasExited)
            {
                _theme.ShowPluginToast("已有维护任务正在执行，请稍候...", false);
                return;
            }
            string nodePath = RuntimeResolver.FindExecutableInPath("node.exe");
            bool useElectron = false;
            if (string.IsNullOrEmpty(nodePath) && !string.IsNullOrEmpty(_agyExe) && File.Exists(_agyExe))
            {
                nodePath = _agyExe;
                useElectron = true;
            }
            if (string.IsNullOrEmpty(nodePath))
            {
                _theme.ShowPluginToast("未找到 Node.js 或 Antigravity.exe，无法运行 Prism CLI。", true);
                return;
            }

            _cliActionLabel = label;
            string outTxt = Path.Combine(_dataDir, "prism-cli-out.txt");
            try { if (File.Exists(outTxt)) File.Delete(outTxt); } catch { }
            _theme.ShowPluginToast("正在执行：" + label + " ...", false);

            var psi = new ProcessStartInfo();
            psi.FileName = "cmd.exe";
            psi.Arguments = "/s /c \"\"" + nodePath + "\" \"" + cliPath + "\" " + actionName + " > \"" + outTxt + "\" 2>&1\"";
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            if (useElectron)
            {
                psi.EnvironmentVariables["ELECTRON_RUN_AS_NODE"] = "1";
            }
            _cliActionProc = Process.Start(psi);
            _cliActionOutput = outTxt;
        }

        private Border NewBadgeBorder(string text, string bgHex, string bdHex, string fgHex)
        {
            var b = new Border();
            b.Background = ThemeManager.BrushFromHex(bgHex);
            b.BorderBrush = ThemeManager.BrushFromHex(bdHex);
            b.BorderThickness = new Thickness(1);
            b.CornerRadius = new CornerRadius(9);
            b.Padding = new Thickness(8, 2, 8, 2);
            b.Margin = new Thickness(0, 0, 6, 0);
            var tb = new TextBlock();
            tb.Text = text;
            tb.FontSize = 11;
            tb.Foreground = ThemeManager.BrushFromHex(fgHex);
            b.Child = tb;
            return b;
        }

        private Button NewActionButton(string text, bool isPrimary, Action onClick)
        {
            var btn = new Button();
            btn.Content = text;
            if (isPrimary)
            {
                btn.Style = _window.FindResource("PrimaryBtn") as Style;
                btn.Padding = new Thickness(10, 4, 10, 4);
                btn.FontSize = 11.5;
            }
            else
            {
                btn.Style = _window.FindResource("ChipBtn") as Style;
            }
            btn.Margin = new Thickness(0, 0, 6, 0);
            btn.Click += delegate { onClick(); };
            return btn;
        }

        public void RenderPluginsList()
        {
            StackPanel host = Ctrl<StackPanel>("PluginsListHost");
            TextBlock summary = Ctrl<TextBlock>("TxtPluginSummary");
            if (host == null) return;
            host.Children.Clear();

            var tb = _theme.Current.Brushes;
            var sem = _theme.Current.Sem;
            var allPlugins = PluginsData != null ? JsonUtil.GetList(PluginsData, "plugins") : new List<object>();

            if (PluginsData == null || allPlugins.Count == 0)
            {
                if (summary != null)
                {
                    summary.Text = PluginsData != null
                        ? ("共 " + JsonUtil.GetInt(PluginsData, "totalCount", 0) + " 个插件 · Sidecar 在线 " + JsonUtil.GetInt(PluginsData, "onlineSidecarCount", 0) + " 个")
                        : "未检测到插件数据";
                }
                var emptyTb = new TextBlock();
                emptyTb.Text = "当前 ~/.gemini/config/plugins 目录下暂未安装任何插件。";
                emptyTb.Foreground = ThemeManager.BrushFromHex(tb["TextSecondaryBrush"]);
                host.Children.Add(emptyTb);
                return;
            }

            TextBox searchTb = Ctrl<TextBox>("InputPluginSearch");
            string qRaw = searchTb != null ? searchTb.Text.Trim() : string.Empty;
            string q = qRaw.ToLowerInvariant();

            var filtered = new List<Dictionary<string, object>>();
            foreach (object item in allPlugins)
            {
                var p = item as Dictionary<string, object>;
                if (p == null) continue;
                if (q.Length > 0)
                {
                    string hay = (JsonUtil.GetString(p, "displayName", string.Empty) + " "
                        + JsonUtil.GetString(p, "dirName", string.Empty) + " "
                        + JsonUtil.GetString(p, "version", string.Empty) + " "
                        + JsonUtil.GetString(p, "description", string.Empty)).ToLowerInvariant();
                    if (!hay.Contains(q)) continue;
                }
                filtered.Add(p);
            }

            if (summary != null)
            {
                summary.Text = "共 " + JsonUtil.GetInt(PluginsData, "totalCount", 0)
                    + " 个插件 · Sidecar 在线 " + JsonUtil.GetInt(PluginsData, "onlineSidecarCount", 0) + " 个";
            }

            if (filtered.Count == 0)
            {
                var noMatch = new TextBlock();
                noMatch.Text = "没有匹配 \"" + qRaw + "\" 的插件。";
                noMatch.Foreground = ThemeManager.BrushFromHex(tb["TextSecondaryBrush"]);
                host.Children.Add(noMatch);
                return;
            }

            foreach (var p in filtered)
            {
                var card = new Border();
                card.Background = ThemeManager.BrushFromHex(tb["BgCardBrush"]);
                card.BorderBrush = ThemeManager.BrushFromHex(tb["BorderSubtleBrush"]);
                card.BorderThickness = new Thickness(1);
                card.CornerRadius = new CornerRadius(10);
                card.Padding = new Thickness(14, 12, 14, 12);
                card.Margin = new Thickness(0, 0, 0, 10);

                var rootStack = new StackPanel();
                var titlePanel = new WrapPanel();
                titlePanel.Orientation = Orientation.Horizontal;

                var titleTb = new TextBlock();
                titleTb.Text = JsonUtil.GetString(p, "displayName", string.Empty);
                titleTb.FontSize = 14;
                titleTb.FontWeight = FontWeights.SemiBold;
                titleTb.Foreground = ThemeManager.BrushFromHex(tb["TextPrimaryBrush"]);
                titleTb.Margin = new Thickness(0, 0, 8, 0);
                titleTb.VerticalAlignment = VerticalAlignment.Center;
                titlePanel.Children.Add(titleTb);

                string ver = JsonUtil.GetString(p, "version", string.Empty);
                if (!string.IsNullOrEmpty(ver))
                {
                    var verTb = new TextBlock();
                    verTb.Text = "v" + ver;
                    verTb.FontSize = 11.5;
                    verTb.Foreground = ThemeManager.BrushFromHex(tb["TextMutedBrush"]);
                    verTb.Margin = new Thickness(0, 0, 8, 0);
                    verTb.VerticalAlignment = VerticalAlignment.Center;
                    titlePanel.Children.Add(verTb);
                }

                string statusKind = JsonUtil.GetString(p, "statusKind", "enabled");
                if (statusKind == "enabled")
                {
                    titlePanel.Children.Add(NewBadgeBorder("已启用", sem["okBg"], sem["okBd"], sem["okFg"]));
                }
                else if (statusKind == "disabled")
                {
                    titlePanel.Children.Add(NewBadgeBorder("已禁用", sem["mutedBg"], sem["mutedBd"], sem["mutedFg"]));
                }
                else
                {
                    titlePanel.Children.Add(NewBadgeBorder("残余目录", sem["warnBg"], sem["warnBd"], sem["warnFg"]));
                }

                int skillsCount = JsonUtil.GetInt(p, "skillsCount", 0);
                if (skillsCount > 0)
                {
                    titlePanel.Children.Add(NewBadgeBorder(skillsCount + " Skills", sem["infoBg"], sem["infoBd"], sem["infoFg"]));
                }
                if (JsonUtil.GetBool(p, "hasMcp", false))
                {
                    titlePanel.Children.Add(NewBadgeBorder("MCP", sem["mcpBg"], sem["mcpBd"], sem["mcpFg"]));
                }
                if (JsonUtil.GetBool(p, "hasRules", false))
                {
                    titlePanel.Children.Add(NewBadgeBorder("Rules", sem["mutedBg"], sem["mutedBd"], sem["mutedFg"]));
                }

                var sidecar = JsonUtil.GetDict(p, "sidecar");
                bool scOnline = sidecar != null && JsonUtil.GetBool(sidecar, "online", false);
                if (scOnline)
                {
                    string scNote = JsonUtil.GetString(sidecar, "runtimeNote", string.Empty);
                    titlePanel.Children.Add(NewBadgeBorder(string.IsNullOrEmpty(scNote) ? "Sidecar 在线" : scNote, sem["okBg"], sem["okBd"], sem["okFg"]));
                }
                else if (JsonUtil.GetInt(p, "sidecarCount", 0) > 0)
                {
                    titlePanel.Children.Add(NewBadgeBorder("Sidecar 离线", sem["mutedBg"], sem["mutedBd"], sem["mutedFg"]));
                }

                rootStack.Children.Add(titlePanel);

                string desc = JsonUtil.GetString(p, "description", string.Empty);
                if (!string.IsNullOrEmpty(desc))
                {
                    var descTb = new TextBlock();
                    descTb.Text = desc;
                    descTb.FontSize = 12;
                    descTb.Foreground = ThemeManager.BrushFromHex(tb["TextSecondaryBrush"]);
                    descTb.TextWrapping = TextWrapping.Wrap;
                    descTb.Margin = new Thickness(0, 6, 0, 0);
                    rootStack.Children.Add(descTb);
                }

                string warnNote = JsonUtil.GetString(p, "warningNote", string.Empty);
                string extraNote = JsonUtil.GetString(p, "extraNote", string.Empty);
                if (!string.IsNullOrEmpty(warnNote))
                {
                    var wTb = new TextBlock();
                    wTb.Text = "⚠ " + warnNote;
                    wTb.FontSize = 11.5;
                    wTb.Foreground = ThemeManager.BrushFromHex(sem["warnFg"]);
                    wTb.TextWrapping = TextWrapping.Wrap;
                    wTb.Margin = new Thickness(0, 5, 0, 0);
                    rootStack.Children.Add(wTb);
                }
                else if (!string.IsNullOrEmpty(extraNote))
                {
                    var nTb = new TextBlock();
                    nTb.Text = extraNote;
                    nTb.FontSize = 11.5;
                    nTb.Foreground = ThemeManager.BrushFromHex(sem["okFg"]);
                    nTb.Margin = new Thickness(0, 5, 0, 0);
                    rootStack.Children.Add(nTb);
                }

                var actPanel = new WrapPanel();
                actPanel.Margin = new Thickness(0, 10, 0, 0);

                string webUrl = sidecar != null ? JsonUtil.GetString(sidecar, "webUrl", string.Empty) : string.Empty;
                if (!string.IsNullOrEmpty(webUrl))
                {
                    string capturedUrl = webUrl;
                    actPanel.Children.Add(NewActionButton("打开 Web 面板", true, delegate
                    {
                        try { Process.Start(capturedUrl); } catch { }
                    }));
                }

                var prism = JsonUtil.GetDict(p, "prismInfo");
                string prismCli = prism != null ? JsonUtil.GetString(prism, "cliPath", string.Empty) : string.Empty;
                if (!string.IsNullOrEmpty(prismCli))
                {
                    string capturedCli = prismCli;
                    bool tripped = JsonUtil.GetString(prism, "canaryState", string.Empty) == "tripped";
                    actPanel.Children.Add(NewActionButton("修复皮肤 (Reset Canary)", tripped, delegate
                    {
                        StartPrismCliAction(capturedCli, "reset-canary", "Wallpaper Prism Canary 重置");
                    }));
                    actPanel.Children.Add(NewActionButton("唤醒皮肤", false, delegate
                    {
                        StartPrismCliAction(capturedCli, "wake", "唤醒 Wallpaper Prism 皮肤");
                    }));
                }

                string scLog = sidecar != null ? JsonUtil.GetString(sidecar, "logPath", string.Empty) : string.Empty;
                if (!string.IsNullOrEmpty(scLog))
                {
                    string capturedLog = scLog;
                    actPanel.Children.Add(NewActionButton("Sidecar 日志", false, delegate
                    {
                        try { Process.Start("notepad.exe", NativeMethods.QuoteArg(capturedLog)); } catch { }
                    }));
                }

                string pluginPath = JsonUtil.GetString(p, "path", string.Empty);
                if (!string.IsNullOrEmpty(pluginPath))
                {
                    string capturedDir = pluginPath;
                    actPanel.Children.Add(NewActionButton("打开插件目录", false, delegate
                    {
                        try { Process.Start("explorer.exe", NativeMethods.QuoteArg(capturedDir)); } catch { }
                    }));
                }

                string pDataDir = sidecar != null ? JsonUtil.GetString(sidecar, "pluginDataDir", string.Empty) : string.Empty;
                if (!string.IsNullOrEmpty(pDataDir))
                {
                    string capturedPData = pDataDir;
                    actPanel.Children.Add(NewActionButton("plugin_data", false, delegate
                    {
                        try { Process.Start("explorer.exe", NativeMethods.QuoteArg(capturedPData)); } catch { }
                    }));
                }

                string sDataDir = sidecar != null ? JsonUtil.GetString(sidecar, "sidecarDataDir", string.Empty) : string.Empty;
                if (!string.IsNullOrEmpty(sDataDir))
                {
                    string capturedSData = sDataDir;
                    actPanel.Children.Add(NewActionButton("sidecar_data", false, delegate
                    {
                        try { Process.Start("explorer.exe", NativeMethods.QuoteArg(capturedSData)); } catch { }
                    }));
                }

                rootStack.Children.Add(actPanel);
                card.Child = rootStack;
                host.Children.Add(card);
            }
        }
    }
}
