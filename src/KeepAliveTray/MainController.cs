using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Management;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;
using System.Windows.Threading;
using System.Xml;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace KeepAliveTray
{
    public sealed class MainController : IDisposable
    {
        private static readonly string[] ControlNames = new[]
        {
            "StatusBadge", "StatusDot", "StatusBadgeText", "BtnMin", "BtnClose",
            "TabBtnOverview", "TabBtnPlugins", "TabBtnLogs", "HeroToast",
            "BtnThemeSky", "BtnThemeWarm", "BtnThemeMint", "BtnThemeLavender", "BtnThemeSlate", "TxtThemeName",
            "PageOverview", "PagePlugins", "PageLogs",
            "HeroDot", "HeroTitle", "HeroSubTitle", "HeroAgyStatus",
            "BtnLaunchAgy", "BtnRestartProxy", "BtnToggleProxy",
            "StatPingValue", "StatPingSub", "SparkCanvas", "PingSparkline",
            "StatReqValue", "StatReqSub", "StatReconnectSub",
            "StatUpstreamDot", "StatUpstreamValue", "StatUpstreamSub", "BtnTestUpstream",
            "StatGatewayValue", "StatGatewaySub", "StatOriginSub",
            "InputPort", "InputPingSec", "InputUpstream",
            "BtnPing10", "BtnPing15", "BtnPing20", "BtnUpAuto", "BtnUp7897", "BtnUpDirect", "BtnSaveApply",
            "ChkInjectUpstreamEnv", "ChkAutoExitWithAgy", "ChkAutoStartTray", "BtnCreateShortcuts", "BtnOpenDataDir", "BtnOpenScriptDir",
            "TxtPluginSummary", "InputPluginSearch", "BtnRefreshPlugins", "BtnOpenPluginsDir", "BtnOpenPluginDataDir",
            "PluginToastBorder", "PluginToastText", "PluginsListHost",
            "BtnLogFilterAll", "BtnLogFilterPing", "BtnLogFilterReq", "BtnLogFilterErr",
            "ChkLogAutoScroll", "BtnClearLogView", "BtnOpenLogFile", "TxtLogViewer"
        };

        private readonly LaunchOptions _opts;
        private readonly string _exePath;
        private readonly string _baseDir;
        private readonly string _dataDir;
        private readonly string _caCertPath;
        private readonly string _logPath;
        private readonly string _statePath;
        private readonly string _settingsPath;
        private readonly string _sessionPath;
        private readonly string _pluginsCachePath;

        private AppConfig _config;
        private string _agyExe;
        private EngineRuntime _runtime;

        private Mutex _mutex;
        private EventWaitHandle _evtOpenUI;
        private EventWaitHandle _evtLaunchAgy;

        private Application _wpfApp;
        private Window _window;
        private readonly Dictionary<string, object> _ui = new Dictionary<string, object>(StringComparer.Ordinal);
        private ThemeManager _theme;
        private PluginsController _plugins;

        private Forms.NotifyIcon _notifyIcon;
        private Icon _trayIconObj;
        private Forms.ToolStripMenuItem _itemStatus;

        private NativeMethods.ChildProcessJob _proxyJob;
        private Process _proxyProc;
        private DispatcherTimer _timer;

        private bool _uiReady;
        private bool _shuttingDown;
        private bool _exitNotified;
        private bool _hideTipShown;
        private bool _hasObservedAgyRunning;
        private DateTime? _agyMissingSinceUtc;
        private bool _launchingAgy;
        private int _managedAgyPid;
        private DateTime? _managedLaunchUtc;
        private string _managedUpstreamEnvUrl = string.Empty;
        private string _activeTab = "overview";
        private string _logFilter = "all";
        private long _lastLogSize = -1L;
        private DateTime _lastLogMtime = DateTime.MinValue;
        private long _logClearOffset = 0L;
        private int _tickCount;

        public MainController(LaunchOptions opts)
        {
            _opts = opts;
            _exePath = Assembly.GetExecutingAssembly().Location;
            _baseDir = AppDomain.CurrentDomain.BaseDirectory;

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _dataDir = !string.IsNullOrEmpty(localAppData)
                ? Path.Combine(localAppData, "AntigravityH2KeepAlive")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".antigravity-h2-keepalive", "AntigravityH2KeepAlive");
            Directory.CreateDirectory(_dataDir);

            string suffix = string.IsNullOrEmpty(_opts.InstanceSuffix) ? string.Empty : ("-" + _opts.InstanceSuffix);
            _caCertPath = Path.Combine(_dataDir, "certs", "ca_cert.pem");
            _logPath = Path.Combine(_dataDir, "proxy" + suffix + ".log");
            _statePath = Path.Combine(_dataDir, "telemetry" + suffix + ".json");
            _settingsPath = Path.Combine(_dataDir, "ui-settings" + suffix + ".json");
            _sessionPath = Path.Combine(_dataDir, "launcher-session.json");
            _pluginsCachePath = Path.Combine(_dataDir, "plugins-cache" + suffix + ".json");
        }

        public int Run()
        {
            if (_opts.InstallShortcutsOnly)
            {
                string agy = RuntimeResolver.FindAntigravityExe();
                var created = InstallKeepAliveShortcuts(agy);
                Console.WriteLine(string.Join(Environment.NewLine, created.ToArray()));
                return 0;
            }

            _config = AppConfig.Load(_settingsPath, _opts.Port);
            if (_opts.AutoExitGraceSec >= 2 && _opts.AutoExitGraceSec <= 300)
            {
                _config.AutoExitGraceSec = _opts.AutoExitGraceSec;
            }
            _agyExe = RuntimeResolver.FindAntigravityExe();

            if (_opts.SelfTestUi)
            {
                return RunUiSelfTest();
            }

            // Single-instance IPC (compatible with previous launcher events)
            string sfx = _opts.InstanceSuffix ?? string.Empty;
            string mutexName = "Local\\AntigravityH2KeepAliveTrayV2" + sfx;
            string evtOpenName = "Local\\AntigravityH2KeepAlive_V2_OpenUI" + sfx;
            string evtLaunchName = "Local\\AntigravityH2KeepAlive_V2_LaunchAgy" + sfx;

            bool createdNew;
            _mutex = new Mutex(true, mutexName, out createdNew);
            if (!createdNew)
            {
                SignalExistingInstance(evtOpenName, evtLaunchName);
                return 0;
            }

            _evtOpenUI = new EventWaitHandle(false, EventResetMode.AutoReset, evtOpenName);
            _evtLaunchAgy = new EventWaitHandle(false, EventResetMode.AutoReset, evtLaunchName);

            _runtime = RuntimeResolver.ResolveEngineRuntime(_dataDir, _agyExe);
            if (_runtime == null)
            {
                Forms.MessageBox.Show(
                    "未找到内置引擎 (engine\\h2-engine.exe)，也未检测到本机 node.exe 或 Antigravity.exe。\n\n请下载 Standalone 零依赖绿色版，或安装 Node.js 后重试。",
                    "Antigravity HTTP/2 保活控制台",
                    Forms.MessageBoxButtons.OK,
                    Forms.MessageBoxIcon.Error);
                return 1;
            }

            _proxyJob = new NativeMethods.ChildProcessJob();
            LoadPreviousSession();
            InitWpfWindow();
            InitTrayIcon();
            WireEvents();

            // Startup sequence
            _theme.ApplyTheme(_config.Theme, _config, _settingsPath, _activeTab, _logFilter, false, true, null);

            StartProxyResult startRes = StartProxyProcess();
            UpdateUpstreamProbe();
            RefreshAllStatus();
            UpdateAutoExitWatch();

            _timer = new DispatcherTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(350);
            _timer.Tick += OnTimerTick;
            _timer.Start();

            if (!startRes.Ok)
            {
                if (startRes.Reason == "PortInUse")
                {
                    if (_opts.OpenPanel || !_opts.NoAutoLaunch) ShowControlPanel();
                    _theme.ShowHeroToast("检测到 127.0.0.1:" + _config.Port + " 已有保活代理运行，已切换至实时监控模式", "info");
                }
                else
                {
                    ShowControlPanel();
                    _theme.ShowHeroToast("后台代理启动失败 (" + startRes.Reason + ")，请切换到「实时日志」查看", "err");
                }
            }
            else
            {
                if (_opts.OpenPanel)
                {
                    ShowControlPanel();
                }
                else if (!_opts.NoAutoLaunch)
                {
                    bool launched = LaunchAntigravityWithKeepAlive(_agyExe, _config.Port, _caCertPath, false);
                    if (launched)
                    {
                        _notifyIcon.ShowBalloonTip(
                            2600,
                            "Antigravity H2 保活已开启",
                            "正在托盘监听 127.0.0.1:" + _config.Port + "，双击图标可打开控制面板。",
                            Forms.ToolTipIcon.Info);
                    }
                    RefreshAllStatus();
                }
            }

            try
            {
                _wpfApp.Run();
            }
            finally
            {
                ShutdownResources();
            }
            return 0;
        }

        private int RunUiSelfTest()
        {
            _runtime = RuntimeResolver.ResolveEngineRuntime(_dataDir, _agyExe);
            InitWpfWindow();
            var missing = new List<string>();
            foreach (string name in ControlNames)
            {
                if (!_ui.ContainsKey(name) || _ui[name] == null) missing.Add(name);
            }
            if (missing.Count > 0)
            {
                Console.Error.WriteLine("MISSING_CONTROLS=" + string.Join(",", missing.ToArray()));
                return 2;
            }
            foreach (string th in new[] { "light-sky", "light-warm", "light-mint", "light-lavender", "dark-slate" })
            {
                _theme.ApplyTheme(th, _config, _settingsPath, _activeTab, _logFilter, false, true, null);
            }
            UpdateUpstreamProbe();
            string rtMode = _runtime != null ? _runtime.Mode : "none";
            Console.WriteLine("UI_SELF_TEST_OK controls=" + ControlNames.Length + " runtime=" + rtMode);
            return 0;
        }

        private void SignalExistingInstance(string evtOpenName, string evtLaunchName)
        {
            EventWaitHandle h = null;
            try
            {
                if (_opts.OpenPanel)
                {
                    if (EventWaitHandle.TryOpenExisting(evtOpenName, out h)) h.Set();
                    return;
                }
                Process[] agy = Process.GetProcessesByName("Antigravity");
                bool anyAgy = agy.Length > 0;
                foreach (Process p in agy) p.Dispose();
                if (!anyAgy && EventWaitHandle.TryOpenExisting(evtLaunchName, out h))
                {
                    h.Set();
                }
                else if (EventWaitHandle.TryOpenExisting(evtOpenName, out h))
                {
                    h.Set();
                }
            }
            finally
            {
                if (h != null) h.Dispose();
            }
        }

        private void LoadPreviousSession()
        {
            var prev = JsonUtil.ReadDictionary(_sessionPath);
            if (prev == null) return;
            string dtStr = JsonUtil.GetString(prev, "launchedAtUtc", string.Empty);
            if (!string.IsNullOrEmpty(dtStr))
            {
                DateTime parsed;
                if (DateTime.TryParse(dtStr, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out parsed))
                {
                    _managedLaunchUtc = parsed.ToUniversalTime();
                    _managedAgyPid = JsonUtil.GetInt(prev, "agyPid", 0);
                    _managedUpstreamEnvUrl = JsonUtil.GetString(prev, "upstreamEnvUrl", string.Empty);
                }
            }
        }

        private void InitWpfWindow()
        {
            _wpfApp = Application.Current ?? new Application();
            _wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            string xamlText = RuntimeResolver.ReadEmbeddedText("panel.xaml");
            if (string.IsNullOrEmpty(xamlText))
            {
                string fallback = Path.Combine(_baseDir, "tray", "panel.xaml");
                xamlText = File.ReadAllText(fallback, Encoding.UTF8);
            }

            using (var sr = new StringReader(xamlText))
            using (var xr = XmlReader.Create(sr))
            {
                _window = (Window)XamlReader.Load(xr);
            }

            _window.SourceInitialized += delegate
            {
                bool isDark = _theme != null && _theme.Current != null && _theme.Current.IsDark;
                if (_theme != null) _theme.SetDwmThemeMode(isDark);
            };

            // Load crisp app icon (prefer embedded EXE icon, fallback to Antigravity icon)
            try
            {
                _trayIconObj = Icon.ExtractAssociatedIcon(_exePath);
            }
            catch { }
            if (_trayIconObj == null && !string.IsNullOrEmpty(_agyExe) && File.Exists(_agyExe))
            {
                try { _trayIconObj = Icon.ExtractAssociatedIcon(_agyExe); } catch { }
            }
            if (_trayIconObj == null) _trayIconObj = SystemIcons.Shield;

            try
            {
                BitmapSource bmp = Imaging.CreateBitmapSourceFromHIcon(
                    _trayIconObj.Handle,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                _window.Icon = bmp;
            }
            catch { }

            foreach (string name in ControlNames)
            {
                _ui[name] = _window.FindName(name);
            }

            Button btnDir = Ctrl<Button>("BtnOpenScriptDir");
            if (btnDir != null) btnDir.Content = "程序目录";

            _theme = new ThemeManager(_window, _ui);
            _plugins = new PluginsController(
                _window,
                _ui,
                _theme,
                _runtime,
                _agyExe,
                _dataDir,
                _pluginsCachePath);
        }

        private void InitTrayIcon()
        {
            _notifyIcon = new Forms.NotifyIcon();
            _notifyIcon.Icon = _trayIconObj;
            _notifyIcon.Text = "Antigravity H2 保活 (127.0.0.1:" + _config.Port + ")";
            _notifyIcon.Visible = true;

            var menu = new Forms.ContextMenuStrip();
            _itemStatus = new Forms.ToolStripMenuItem("状态：正在初始化...");
            _itemStatus.Enabled = false;
            var itemOpenUI = new Forms.ToolStripMenuItem("打开控制台面板");
            itemOpenUI.Font = new Font(itemOpenUI.Font, System.Drawing.FontStyle.Bold);
            var itemLaunch = new Forms.ToolStripMenuItem("启动 / 重启 Antigravity");
            var itemOpenLog = new Forms.ToolStripMenuItem("查看运行日志 (proxy.log)");
            var itemRestartProxy = new Forms.ToolStripMenuItem("重启保活代理");
            var itemExit = new Forms.ToolStripMenuItem("退出保活代理");

            menu.Items.Add(_itemStatus);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(itemOpenUI);
            menu.Items.Add(itemLaunch);
            menu.Items.Add(itemOpenLog);
            menu.Items.Add(itemRestartProxy);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(itemExit);
            _notifyIcon.ContextMenuStrip = menu;

            _notifyIcon.DoubleClick += delegate { ShowControlPanel(); };
            itemOpenUI.Click += delegate { ShowControlPanel(); };
            itemLaunch.Click += delegate
            {
                string exe = !string.IsNullOrEmpty(_agyExe) ? _agyExe : RuntimeResolver.FindAntigravityExe();
                LaunchAntigravityWithKeepAlive(exe, _config.Port, _caCertPath, false);
                RefreshAllStatus();
            };
            itemOpenLog.Click += delegate { OpenLogFile(); };
            itemRestartProxy.Click += delegate
            {
                StartProxyResult res = StartProxyProcess();
                RefreshAllStatus();
                if (res.Ok)
                {
                    _notifyIcon.ShowBalloonTip(2000, "Antigravity H2 保活", "代理已重启监听 127.0.0.1:" + _config.Port, Forms.ToolTipIcon.Info);
                }
                else
                {
                    _notifyIcon.ShowBalloonTip(3000, "Antigravity H2 保活", "代理重启失败，请打开控制台查看日志。", Forms.ToolTipIcon.Error);
                }
            };
            itemExit.Click += delegate
            {
                InvokeGracefulTrayExit();
            };
        }

        private void WireEvents()
        {
            _uiReady = false;
            SetTextBox("InputPort", _config.Port.ToString(CultureInfo.InvariantCulture));
            SetTextBox("InputPingSec", _config.PingSec.ToString(CultureInfo.InvariantCulture));
            SetTextBox("InputUpstream", _config.Upstream);
            SetCheckBox("ChkInjectUpstreamEnv", _config.InjectUpstreamEnv);
            SetCheckBox("ChkAutoExitWithAgy", _config.AutoExitWithAgy);
            SetCheckBox("ChkAutoStartTray", TestAutoStartEnabled());
            _uiReady = true;

            BindClick("BtnMin", delegate { _window.WindowState = WindowState.Minimized; });
            BindClick("BtnClose", delegate { _window.Close(); });
            _window.Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                if (!_shuttingDown)
                {
                    e.Cancel = true;
                    _window.Hide();
                    if (!_hideTipShown)
                    {
                        _hideTipShown = true;
                        _notifyIcon.ShowBalloonTip(
                            2200,
                            "Antigravity H2 保活仍在后台运行",
                            "窗口已隐藏到系统托盘，双击托盘图标可随时打开控制面板。",
                            Forms.ToolTipIcon.Info);
                    }
                }
            };

            BindClick("TabBtnOverview", delegate { SwitchTab("overview"); });
            BindClick("TabBtnPlugins", delegate { SwitchTab("plugins"); });
            BindClick("TabBtnLogs", delegate { SwitchTab("logs"); });

            // Theme buttons
            Action refreshAll = delegate
            {
                UpdateUpstreamProbe();
                RefreshAllStatus();
                if (_plugins.PluginsData != null) _plugins.RenderPluginsList();
            };
            BindClick("BtnThemeSky", delegate { _theme.ApplyTheme("light-sky", _config, _settingsPath, _activeTab, _logFilter, true, false, refreshAll); });
            BindClick("BtnThemeWarm", delegate { _theme.ApplyTheme("light-warm", _config, _settingsPath, _activeTab, _logFilter, true, false, refreshAll); });
            BindClick("BtnThemeMint", delegate { _theme.ApplyTheme("light-mint", _config, _settingsPath, _activeTab, _logFilter, true, false, refreshAll); });
            BindClick("BtnThemeLavender", delegate { _theme.ApplyTheme("light-lavender", _config, _settingsPath, _activeTab, _logFilter, true, false, refreshAll); });
            BindClick("BtnThemeSlate", delegate { _theme.ApplyTheme("dark-slate", _config, _settingsPath, _activeTab, _logFilter, true, false, refreshAll); });

            // Overview controls
            BindClick("BtnLaunchAgy", delegate
            {
                string exe = !string.IsNullOrEmpty(_agyExe) ? _agyExe : RuntimeResolver.FindAntigravityExe();
                if (LaunchAntigravityWithKeepAlive(exe, _config.Port, _caCertPath, false))
                {
                    if (!string.IsNullOrEmpty(_managedUpstreamEnvUrl))
                    {
                        _theme.ShowHeroToast("已拉起 Antigravity（H2 保活 + 已同步上游环境代理 " + _managedUpstreamEnvUrl + "）", "ok");
                    }
                    else
                    {
                        _theme.ShowHeroToast("已拉起 Antigravity 并注入 HTTP/2 保活网关", "ok");
                    }
                }
                RefreshAllStatus();
            });

            BindClick("BtnRestartProxy", delegate
            {
                StartProxyResult res = InvokeStartOrTakeoverProxy();
                if (res == null) return;
                if (res.Ok) _theme.ShowHeroToast("保活代理已重启，监听 127.0.0.1:" + _config.Port, "ok");
                else _theme.ShowHeroToast("代理重启失败 (" + res.Reason + ")，请查看日志", "err");
                RefreshAllStatus();
                UpdateUpstreamProbe();
            });

            BindClick("BtnToggleProxy", delegate
            {
                bool isRunning = _proxyProc != null && !_proxyProc.HasExited;
                if (isRunning)
                {
                    StopProxyProcess();
                    _theme.ShowHeroToast("后台保活代理已停止", "warn");
                }
                else
                {
                    StartProxyResult res = InvokeStartOrTakeoverProxy();
                    if (res == null) return;
                    if (res.Ok) _theme.ShowHeroToast("保活代理已运行，监听 127.0.0.1:" + _config.Port, "ok");
                    else _theme.ShowHeroToast("代理启动失败 (" + res.Reason + ")", "err");
                }
                RefreshAllStatus();
            });

            BindClick("BtnTestUpstream", delegate
            {
                UpdateUpstreamProbe();
                _theme.ShowHeroToast("已刷新上游代理连通性检测", "info");
            });

            BindClick("BtnPing10", delegate { SetTextBox("InputPingSec", "10"); });
            BindClick("BtnPing15", delegate { SetTextBox("InputPingSec", "15"); });
            BindClick("BtnPing20", delegate { SetTextBox("InputPingSec", "20"); });
            BindClick("BtnUpAuto", delegate { SetTextBox("InputUpstream", "auto"); });
            BindClick("BtnUp7897", delegate { SetTextBox("InputUpstream", "http://127.0.0.1:7897"); });
            BindClick("BtnUpDirect", delegate { SetTextBox("InputUpstream", "direct"); });

            BindClick("BtnSaveApply", SaveAndApplyAntigravitySettings);

            CheckBox chkUp = Ctrl<CheckBox>("ChkInjectUpstreamEnv");
            if (chkUp != null)
            {
                RoutedEventHandler onToggleUp = delegate
                {
                    if (!_uiReady) return;
                    bool on = chkUp.IsChecked == true;
                    _config.InjectUpstreamEnv = on;
                    _config.Save(_settingsPath);
                    _theme.ShowHeroToast(
                        on ? "已开启：下次拉起 Antigravity 时同步注入连通的上游代理环境变量（重启 IDE 后生效）"
                           : "已关闭：启动 Antigravity 时仅注入 H2 保活网关（重启 IDE 后生效）",
                        on ? "ok" : "info");
                };
                chkUp.Checked += onToggleUp;
                chkUp.Unchecked += onToggleUp;
            }

            CheckBox chkAutoExit = Ctrl<CheckBox>("ChkAutoExitWithAgy");
            if (chkAutoExit != null)
            {
                RoutedEventHandler onToggleAutoExit = delegate
                {
                    if (!_uiReady) return;
                    bool on = chkAutoExit.IsChecked == true;
                    _config.AutoExitWithAgy = on;
                    _agyMissingSinceUtc = null;
                    _config.Save(_settingsPath);
                    _theme.ShowHeroToast(
                        on ? ("已开启：关闭 Antigravity 并缓冲 " + _config.AutoExitGraceSec + " 秒后自动退出保活（更新期间自动冻结）")
                           : "已关闭：关闭 Antigravity 后保活代理将继续驻留托盘",
                        on ? "ok" : "info");
                };
                chkAutoExit.Checked += onToggleAutoExit;
                chkAutoExit.Unchecked += onToggleAutoExit;
            }

            CheckBox chkAuto = Ctrl<CheckBox>("ChkAutoStartTray");
            if (chkAuto != null)
            {
                RoutedEventHandler onToggleAuto = delegate
                {
                    if (!_uiReady) return;
                    bool on = chkAuto.IsChecked == true;
                    SetAutoStartEnabled(on);
                    _theme.ShowHeroToast(on ? "已开启：Windows 登录后静默驻留托盘保活" : "已关闭开机自启", on ? "ok" : "info");
                };
                chkAuto.Checked += onToggleAuto;
                chkAuto.Unchecked += onToggleAuto;
            }

            BindClick("BtnCreateShortcuts", delegate
            {
                string exe = !string.IsNullOrEmpty(_agyExe) ? _agyExe : RuntimeResolver.FindAntigravityExe();
                var paths = InstallKeepAliveShortcuts(exe);
                _theme.ShowHeroToast("已创建/更新桌面与开始菜单快捷方式 (" + paths.Count + " 个)", "ok");
            });
            BindClick("BtnOpenDataDir", delegate { try { Process.Start("explorer.exe", NativeMethods.QuoteArg(_dataDir)); } catch { } });
            BindClick("BtnOpenScriptDir", delegate { try { Process.Start("explorer.exe", NativeMethods.QuoteArg(_baseDir)); } catch { } });

            // Plugins
            BindClick("BtnRefreshPlugins", delegate { _plugins.StartPluginsScan(); });
            TextBox searchTb = Ctrl<TextBox>("InputPluginSearch");
            if (searchTb != null) searchTb.TextChanged += delegate { _plugins.RenderPluginsList(); };
            BindClick("BtnOpenPluginsDir", delegate
            {
                string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "config", "plugins");
                if (Directory.Exists(p)) Process.Start("explorer.exe", NativeMethods.QuoteArg(p));
                else _theme.ShowPluginToast("目录尚未创建：" + p, false);
            });
            BindClick("BtnOpenPluginDataDir", delegate
            {
                string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "antigravity", "plugin_data");
                if (Directory.Exists(p)) Process.Start("explorer.exe", NativeMethods.QuoteArg(p));
                else _theme.ShowPluginToast("目录尚未创建：" + p, false);
            });

            // Logs
            BindClick("BtnLogFilterAll", delegate { SetLogFilter("all"); });
            BindClick("BtnLogFilterPing", delegate { SetLogFilter("ping"); });
            BindClick("BtnLogFilterReq", delegate { SetLogFilter("req"); });
            BindClick("BtnLogFilterErr", delegate { SetLogFilter("err"); });
            BindClick("BtnClearLogView", delegate
            {
                if (File.Exists(_logPath)) _logClearOffset = new FileInfo(_logPath).Length;
                SetTextBox("TxtLogViewer", string.Empty);
            });
            BindClick("BtnOpenLogFile", OpenLogFile);
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            if (_shuttingDown) return;
            _tickCount++;

            if (_evtOpenUI != null && _evtOpenUI.WaitOne(0)) ShowControlPanel();
            if (_evtLaunchAgy != null && _evtLaunchAgy.WaitOne(0))
            {
                string exe = !string.IsNullOrEmpty(_agyExe) ? _agyExe : RuntimeResolver.FindAntigravityExe();
                LaunchAntigravityWithKeepAlive(exe, _config.Port, _caCertPath, false);
                RefreshAllStatus();
            }

            _plugins.PollAsyncJobs();

            bool shouldPoll = _window.IsVisible ? (_tickCount % 3 == 0) : (_tickCount % 6 == 0);
            if (shouldPoll)
            {
                RefreshAllStatus();
                if (_window.IsVisible && _activeTab == "logs")
                {
                    RefreshLogViewer(false);
                }
            }
            if (shouldPoll || (_agyMissingSinceUtc.HasValue && _tickCount % 3 == 0))
            {
                UpdateAutoExitWatch();
            }
        }

        private void InvokeGracefulTrayExit()
        {
            if (_shuttingDown) return;
            _shuttingDown = true;
            if (_timer != null) { try { _timer.Stop(); } catch { } }
            StopProxyProcess();
            if (_notifyIcon != null) { try { _notifyIcon.Visible = false; } catch { } }
            if (_window != null) { try { _window.Close(); } catch { } }
            if (_wpfApp != null) { try { _wpfApp.Shutdown(); } catch { } }
        }

        private bool TestAntigravityUpdaterRunning()
        {
            if (!string.IsNullOrEmpty(_opts.WatchUpdaterProcessName))
            {
                Process[] customUpd = Process.GetProcessesByName(_opts.WatchUpdaterProcessName);
                bool anyCustom = customUpd.Length > 0;
                foreach (Process p in customUpd) p.Dispose();
                if (anyCustom) return true;
            }
            string[] directNames = new[] { "Antigravity-x64", "AntigravitySetup", "Uninstall Antigravity" };
            foreach (string dn in directNames)
            {
                Process[] hits = Process.GetProcessesByName(dn);
                bool any = hits.Length > 0;
                foreach (Process p in hits) p.Dispose();
                if (any) return true;
            }
            string[] pathCheckedNames = new[] { "installer", "Au_", "elevate" };
            foreach (string pn in pathCheckedNames)
            {
                Process[] cands = Process.GetProcessesByName(pn);
                bool matched = false;
                try
                {
                    foreach (Process p in cands)
                    {
                        try
                        {
                            string exePath = p.MainModule != null ? p.MainModule.FileName : string.Empty;
                            if (!string.IsNullOrEmpty(exePath) &&
                                (exePath.IndexOf("antigravity-updater", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 exePath.IndexOf("\\antigravity\\", StringComparison.OrdinalIgnoreCase) >= 0))
                            {
                                matched = true;
                                break;
                            }
                        }
                        catch { }
                    }
                }
                finally
                {
                    foreach (Process p in cands) p.Dispose();
                }
                if (matched) return true;
            }
            return false;
        }

        private void UpdateAutoExitWatch()
        {
            if (_shuttingDown) return;
            string watchName = !string.IsNullOrEmpty(_opts.WatchProcessName) ? _opts.WatchProcessName : "Antigravity";
            Process[] procs = Process.GetProcessesByName(watchName);
            bool anyRunning = procs.Length > 0;
            foreach (Process p in procs) p.Dispose();

            if (anyRunning)
            {
                _hasObservedAgyRunning = true;
                _agyMissingSinceUtc = null;
                return;
            }
            if (_launchingAgy || !_hasObservedAgyRunning || !_config.AutoExitWithAgy)
            {
                _agyMissingSinceUtc = null;
                return;
            }
            if (TestAntigravityUpdaterRunning())
            {
                _agyMissingSinceUtc = null;
                SetTrayStatus("状态：客户端更新中（暂停自动退出）", "检测到 Antigravity 正在更新，已暂停自动退出...");
                SetTextBlock("HeroAgyStatus", "Antigravity 客户端：正在安装更新（保活代理保持待命，更新后无缝续接）");
                return;
            }
            DateTime nowUtc = DateTime.UtcNow;
            if (!_agyMissingSinceUtc.HasValue)
            {
                _agyMissingSinceUtc = nowUtc;
            }
            int graceSec = Math.Max(2, _config.AutoExitGraceSec);
            double elapsed = (nowUtc - _agyMissingSinceUtc.Value).TotalSeconds;
            int remain = (int)Math.Ceiling(graceSec - elapsed);
            if (remain <= 0)
            {
                InvokeGracefulTrayExit();
                return;
            }
            SetTrayStatus("状态：IDE 已关闭（" + remain + "s 后自动退出）", "Antigravity 已关闭，" + remain + "s 后自动退出保活...");
            SetTextBlock("HeroAgyStatus", "Antigravity 客户端：已关闭（" + remain + " 秒后自动退出保活代理...）");
        }

        private void SwitchTab(string tabName)
        {
            _activeTab = tabName;
            SetVisibility("PageOverview", tabName == "overview");
            SetVisibility("PagePlugins", tabName == "plugins");
            SetVisibility("PageLogs", tabName == "logs");

            _theme.UpdateTabButtonsAppearance(tabName);
            if (tabName == "plugins" && _plugins.PluginsData == null && !_plugins.ScanBusy)
            {
                _plugins.StartPluginsScan();
            }
            if (tabName == "logs")
            {
                RefreshLogViewer(true);
            }
        }

        private void ShowControlPanel()
        {
            if (!_window.IsVisible) _window.Show();
            if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
            _window.Activate();
            _window.Topmost = true;
            _window.Topmost = false;
            _window.Focus();
            RefreshAllStatus();
            if (_activeTab == "plugins") _plugins.StartPluginsScan();
            else if (_activeTab == "logs") RefreshLogViewer(true);
        }

        private void SaveAndApplyAntigravitySettings()
        {
            int newPort;
            if (!int.TryParse(GetTextBox("InputPort").Trim(), out newPort) || newPort < 1024 || newPort > 65535)
            {
                _theme.ShowHeroToast("端口号无效，请输入 1024~65535", "err");
                return;
            }
            int newPing;
            if (!int.TryParse(GetTextBox("InputPingSec").Trim(), out newPing) || newPing < 5 || newPing > 120)
            {
                _theme.ShowHeroToast("心跳间隔需为 5~120 秒", "err");
                return;
            }
            string newUp = GetTextBox("InputUpstream").Trim();
            if (newUp.Length == 0) newUp = "auto";

            var t = ProxyTelemetry.FromDict(JsonUtil.ReadDictionary(_statePath));
            if (t != null && t.ActiveStreams > 0 && _proxyProc != null && !_proxyProc.HasExited)
            {
                var ans = Forms.MessageBox.Show(
                    "当前有 " + t.ActiveStreams + " 条 AI 流正在输出，重启代理将中断该流。确认立即应用设置并重启代理？",
                    "Antigravity HTTP/2 保活控制台",
                    Forms.MessageBoxButtons.YesNo,
                    Forms.MessageBoxIcon.Warning);
                if (ans != Forms.DialogResult.Yes) return;
            }

            bool portChanged = newPort != _config.Port;
            _config.Port = newPort;
            _config.PingSec = newPing;
            _config.Upstream = newUp;
            _config.Save(_settingsPath);

            StartProxyResult res = InvokeStartOrTakeoverProxy();
            UpdateUpstreamProbe();
            RefreshAllStatus();
            if (res == null)
            {
                _theme.ShowHeroToast("设置已保存（未立即重启外部代理）", "info");
            }
            else if (res.Ok)
            {
                if (portChanged) _theme.ShowHeroToast("设置已应用，端口已切换为 " + newPort + "（请重启 Antigravity 生效）", "warn");
                else _theme.ShowHeroToast("设置已保存并重启代理生效（心跳 " + newPing + "s）", "ok");
            }
            else
            {
                _theme.ShowHeroToast("设置已保存但代理启动失败 (" + res.Reason + ")", "err");
            }
        }

        private StartProxyResult InvokeStartOrTakeoverProxy()
        {
            int pPort = _config.Port;
            bool isOwnRunning = _proxyProc != null && !_proxyProc.HasExited;
            if (!isOwnRunning && RuntimeResolver.TestLocalPortOpen("127.0.0.1", pPort, 150))
            {
                var ans = Forms.MessageBox.Show(
                    "端口 127.0.0.1:" + pPort + " 当前正由旧版托盘或命令行窗口托管。\n\n接管会重启后台代理（正在生成中的长流会中断），是否立即由新版控制台接管？",
                    "Antigravity HTTP/2 保活控制台",
                    Forms.MessageBoxButtons.YesNo,
                    Forms.MessageBoxIcon.Question);
                if (ans != Forms.DialogResult.Yes) return null;
                if (!StopExternalLegacyKeepAlive(pPort)) return new StartProxyResult(false, "PortStillBusy");
            }
            StopProxyProcess();
            return StartProxyProcess();
        }

        private void StopProxyProcess()
        {
            Process proc = _proxyProc;
            _proxyProc = null;
            if (proc != null)
            {
                try
                {
                    if (!proc.HasExited)
                    {
                        proc.Kill();
                        proc.WaitForExit(3000);
                    }
                }
                catch { }
                try { proc.Dispose(); } catch { }
            }
        }

        private StartProxyResult StartProxyProcess()
        {
            StopProxyProcess();
            _exitNotified = false;
            _logClearOffset = 0L;
            _lastLogSize = -1L;

            int pPort = _config.Port;
            int pPing = _config.PingSec;
            string pUp = string.IsNullOrEmpty(_config.Upstream) ? "auto" : _config.Upstream;

            if (RuntimeResolver.TestLocalPortOpen("127.0.0.1", pPort, 220))
            {
                return new StartProxyResult(false, "PortInUse");
            }

            var fwd = new List<string>
            {
                "--no-launch",
                "--port", pPort.ToString(CultureInfo.InvariantCulture),
                "--ping", pPing.ToString(CultureInfo.InvariantCulture),
                "--upstream", pUp
            };
            ProcessStartInfo psi = _runtime.CreateRelayStartInfo(_logPath, _statePath, fwd, _baseDir);
            _proxyProc = Process.Start(psi);
            if (_proxyJob != null && _proxyProc != null)
            {
                _proxyJob.AssignProcess(_proxyProc);
            }

            DateTime deadline = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < deadline)
            {
                if (_proxyProc == null || _proxyProc.HasExited) return new StartProxyResult(false, "Exited");
                if (RuntimeResolver.TestLocalPortOpen("127.0.0.1", pPort, 180)) return new StartProxyResult(true, "OK");
                Thread.Sleep(120);
            }
            bool ok = RuntimeResolver.TestLocalPortOpen("127.0.0.1", pPort, 200);
            return new StartProxyResult(ok, ok ? "OK" : "Timeout");
        }

        private bool StopExternalLegacyKeepAlive(int targetPort)
        {
            int selfPid = Process.GetCurrentProcess().Id;
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT ProcessId, Name, CommandLine FROM Win32_Process"))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementObject obj in results)
                    {
                        try
                        {
                            int pid = Convert.ToInt32(obj["ProcessId"]);
                            if (pid == selfPid) continue;
                            string name = (obj["Name"] as string) ?? string.Empty;
                            string cmd = (obj["CommandLine"] as string) ?? string.Empty;
                            bool match =
                                ((name.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase) || name.Equals("pwsh.exe", StringComparison.OrdinalIgnoreCase))
                                    && cmd.IndexOf("keepalive-tray.ps1", StringComparison.OrdinalIgnoreCase) >= 0)
                                || (name.Equals("node.exe", StringComparison.OrdinalIgnoreCase)
                                    && cmd.IndexOf("Antigravity_H2_KeepAlive.cmd", StringComparison.OrdinalIgnoreCase) >= 0)
                                || name.Equals("h2-engine.exe", StringComparison.OrdinalIgnoreCase);
                            if (match)
                            {
                                using (Process p = Process.GetProcessById(pid))
                                {
                                    p.Kill();
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }

            DateTime deadline = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < deadline)
            {
                if (!RuntimeResolver.TestLocalPortOpen("127.0.0.1", targetPort, 150)) return true;
                Thread.Sleep(150);
            }
            return !RuntimeResolver.TestLocalPortOpen("127.0.0.1", targetPort, 150);
        }

        private bool LaunchAntigravityWithKeepAlive(string agyExe, int targetPort, string caCert, bool forceRestart)
        {
            if (string.IsNullOrEmpty(agyExe) || !File.Exists(agyExe))
            {
                Forms.MessageBox.Show(
                    "未自动找到 Antigravity.exe，请检查安装目录或设置 ANTIGRAVITY_EXE 环境变量。",
                    "Antigravity HTTP/2 保活控制台",
                    Forms.MessageBoxButtons.OK,
                    Forms.MessageBoxIcon.Warning);
                return false;
            }

            _launchingAgy = true;
            _agyMissingSinceUtc = null;
            try
            {
                Process[] running = Process.GetProcessesByName("Antigravity");
                if (running.Length > 0)
                {
                    if (!forceRestart)
                    {
                        var ans = Forms.MessageBox.Show(
                            "检测到 Antigravity 已在运行（重新拉起才会注入保活代理环境变量）。\n\n是否立即关闭并重启 Antigravity？",
                            "Antigravity HTTP/2 保活控制台",
                            Forms.MessageBoxButtons.YesNo,
                            Forms.MessageBoxIcon.Question);
                        if (ans != Forms.DialogResult.Yes)
                        {
                            foreach (Process p in running) p.Dispose();
                            return false;
                        }
                    }
                    foreach (Process p in running)
                    {
                        try { p.CloseMainWindow(); } catch { }
                        p.Dispose();
                    }
                    DateTime deadline = DateTime.UtcNow.AddSeconds(3);
                    while (DateTime.UtcNow < deadline)
                    {
                        Process[] left = Process.GetProcessesByName("Antigravity");
                        bool empty = left.Length == 0;
                        foreach (Process p in left) p.Dispose();
                        if (empty) break;
                        Thread.Sleep(200);
                    }
                    Process[] still = Process.GetProcessesByName("Antigravity");
                    bool needKill = still.Length > 0;
                    foreach (Process p in still) p.Dispose();
                    if (needKill)
                    {
                        try
                        {
                            var tk = new ProcessStartInfo("taskkill.exe", "/F /IM Antigravity.exe /T");
                            tk.CreateNoWindow = true;
                            tk.UseShellExecute = false;
                            using (Process kp = Process.Start(tk)) { if (kp != null) kp.WaitForExit(3000); }
                        }
                        catch { }
                        Thread.Sleep(1200);
                    }
                }

                var psi = new ProcessStartInfo();
                psi.FileName = agyExe;
                psi.Arguments = "--remote-debugging-port=0";
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Path.GetDirectoryName(agyExe);
                psi.EnvironmentVariables["AGY_LLM_GATEWAY_PROXY_URL"] = "http://127.0.0.1:" + targetPort;
                psi.EnvironmentVariables["AGY_LLM_GATEWAY_CA_CERT"] = caCert;
                psi.EnvironmentVariables["AGY_CA_CERT"] = caCert;

                UpstreamEndpoint upEnv = RuntimeResolver.ResolveEffectiveUpstreamForIdeEnv(_config, targetPort);
                string injectedUrl = string.Empty;
                if (upEnv != null)
                {
                    string existingNp = psi.EnvironmentVariables.ContainsKey("NO_PROXY") ? psi.EnvironmentVariables["NO_PROXY"] : string.Empty;
                    string bypass = RuntimeResolver.MergeNoProxyBypassList(existingNp);
                    psi.EnvironmentVariables["NO_PROXY"] = bypass;
                    psi.EnvironmentVariables["no_proxy"] = bypass;
                    psi.EnvironmentVariables["ALL_PROXY"] = upEnv.Url;
                    psi.EnvironmentVariables["all_proxy"] = upEnv.Url;
                    if (upEnv.Scheme == "http")
                    {
                        psi.EnvironmentVariables["HTTP_PROXY"] = upEnv.Url;
                        psi.EnvironmentVariables["HTTPS_PROXY"] = upEnv.Url;
                        psi.EnvironmentVariables["http_proxy"] = upEnv.Url;
                        psi.EnvironmentVariables["https_proxy"] = upEnv.Url;
                    }
                    injectedUrl = upEnv.Url;
                }
                if (psi.EnvironmentVariables.ContainsKey("ELECTRON_RUN_AS_NODE"))
                {
                    psi.EnvironmentVariables.Remove("ELECTRON_RUN_AS_NODE");
                }

                Process started = Process.Start(psi);
                if (started != null)
                {
                    _hasObservedAgyRunning = true;
                    _agyMissingSinceUtc = null;
                    _managedAgyPid = started.Id;
                    _managedLaunchUtc = DateTime.UtcNow;
                    _managedUpstreamEnvUrl = injectedUrl;
                    var sessionObj = new Dictionary<string, object>();
                    sessionObj["agyPid"] = started.Id;
                    sessionObj["launchedAtUtc"] = _managedLaunchUtc.Value.ToString("o", CultureInfo.InvariantCulture);
                    sessionObj["proxyPort"] = targetPort;
                    sessionObj["upstreamEnvUrl"] = injectedUrl;
                    JsonUtil.WriteAtomic(_sessionPath, sessionObj);
                    started.Dispose();
                }
                return true;
            }
            finally
            {
                _launchingAgy = false;
            }
        }

        private void UpdateUpstreamProbe()
        {
            int pPort = _config.Port;
            string cfgUp = _config.Upstream ?? string.Empty;
            string displayTarget = cfgUp;
            string probeHost = string.Empty;
            int probePort = 0;
            int openHintPort = 0;

            if (string.IsNullOrEmpty(cfgUp) || cfgUp.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                string det = RuntimeResolver.GetDetectedWindowsProxy(pPort);
                if (!string.IsNullOrEmpty(det))
                {
                    displayTarget = Regex.Replace(det, "^https?://", string.Empty, RegexOptions.IgnoreCase);
                    Match m = Regex.Match(det, @"://([^:]+):(\d+)");
                    if (m.Success)
                    {
                        probeHost = m.Groups[1].Value;
                        probePort = int.Parse(m.Groups[2].Value);
                    }
                }
                else
                {
                    displayTarget = "直连 / TUN 自动跟随";
                    openHintPort = RuntimeResolver.FindOpenLocalProxyPort();
                }
            }
            else if (cfgUp.Equals("direct", StringComparison.OrdinalIgnoreCase) || cfgUp.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                displayTarget = "直连模式";
            }
            else
            {
                Match m = Regex.Match(cfgUp, @"^(?:(?:https?|socks5?)://)?([^:/]+):(\d+)", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    probeHost = m.Groups[1].Value;
                    probePort = int.Parse(m.Groups[2].Value);
                    displayTarget = probeHost + ":" + probePort;
                }
            }

            SetTextBlock("StatUpstreamValue", displayTarget);
            var sem = _theme.Current.Sem;
            Ellipse dot = Ctrl<Ellipse>("StatUpstreamDot");
            if (!string.IsNullOrEmpty(probeHost) && probePort > 0)
            {
                if (RuntimeResolver.TestLocalPortOpen(probeHost, probePort, 250))
                {
                    if (dot != null) dot.Fill = ThemeManager.BrushFromHex(sem["okDot"]);
                    SetTextBlock("StatUpstreamSub", "端口 " + probePort + " TCP 可达");
                }
                else
                {
                    if (dot != null) dot.Fill = ThemeManager.BrushFromHex(sem["errDot"]);
                    SetTextBlock("StatUpstreamSub", "端口 " + probePort + " 不可达，请检查代理");
                }
            }
            else
            {
                if (dot != null) dot.Fill = ThemeManager.BrushFromHex(sem["infoDot"]);
                SetTextBlock("StatUpstreamSub", openHintPort > 0
                    ? ("系统代理未开（检测到本机 :" + openHintPort + " 在线）")
                    : "直接出站 / 自动跟随 TUN 网卡");
            }
        }

        private void UpdateSparkline(List<int> history)
        {
            Polyline poly = Ctrl<Polyline>("PingSparkline");
            Canvas canvas = Ctrl<Canvas>("SparkCanvas");
            if (poly == null) return;
            if (history == null || history.Count < 2)
            {
                poly.Points = PointCollection.Parse("0,18 160,18");
                return;
            }
            double w = (canvas != null && canvas.ActualWidth >= 40) ? canvas.ActualWidth : 165.0;
            double h = 20.0;
            double min = double.MaxValue;
            double max = double.MinValue;
            foreach (int v in history)
            {
                if (v < min) min = v;
                if (v > max) max = v;
            }
            if ((max - min) < 20.0) max = min + 20.0;
            var pts = new PointCollection();
            int n = history.Count;
            for (int i = 0; i < n; i++)
            {
                double x = Math.Round((i / (double)(n - 1)) * w, 1);
                double norm = (history[i] - min) / (max - min);
                double y = Math.Round(h - (norm * (h - 4.0)) - 2.0, 1);
                pts.Add(new System.Windows.Point(x, y));
            }
            poly.Points = pts;
        }

        private ProxyTelemetry ReadTelemetryFromProxyLog(string filePath, int targetPort)
        {
            if (!File.Exists(filePath)) return null;
            try
            {
                string raw;
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long startPos = Math.Max(0L, fs.Length - 49152L);
                    fs.Seek(startPos, SeekOrigin.Begin);
                    using (var sr = new StreamReader(fs, Encoding.UTF8, true))
                    {
                        raw = sr.ReadToEnd();
                    }
                }
                string[] lines = Regex.Split(raw, @"\r?\n");
                var t = new ProxyTelemetry();
                t.Port = targetPort;
                t.PingIntervalSec = _config.PingSec;
                t.LastEvent = "已监听 127.0.0.1:" + targetPort + "（外部托管中）";
                var hist = new List<int>();
                foreach (string line in lines)
                {
                    Match m;
                    if ((m = Regex.Match(line, @"心跳间隔\s*:\s*每\s*(\d+)\s*秒")).Success)
                    {
                        t.PingIntervalSec = int.Parse(m.Groups[1].Value);
                    }
                    else if ((m = Regex.Match(line, @"\[H2\]\s*已连接\s+([^\s(]+)")).Success)
                    {
                        t.Status = "connected";
                        t.ActiveOrigin = m.Groups[1].Value;
                    }
                    else if ((m = Regex.Match(line, @"\[H2\]\s*♥?\s*PING ACK\s+([^\s(]+)\s+\((\d+)ms,\s*活跃流=(\d+)\)")).Success)
                    {
                        t.Status = "connected";
                        t.ActiveOrigin = m.Groups[1].Value;
                        int ms = int.Parse(m.Groups[2].Value);
                        int streams = int.Parse(m.Groups[3].Value);
                        t.LastPingMs = ms;
                        t.ActiveStreams = streams;
                        hist.Add(ms);
                        t.LastEvent = "PING ACK " + ms + "ms · 活跃流 " + streams;
                    }
                    else if (line.Contains("[REQ]"))
                    {
                        t.TotalRequests++;
                        t.LastEvent = Regex.Replace(line, @"^\[[^\]]+\]\s*", string.Empty);
                    }
                    else if (line.Contains("[OK ]"))
                    {
                        t.OkRequests++;
                        t.LastEvent = Regex.Replace(line, @"^\[[^\]]+\]\s*", string.Empty);
                    }
                    else if (line.Contains("PING 超时") || line.Contains("PING 失败") || line.Contains("[ERR]") || line.Contains("会话异常"))
                    {
                        t.Status = "warning";
                        if (line.Contains("PING 超时") || line.Contains("[ERR]")) t.ErrRequests++;
                        if (line.Contains("销毁死连接") || line.Contains("会话异常")) t.ReconnectCount++;
                        t.LastEvent = Regex.Replace(line, @"^\[[^\]]+\]\s*", string.Empty);
                    }
                }
                if (hist.Count > 24) t.PingHistory = hist.GetRange(hist.Count - 24, 24);
                else t.PingHistory = hist;
                return t;
            }
            catch
            {
                return null;
            }
        }

        private void RefreshAllStatus()
        {
            int pPort = _config.Port;
            bool proxyExited = _proxyProc != null && _proxyProc.HasExited;
            bool proxyRunning = _proxyProc != null && !proxyExited;
            bool externalListening = !proxyRunning && RuntimeResolver.TestLocalPortOpen("127.0.0.1", pPort, 120);

            ProxyTelemetry t = null;
            if (proxyRunning)
            {
                t = ProxyTelemetry.FromDict(JsonUtil.ReadDictionary(_statePath));
                if (t != null && t.Pid > 0)
                {
                    try { using (Process tp = Process.GetProcessById(t.Pid)) { if (tp.HasExited) t = null; } }
                    catch { t = null; }
                }
            }
            if (t == null && (proxyRunning || externalListening))
            {
                t = ReadTelemetryFromProxyLog(_logPath, pPort);
            }

            if (proxyExited && !_exitNotified && !externalListening && _notifyIcon != null)
            {
                _exitNotified = true;
                _notifyIcon.ShowBalloonTip(
                    4000,
                    "Antigravity H2 保活已停止",
                    "后台代理进程已退出，双击托盘图标可查看实时日志或重启。",
                    Forms.ToolTipIcon.Warning);
            }

            var sem = _theme.Current.Sem;
            var tb = _theme.Current.Brushes;
            SetTextBlock("StatGatewayValue", "127.0.0.1:" + pPort);
            TextBlock gwSub = Ctrl<TextBlock>("StatGatewaySub");
            if (gwSub != null)
            {
                if (File.Exists(_caCertPath))
                {
                    gwSub.Text = "CA 证书已就绪";
                    gwSub.Foreground = ThemeManager.BrushFromHex(sem["okFg"]);
                }
                else
                {
                    gwSub.Text = "启动代理后自动生成 CA";
                    gwSub.Foreground = ThemeManager.BrushFromHex(sem["warnFg"]);
                }
            }

            if (proxyRunning || externalListening)
            {
                Button btnToggle = Ctrl<Button>("BtnToggleProxy");
                if (btnToggle != null) btnToggle.Content = proxyRunning ? "停止代理" : "接管代理";
                string modeTag = externalListening ? "（外部/旧版托盘托管中）" : string.Empty;
                string statusStr = (t != null && !string.IsNullOrEmpty(t.Status)) ? t.Status : "listening";

                string dotHex, bgHex, bdHex, fgHex, badgeText, heroText, trayTip;
                if (statusStr == "warning")
                {
                    dotHex = sem["warnDot"]; bgHex = sem["warnBg"]; bdHex = sem["warnBd"]; fgHex = sem["warnFg"];
                    badgeText = "127.0.0.1:" + pPort + " · 出现波动";
                    heroText = "HTTP/2 保活运行中" + modeTag + "（节点有抖动）";
                    trayTip = "Antigravity H2 保活: 连接出现波动";
                }
                else if (statusStr == "connected")
                {
                    dotHex = sem["okDot"]; bgHex = sem["okBg"]; bdHex = sem["okBd"]; fgHex = sem["okFg"];
                    string pingTag = (t != null && t.LastPingMs.HasValue) ? (t.LastPingMs.Value + "ms") : "H2 已连接";
                    badgeText = "127.0.0.1:" + pPort + " · " + pingTag;
                    heroText = "HTTP/2 保活运行中" + modeTag;
                    trayTip = "Antigravity H2 保活 (" + pingTag + ")";
                }
                else
                {
                    dotHex = sem["infoDot"]; bgHex = sem["infoBg"]; bdHex = sem["infoBd"]; fgHex = sem["infoFg"];
                    badgeText = "127.0.0.1:" + pPort + " · 待命监听";
                    heroText = "HTTP/2 保活代理监听中" + modeTag;
                    trayTip = "Antigravity H2 保活 (监听 :" + pPort + ")";
                }

                ApplyStatusBadge(dotHex, bgHex, bdHex, fgHex, badgeText, heroText);
                SetTextBlock("HeroSubTitle", externalListening
                    ? ("当前由旧版托盘/终端代理监听 :" + pPort + "，已开启实时日志监控（点右侧「接管代理」可无缝升级托管）")
                    : ((t != null && !string.IsNullOrEmpty(t.LastEvent))
                        ? ("最近事件：" + t.LastEvent)
                        : ("已监听 127.0.0.1:" + pPort + "，等待 CloudCode 请求")));
                SetTrayStatus("状态：" + badgeText, trayTip);
            }
            else
            {
                Button btnToggle = Ctrl<Button>("BtnToggleProxy");
                if (btnToggle != null) btnToggle.Content = "启动代理";
                ApplyStatusBadge(sem["errDot"], sem["errBg"], sem["errBd"], sem["errFg"], "保活代理未运行", "HTTP/2 保活代理已停止");
                SetTextBlock("HeroSubTitle", "点击「启动代理」或在插件运行异常时查看「实时日志」");
                SetTrayStatus("状态：保活代理已停止", "Antigravity H2 保活：已停止");
            }

            if (t != null)
            {
                SetTextBlock("StatPingValue", t.LastPingMs.HasValue ? (t.LastPingMs.Value + " ms") : "-- ms");
                SetTextBlock("StatPingSub", "心跳间隔 " + _config.PingSec + "s");
                if (t.PingHistory != null && t.PingHistory.Count > 0) UpdateSparkline(t.PingHistory);

                SetTextBlock("StatReqValue", t.ActiveStreams + " 条活跃流");
                SetTextBlock("StatReqSub", "请求 " + t.TotalRequests + " · 成功 " + t.OkRequests + " · 异常 " + t.ErrRequests);
                SetTextBlock("StatReconnectSub", "死连接重连：" + t.ReconnectCount + " 次");
                if (!string.IsNullOrEmpty(t.ActiveOrigin))
                {
                    SetTextBlock("StatOriginSub", "目标：" + Regex.Replace(t.ActiveOrigin, "^https?://", string.Empty, RegexOptions.IgnoreCase));
                }
            }

            // Antigravity client status
            Process[] agyProcs = Process.GetProcessesByName("Antigravity");
            TextBlock agyStatus = Ctrl<TextBlock>("HeroAgyStatus");
            Button btnLaunch = Ctrl<Button>("BtnLaunchAgy");
            try
            {
                if (agyProcs.Length == 0)
                {
                    if (agyStatus != null)
                    {
                        agyStatus.Text = "Antigravity 客户端：未运行（可随时一键启动）";
                        agyStatus.Foreground = ThemeManager.BrushFromHex(tb["TextSecondaryBrush"]);
                    }
                    if (btnLaunch != null) btnLaunch.Content = "启动 Antigravity";
                }
                else
                {
                    Process first = agyProcs[0];
                    bool managed = false;
                    if (_managedLaunchUtc.HasValue)
                    {
                        try
                        {
                            if (first.Id == _managedAgyPid) managed = true;
                            else if (Math.Abs((first.StartTime.ToUniversalTime() - _managedLaunchUtc.Value).TotalSeconds) < 25) managed = true;
                        }
                        catch { }
                    }
                    if (!managed && (proxyRunning || externalListening) && t != null && t.TotalRequests > 0)
                    {
                        managed = true;
                    }
                    if (managed)
                    {
                        string envTag = !string.IsNullOrEmpty(_managedUpstreamEnvUrl)
                            ? (" + 上游代理 " + Regex.Replace(_managedUpstreamEnvUrl, "^https?://", string.Empty, RegexOptions.IgnoreCase))
                            : string.Empty;
                        if (agyStatus != null)
                        {
                            agyStatus.Text = "Antigravity 客户端：运行中 · 已接入 H2 保活" + envTag + " (PID " + first.Id + ")";
                            agyStatus.Foreground = ThemeManager.BrushFromHex(sem["okFg"]);
                        }
                        if (btnLaunch != null) btnLaunch.Content = "重启 Antigravity";
                    }
                    else
                    {
                        if (agyStatus != null)
                        {
                            agyStatus.Text = "Antigravity 客户端：运行中 · 未检测到由保活启动（建议重启接入）";
                            agyStatus.Foreground = ThemeManager.BrushFromHex(sem["warnFg"]);
                        }
                        if (btnLaunch != null) btnLaunch.Content = "重启接入保活";
                    }
                }
            }
            finally
            {
                foreach (Process p in agyProcs) p.Dispose();
            }
        }

        private void ApplyStatusBadge(string dotHex, string bgHex, string bdHex, string fgHex, string badgeText, string heroText)
        {
            Ellipse sDot = Ctrl<Ellipse>("StatusDot");
            Ellipse hDot = Ctrl<Ellipse>("HeroDot");
            Border badge = Ctrl<Border>("StatusBadge");
            TextBlock badgeTb = Ctrl<TextBlock>("StatusBadgeText");
            if (sDot != null) sDot.Fill = ThemeManager.BrushFromHex(dotHex);
            if (hDot != null) hDot.Fill = ThemeManager.BrushFromHex(dotHex);
            if (badge != null)
            {
                badge.Background = ThemeManager.BrushFromHex(bgHex);
                badge.BorderBrush = ThemeManager.BrushFromHex(bdHex);
            }
            if (badgeTb != null)
            {
                badgeTb.Foreground = ThemeManager.BrushFromHex(fgHex);
                badgeTb.Text = badgeText;
            }
            SetTextBlock("HeroTitle", heroText);
        }

        private void SetTrayStatus(string statusText, string tooltipText)
        {
            if (_itemStatus != null && !string.IsNullOrEmpty(statusText)) _itemStatus.Text = statusText;
            if (_notifyIcon != null && !string.IsNullOrEmpty(tooltipText))
            {
                _notifyIcon.Text = tooltipText.Length > 60 ? tooltipText.Substring(0, 60) : tooltipText;
            }
        }

        private void SetLogFilter(string filter)
        {
            _logFilter = filter;
            _theme.UpdateLogFilterAppearance(filter);
            RefreshLogViewer(true);
        }

        private void RefreshLogViewer(bool force)
        {
            TextBox viewer = Ctrl<TextBox>("TxtLogViewer");
            if (viewer == null) return;
            if (!File.Exists(_logPath))
            {
                if (force) viewer.Text = "暂无日志文件。";
                return;
            }
            try
            {
                var fi = new FileInfo(_logPath);
                if (!force && fi.Length == _lastLogSize && fi.LastWriteTimeUtc == _lastLogMtime) return;
                _lastLogSize = fi.Length;
                _lastLogMtime = fi.LastWriteTimeUtc;

                long startPos;
                string rawText;
                using (var fs = new FileStream(_logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    startPos = Math.Max(_logClearOffset, Math.Max(0L, fs.Length - 65536L));
                    if (startPos > fs.Length) { startPos = 0L; _logClearOffset = 0L; }
                    fs.Seek(startPos, SeekOrigin.Begin);
                    using (var sr = new StreamReader(fs, Encoding.UTF8, true))
                    {
                        rawText = sr.ReadToEnd();
                    }
                }

                string[] rawLines = Regex.Split(rawText, @"\r?\n");
                var lines = new List<string>(rawLines.Length);
                int startIdx = (startPos > 0 && rawLines.Length > 1) ? 1 : 0;
                for (int i = startIdx; i < rawLines.Length; i++)
                {
                    string ln = rawLines[i];
                    if (_logFilter == "ping" && !Regex.IsMatch(ln, "PING|已连接|心跳间隔")) continue;
                    if (_logFilter == "req" && !Regex.IsMatch(ln, @"\[REQ\]|\[OK \]|\[ERR\]")) continue;
                    if (_logFilter == "err" && !Regex.IsMatch(ln, @"\[ERR\]|超时|失败|异常|\[FATAL\]|503|502")) continue;
                    lines.Add(ln);
                }
                if (lines.Count > 280)
                {
                    lines = lines.GetRange(lines.Count - 280, 280);
                }
                viewer.Text = string.Join(Environment.NewLine, lines.ToArray());
                CheckBox autoScroll = Ctrl<CheckBox>("ChkLogAutoScroll");
                if (autoScroll != null && autoScroll.IsChecked == true)
                {
                    viewer.ScrollToEnd();
                }
            }
            catch { }
        }

        private void OpenLogFile()
        {
            try
            {
                if (!File.Exists(_logPath)) File.WriteAllText(_logPath, string.Empty, new UTF8Encoding(false));
                Process.Start("notepad.exe", NativeMethods.QuoteArg(_logPath));
            }
            catch { }
        }

        private bool TestAutoStartEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (key == null) return false;
                    string val = key.GetValue("AntigravityH2KeepAlive") as string;
                    return !string.IsNullOrEmpty(val);
                }
            }
            catch
            {
                return false;
            }
        }

        private void SetAutoStartEnabled(bool enabled)
        {
            const string runPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(runPath))
            {
                if (key == null) return;
                if (enabled)
                {
                    key.SetValue("AntigravityH2KeepAlive", "\"" + _exePath + "\" --no-launch");
                }
                else
                {
                    key.DeleteValue("AntigravityH2KeepAlive", false);
                }
            }
        }

        private List<string> InstallKeepAliveShortcuts(string agyExe)
        {
            string iconLoc = _exePath + ",0";
            string[] targets = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Antigravity (H2 KeepAlive).lnk"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Antigravity (H2 KeepAlive).lnk")
            };
            var created = new List<string>();
            foreach (string lnk in targets)
            {
                NativeMethods.CreateShortcut(
                    lnk,
                    _exePath,
                    string.Empty,
                    _baseDir,
                    iconLoc,
                    "启动 Antigravity HTTP/2 心跳保活控制台（纯绿色免 pwsh）");
                created.Add(lnk);
            }
            return created;
        }

        private void ShutdownResources()
        {
            _shuttingDown = true;
            if (_timer != null) { try { _timer.Stop(); } catch { } }
            StopProxyProcess();
            if (_notifyIcon != null)
            {
                try { _notifyIcon.Visible = false; _notifyIcon.Dispose(); } catch { }
                _notifyIcon = null;
            }
            if (_proxyJob != null) { try { _proxyJob.Dispose(); } catch { } _proxyJob = null; }
            if (_evtOpenUI != null) { try { _evtOpenUI.Dispose(); } catch { } }
            if (_evtLaunchAgy != null) { try { _evtLaunchAgy.Dispose(); } catch { } }
            if (_mutex != null) { try { _mutex.Dispose(); } catch { } }
        }

        public void Dispose()
        {
            ShutdownResources();
        }

        private T Ctrl<T>(string name) where T : class
        {
            object obj;
            return _ui.TryGetValue(name, out obj) ? obj as T : null;
        }

        private void BindClick(string name, Action handler)
        {
            Button btn = Ctrl<Button>(name);
            if (btn != null) btn.Click += delegate { handler(); };
        }

        private void SetTextBlock(string name, string text)
        {
            TextBlock tb = Ctrl<TextBlock>(name);
            if (tb != null) tb.Text = text ?? string.Empty;
        }

        private void SetTextBox(string name, string text)
        {
            TextBox tb = Ctrl<TextBox>(name);
            if (tb != null) tb.Text = text ?? string.Empty;
        }

        private string GetTextBox(string name)
        {
            TextBox tb = Ctrl<TextBox>(name);
            return tb != null ? (tb.Text ?? string.Empty) : string.Empty;
        }

        private void SetCheckBox(string name, bool value)
        {
            CheckBox chk = Ctrl<CheckBox>(name);
            if (chk != null) chk.IsChecked = value;
        }

        private void SetVisibility(string name, bool visible)
        {
            UIElement el = Ctrl<UIElement>(name);
            if (el != null) el.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
