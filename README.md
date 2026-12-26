# Antigravity HTTP/2 心跳保活控制台（Windows 托盘 + 轻量 UI 版）

> 解决 Google Antigravity 在模型长思考或工具参数静默生成期间，因 HTTP/1.1 连接空闲触发代理节点约 30~60 秒超时被掐断（`EOF` 断流）的问题。在保留原版单文件零依赖保活脚本的基础上，新增 **Windows 系统托盘静默常驻、原生 WPF 多配色控制台、桌面一键快捷启动与插件 Sidecar 状态总览**。

---

## 原作者与致谢

- **原作者**：B站UP主 **这可是bbt啊**
- **原视频教程**：https://www.bilibili.com/video/BV1BjCMz1ESk/
- **直接上游仓库**：[xiaoxi2760/Antigravity-H2-KeepAlive](https://github.com/xiaoxi2760/Antigravity-H2-KeepAlive)
- **参考仓库**：[ysjhkmj/Antigravity-H2-KeepAlive](https://github.com/ysjhkmj/Antigravity-H2-KeepAlive)、[mengyunyao/Antigravity-H2-KeepAlive](https://github.com/mengyunyao/Antigravity-H2-KeepAlive)、[qianlian-mozi/antigravity-h2-keepalive](https://github.com/qianlian-mozi/antigravity-h2-keepalive)

### 本 Fork 二创增强（基于 `xiaoxi2760/Antigravity-H2-KeepAlive`）

在完整保留上游无黑框托盘、WPF 控制面板、`--remote-debugging-port=0` 插件兼容与大上下文防误杀机制的基础上，本仓库新增：
1. **上行独立计时心跳（`lastUplinkMs`）**：独立追踪上行方向静默时长，避免模型持续吐字（>60s）期间下行 SSE 数据不断刷新计时器而“饿死”上行 `H2 PING`，同时在大上下文上传期间不重复误触发。
2. **上游 HTTP CONNECT 防竞态**：`dialViaHttpConnect` 完成隧道握手移交 TLS 前先 `sock.pause()`，避免首包竞争。
3. **免 Python 零依赖全套自检**：将协议静态检查与网络空闲断流探针全部原生内置到 Node.js（无需安装 Python / `pefile` / `capstone`）：
   - `--check`：自动读取 `Antigravity.exe` 版本号，检测 `language_server.exe` 是否仍保留 `stripHTTP2NextProto` 强制降级及 3 个网关环境变量支持，并核查已装插件与 CDP 兼容状态；
   - `--network [--wait 75]`：裸 HTTP/1.1 空闲连接断流实测探针，量化当前代理节点何时掐断空闲连接；
   - `--test [--test-wait 70]`：升级为 **5 项全链路自检**（二进制协议核验 + CloudCode H2 升级 + Google/Context7 MCP 直通透传 + **512 KB 双路上传防 `bad record MAC` 检测** + 跨断流阈值真实 `PING ACK` 计数与同会话复用断言）；
   - 新增一键双击自检入口 [`一键全面自检.cmd`](一键全面自检.cmd)（默认 70 秒跨 60 秒断流墙实测）。
4. **`Usage & Speed Monitor` 原生 Sidecar 在线探活**：升级 [`tray/plugins-inspect.mjs`](tray/plugins-inspect.mjs)，自动识别 `Usage & Speed Monitor` 的共享桥接租约、本机监听端口与 CDP 顶栏挂载状态（避免控制台误报「Sidecar 离线」，不泄露任何本地令牌）。
5. **关闭 Antigravity 自动跟随退出 + 更新器防误伤 + 冷启动 H2 预热**：在控制面板「概览与启动」新增 **「关闭 Antigravity 后自动退出保活代理」** 开关（默认开启，内置 **10 秒缓冲**；检测到 `antigravity-updater\installer.exe` / `Antigravity-x64` 等更新器进程时自动冻结退出倒计时直至更新完成；代理监听就绪后后台异步预热 CloudCode H2 连接，降低高延迟时段冷启动触发 10s `startup_wait_timeout` 的概率）。

本项目的核心协议排查思路、二进制诊断脚本（[`check_antigravity_http2.py`](check_antigravity_http2.py)）与 Windows 单文件 HTTP/2 保活代理核心（[`Antigravity_H2_KeepAlive.cmd`](Antigravity_H2_KeepAlive.cmd)）源自原作者 **这可是bbt啊**，README 结构与技术说明参考了 [ysjhkmj/Antigravity-H2-KeepAlive](https://github.com/ysjhkmj/Antigravity-H2-KeepAlive)。

在此基础上，本仓库针对 **Windows 桌面日常体验与多插件协同** 补充了以下增强：
1. **无黑框系统托盘后台常驻 + 一键桌面/开始菜单快捷方式**（复用 Antigravity 官方图标，`wscript.exe` 静默拉起）。
2. **原生 WPF 轻量控制面板**（零额外 Edge/Chromium 进程，支持 5 套柔和配色实时切换：`晴空浅白` / `晨光暖杏` / `浅雾青瓷` / `丁香浅紫` / `深夜石板`）。
3. **实时遥测与参数可视化**：`PING` 心跳延迟与实时波形、活跃流/请求/重连统计、上游代理 TCP 连通测试、心跳间隔/端口/开机自启设置及实时日志过滤。
4. **插件与 Sidecar 管理页**：以只读安全模式扫描 `~/.gemini/config/plugins/`，展示插件清单、Skills/MCP/Rules、Sidecar 在线状态、日志与目录直达，支持 `Wallpaper Prism` 官方 CLI 一键修复 Canary（`reset-canary` / `wake`）及 `Agy Powertools` 代理冲突自检。
5. **CDP 插件协同兼容**：拉起 Antigravity 时自动附带 `--remote-debugging-port=0`，并将默认 `HTTP/2 PING` 心跳间隔调整为 **10 秒**，适配 `Wallpaper Prism` 与 `Powertools` 等依赖调试端口的扩展。
6. **可选上游环境代理同步（免 TUN 辅助）**：在「概览与启动」页提供「同步注入上游代理环境变量」开关，仅在检测到已启用的 HTTP 上游代理且 TCP 连通时为宿主进程注入 `HTTP_PROXY`/`HTTPS_PROXY`（不填 `18765`，保留 `localhost,127.0.0.1,::1` 直连），帮助部分不读取 Windows 系统代理的插件或 OAuth 隧道免 TUN 出站；TUN / 直连模式自动跳过。

---

## 问题现象与原因

在使用 Google Antigravity 进行复杂编码或长思考时：

1. **强制降级 HTTP/1.1**：Antigravity 底层 `language_server` 对 CloudCode/CCPA 客户端剥离了 HTTP/2 ALPN（`stripHTTP2NextProto` / `newCloudCodeTransport`），仅使用 HTTP/1.1。
2. **缺少空闲心跳**：模型长思考或流式响应静默超过约 30 秒时，TCP 链路无字节交互，容易被机场/中转节点判定为空闲死连接并发送 FIN/EOF 掐断（界面表现为 `Unknown: There was a network issue connecting to the server` 等断流报错）。

---

## 工作原理

本地在 `127.0.0.1`（默认端口 `18765`）启动轻量级网关代理：

1. **定向升级 HTTP/1.1 → HTTP/2**：仅对 CloudCode / Gemini API 白名单域名（`daily-cloudcode-pa.googleapis.com`、`generativelanguage.googleapis.com`、`cloudcode-pa.googleapis.com`）执行本地自签 CA 协议升级，上游复用 HTTP/2 连接池。
2. **每 10 秒发送标准 HTTP/2 PING 帧**：持续保活上游连接（结合底层 Socket 真实收发字节检测、`20 秒` 超时容错与连续 2 次无响应再重连策略，同时对大上下文上传增加背压与 `1 MiB` 流控窗口，避免高负载上传拥塞期间误杀健康对话流；空闲 10 分钟无流自动释放），跨过代理节点 30~60 秒超时阈值。
3. **非目标流量纯 TCP 透传**：浏览器、终端及系统其余流量直接走纯隧道透传，不解包、不拦截。
4. **不污染系统根证书库**：首次启动在 `%LOCALAPPDATA%\AntigravityH2KeepAlive\certs` 生成本地 CA，仅通过 `AGY_LLM_GATEWAY_PROXY_URL`、`AGY_LLM_GATEWAY_CA_CERT`、`AGY_CA_CERT` 环境变量定向注入由脚本启动的 Antigravity 进程。

---

## 仓库文件说明

| 文件 | 说明 |
| :--- | :--- |
| [`Antigravity_H2_KeepAlive_托盘版.vbs`](Antigravity_H2_KeepAlive_托盘版.vbs) | **日常推荐入口（无黑框）**：后台启动托盘保活代理并自动拉起 Antigravity；若已运行则智能唤起 Antigravity 或控制台面板 |
| [`打开控制面板.vbs`](打开控制面板.vbs) | **直接打开面板入口（无黑框）**：打开控制台窗口查看监控/日志/插件状态，不会重启当前正在运行的 Antigravity |
| [`一键全面自检.cmd`](一键全面自检.cmd) | **免 Python 一键体检入口**：双击运行 5 项全链路 70 秒跨断流实测（二进制协议 / H2 升级 / MCP 透传 / 512 KB 上传 / PING 复用） |
| [`Antigravity_H2_KeepAlive.cmd`](Antigravity_H2_KeepAlive.cmd) | 核心单文件零依赖代理（支持 `--check` / `--network` / `--test` / `--help`；内置 Node 优先，自动回退 Antigravity Electron） |
| [`tray/keepalive-tray.ps1`](tray/keepalive-tray.ps1) | Windows 托盘与原生 WPF 控制面板主逻辑（支持单实例唤醒、旧代理实时监控接管、开机自启、快捷方式生成） |
| [`tray/panel.xaml`](tray/panel.xaml) | 控制面板 WPF 界面定义（5 套动态配色资源 + 概览/插件/日志三标签页） |
| [`tray/run-keepalive-node.cjs`](tray/run-keepalive-node.cjs) | 后台 Node 运行包装器（日志轮转 + `--state-file` 实时遥测快照导出） |
| [`tray/plugins-inspect.mjs`](tray/plugins-inspect.mjs) | 只读插件与 Sidecar 运行时探测脚本（不修改 `~/.gemini/config/config.json`） |
| [`check_antigravity_http2.py`](check_antigravity_http2.py) | Windows 协议与超时检查脚本（静态分析 `language_server.exe` + 可选 `--network` 75 秒断流探针） |

---

## 快速使用指南

### 1. 托盘控制面板模式（推荐）

1. 双击 [`打开控制面板.vbs`](打开控制面板.vbs)，在「概览与启动」页点击 **「更新桌面/开始菜单快捷方式」**，会在桌面与开始菜单生成 `Antigravity (H2 KeepAlive)` 快捷方式。
2. 日常直接点击桌面快捷方式启动 Antigravity（会自动带 `--remote-debugging-port=0` 与保活网关参数，关闭控制台窗口仅最小化到托盘）。
3. **注意事项**：若使用第三方插件自带的“独立代理 / 免 TUN 自动重启”功能，建议关闭插件侧的重复代理接管，避免与本工具的 `18765` 端口和环境变量注入发生冲突。

### 2. 命令行与免 Python 零依赖自检（`--check` / `--network` / `--test`）

```bat
:: 一键运行 5 项全链路 70 秒跨断流自检（也可直接双击 一键全面自检.cmd）
Antigravity_H2_KeepAlive.cmd --test --test-wait 70

:: 仅做二进制协议与插件静态核验（Antigravity 更新后快速检查是否仍强制 HTTP/1.1）
Antigravity_H2_KeepAlive.cmd --check

:: 裸 HTTP/1.1 空闲连接断流实测探针（量化当前代理节点何时 EOF）
Antigravity_H2_KeepAlive.cmd --network --wait 75

:: 仅启动代理不拉起客户端，并自定义端口/心跳间隔
Antigravity_H2_KeepAlive.cmd --no-launch --port 18765 --ping 10 --upstream http://127.0.0.1:7893

:: 查看全部参数说明
Antigravity_H2_KeepAlive.cmd --help
```

### 3. 同步上游更新（Fork 维护工作流）

本仓库以 `xiaoxi2760/Antigravity-H2-KeepAlive` 作为 `upstream` 上游维护，日常拉取上游更新命令：

```bash
git fetch upstream
git merge upstream/main
git push origin main
```

### 3. 二进制与网络探针诊断（可选）

```bash
pip install pefile capstone
python check_antigravity_http2.py --exe "你的路径\Antigravity\resources\bin\language_server.exe"
python -u check_antigravity_http2.py --exe "你的路径\Antigravity\resources\bin\language_server.exe" --network
```

---

## 安全与边界说明

- 代理仅监听本地 `127.0.0.1`，不向局域网或公网暴露端口。
- 控制台内的插件管理功能严守只读安全边界，**不会擅自改写 `~/.gemini/config/config.json`**；插件总开关请仍在 Antigravity IDE 的 Customizations 页面操作。
