# Antigravity HTTP/2 心跳保活控制台（纯绿色 EXE · 免 pwsh）

> 解决 Google Antigravity 在模型长思考、大上下文上传或工具参数静默生成期间，因 HTTP/1.1 连接空闲触发代理节点约 30~60 秒超时被掐断（`EOF` 断流）的问题。
>
> 现已采用 **原生 C# WPF（.NET Framework 4.8，Windows 10/11 原生内置免运行库）** 彻底取代 PowerShell / `pwsh` / `.vbs` 启动器，并同步提供 **Lite 单文件绿色版（< 300 KB）** 与 **Standalone 零依赖绿色便携包** 两套产物。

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

本项目的核心协议排查思路、二进制诊断脚本（[`check_antigravity_http2.py`](check_antigravity_http2.py)）与 HTTP/2 保活代理核心（[`Antigravity_H2_KeepAlive.cmd`](Antigravity_H2_KeepAlive.cmd)）源自原作者 **这可是bbt啊**，README 结构与技术说明参考了 [ysjhkmj/Antigravity-H2-KeepAlive](https://github.com/ysjhkmj/Antigravity-H2-KeepAlive)。

在此基础上，本仓库针对 **Windows 桌面开箱体验与多插件协同** 做了以下增强：
1. **原生绿色 EXE 托盘常驻（彻底抛弃 `pwsh` 与 `.vbs`）**：基于 Windows 10/11 原生内置的 `.NET Framework 4.8` 编译，无黑框秒开，支持 Per-Monitor V2 高分屏 DPI 清晰渲染、Windows Job Object 子进程自动回收防残留、单实例秒唤醒及直接指向 EXE 的桌面/开始菜单快捷方式与开机自启。
2. **原生 WPF 5 套配色控制面板**：零额外 Chromium 进程，支持 `晴空浅白` / `晨光暖杏` / `浅雾青瓷` / `丁香浅紫` / `深夜石板` 实时切换。
3. **HTTP/2 保活与大上下文抗误杀背压**：每 10 秒发送标准 HTTP/2 PING 心跳帧，结合底层 Socket 真实读写字节检测、`20 秒` 容错、连续 2 次无响应再重连、请求体背压与 `1 MiB` 流控窗口，避免慢速节点上传拥塞期间误杀健康对话流。
4. **插件与 Sidecar 管理页**：以只读安全模式扫描 `~/.gemini/config/plugins/`，展示插件清单、Skills/MCP/Rules、Sidecar 在线状态、日志与目录直达，支持 `Wallpaper Prism` 官方 CLI 修复 Canary（`reset-canary` / `wake`）与 `Agy Powertools` 代理冲突自检。
5. **CDP 插件协同兼容**：拉起 Antigravity 时自动附带 `--remote-debugging-port=0`，适配 `Wallpaper Prism` 与 `Powertools` 等依赖调试端口的扩展。
6. **可选上游环境代理同步（免 TUN 辅助）**：仅在检测到已启用的 HTTP 上游代理且 TCP 连通时，为拉起的 Antigravity 进程注入 `HTTP_PROXY`/`HTTPS_PROXY`（保留 `localhost,127.0.0.1,::1` 直连）；TUN / 直连模式自动跳过。

---

## 发布产物说明（两套绿色版任选）

GitHub Release（以及本地执行 `node scripts/build-release.mjs`）会同步产出以下文件：

| 产物 | 体积 | 环境依赖 | 适用场景 |
| :--- | :--- | :--- | :--- |
| **`Antigravity-H2-KeepAlive-Lite-win-x64.exe`** | **~250 KB** 单文件 | 免 `pwsh`、免 .NET 安装；复用本机 `node.exe` 或 `Antigravity.exe` 内置运行时 | **大多数用户首选**：单文件随拷随用，体积小、启动快 |
| **`Antigravity-H2-KeepAlive-Standalone-win-x64.zip`** | 压缩 ~37 MB | **绝对零依赖**（裸机 Win10/11 免装 Node、`pwsh`、.NET） | 解压后双击 `Antigravity-H2-KeepAlive.exe` 即用，内置 `engine\h2-engine.exe` 单文件引擎 |
| **`Antigravity_H2_KeepAlive_CLI.cmd`** | ~52 KB | 需 Node.js 或 Antigravity | 纯命令行无界面版（支持 `--test` / `--no-launch` / `--help`） |
| **`SHA256SUMS.txt`** | 纯文本 | — | 官方 GitHub Actions 构建校验清单 |

> **关于 SmartScreen 提示**：本开源项目未购买商业 EV 代码签名证书，首次在 Windows 上双击未签名 EXE 时可能弹出 SmartScreen 蓝框；可对照 Release 里的 `SHA256SUMS.txt` 核验后点击「更多信息 → 仍要运行」，或直接克隆仓库用系统自带 `csc.exe` 自行编译。

---

## 工作原理

本地在 `127.0.0.1`（默认端口 `18765`）启动轻量级网关代理：

1. **定向升级 HTTP/1.1 → HTTP/2**：仅对 CloudCode / Gemini API 白名单域名（`daily-cloudcode-pa.googleapis.com`、`generativelanguage.googleapis.com`、`cloudcode-pa.googleapis.com`）执行本地自签 CA 协议升级，上游复用 HTTP/2 连接池。
2. **每 10 秒发送标准 HTTP/2 PING 帧**：跨过代理节点 30~60 秒空闲断流阈值，结合底层 Socket 真实收发字节检测与背压流控，避免大上下文上传时误判超时；空闲 10 分钟无流自动释放连接。
3. **非目标流量纯 TCP 透传**：浏览器、终端及系统其余流量直接走纯隧道透传，不解包、不拦截。
4. **不污染系统根证书库**：首次启动在 `%LOCALAPPDATA%\AntigravityH2KeepAlive\certs` 生成本地 CA，仅通过 `AGY_LLM_GATEWAY_PROXY_URL`、`AGY_LLM_GATEWAY_CA_CERT`、`AGY_CA_CERT` 环境变量定向注入由本工具拉起的 Antigravity 进程。

---

## 快速使用指南

### 1. 绿色 EXE 托盘模式（推荐）

1. 下载并双击 `Antigravity-H2-KeepAlive-Lite-win-x64.exe`（或解压 Standalone 版后双击 `Antigravity-H2-KeepAlive.exe`）。
2. 在「概览与启动」页点击 **「更新桌面/开始菜单快捷方式」**，会生成直接指向该 EXE 的 `Antigravity (H2 KeepAlive)` 快捷方式（无需 `.vbs` 与 `pwsh`）。
3. 支持的命令行参数：
   - `--panel` / `--open-panel`：直接打开控制面板（不重启当前 Antigravity）
   - `--no-launch`：仅启动后台保活常驻托盘，不自动拉起 Antigravity
   - `--port <端口>`：指定监听端口

### 2. 本地从源码构建（零 VS / 零 .NET SDK）

Windows 10/11 原生自带 `.NET Framework 4.8 csc.exe`，只需再配 Node.js 即可一键构建：

```bash
# 仅编译 Lite 单文件绿色 EXE（< 1 秒完成，输出到 dist/）
node scripts/build-release.mjs --lite-only

# 同时编译 Lite 单文件 EXE 与 Standalone 零依赖 ZIP
node scripts/build-release.mjs

# 运行全部自动化测试（Node H2 单测 + C# 核心单测 + WPF UI 自检）
node scripts/run-tests.mjs
```

### 3. 命令行与免 Python 零依赖自检（`--check` / `--network` / `--test`）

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

### 4. 同步上游更新（Fork 维护工作流）

本仓库以 `xiaoxi2760/Antigravity-H2-KeepAlive` 作为 `upstream` 上游维护：

```bash
git fetch upstream
git merge upstream/main
node scripts/build-release.mjs --lite-only
node scripts/run-tests.mjs
git push origin main
```

### 5. 二进制与网络探针诊断（可选 Python 版）

```bash
pip install pefile capstone
python check_antigravity_http2.py --exe "你的路径\Antigravity\resources\bin\language_server.exe"
python -u check_antigravity_http2.py --exe "你的路径\Antigravity\resources\bin\language_server.exe" --network
```

---

## 仓库核心结构

| 路径 | 说明 |
| :--- | :--- |
| [`src/KeepAliveTray/`](src/KeepAliveTray/) | 原生 C# WPF（.NET 4.8）绿色托盘控制台源码（零外部 NuGet 依赖，复用 `tray/panel.xaml`） |
| [`Antigravity_H2_KeepAlive.cmd`](Antigravity_H2_KeepAlive.cmd) | 单一核心 HTTP/2 保活代理引擎源码（供 EXE 内嵌与 CLI 直跑，内置免 Python `--check`/`--network`/`--test`） |
| [`一键全面自检.cmd`](一键全面自检.cmd) | 免 Python 一键双击体检入口（5 项全链路 70 秒跨断流实测） |
| [`tray/panel.xaml`](tray/panel.xaml) | 控制面板 WPF 界面定义（5 套配色 + 概览/插件/日志三标签页） |
| [`tray/run-keepalive-node.cjs`](tray/run-keepalive-node.cjs) | 代理运行与遥测快照导出包装器 |
| [`tray/plugins-inspect.mjs`](tray/plugins-inspect.mjs) | 只读插件与 Sidecar 运行时探测脚本（不修改 `~/.gemini/config/config.json`） |
| [`scripts/build-release.mjs`](scripts/build-release.mjs) | 一键打包脚本（自动生成 Lite EXE、Standalone SEA ZIP、CLI `.cmd` 与 `SHA256SUMS.txt`） |
| [`scripts/run-tests.mjs`](scripts/run-tests.mjs) | 统一测试入口（Node 引擎单测 + C# 核心单测 + WPF UI 自检） |
| [`tests/`](tests/) | 离线单元测试集（`antigravity-h2.test.cjs` + `KeepAliveTray.Tests.cs`） |
| [`.github/workflows/release.yml`](.github/workflows/release.yml) | GitHub Actions 自动构建、端到端自检与 Tag 自动发版流水线 |

---

## 安全与边界说明

- 代理仅监听本地 `127.0.0.1`，不向局域网或公网暴露端口。
- 控制台内的插件管理功能严守只读安全边界，**不会擅自改写 `~/.gemini/config/config.json`**；插件总开关请仍在 Antigravity IDE 的 Customizations 页面操作。
