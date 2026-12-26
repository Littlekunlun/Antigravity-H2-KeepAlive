import fs from "node:fs";
import path from "node:path";
import os from "node:os";
import http from "node:http";
import net from "node:net";
import crypto from "node:crypto";

function readJsonSafe(fp) {
  try {
    if (!fs.existsSync(fp)) return null;
    const raw = fs.readFileSync(fp, "utf8").replace(/^\uFEFF/, "");
    return JSON.parse(raw);
  } catch {
    return null;
  }
}

function isPidAlive(pid) {
  const n = Number(pid);
  if (!Number.isInteger(n) || n <= 0) return false;
  try {
    process.kill(n, 0);
    return true;
  } catch (e) {
    return e && e.code === "EPERM";
  }
}

function countEntries(dirPath, filterFn) {
  try {
    if (!fs.existsSync(dirPath)) return 0;
    const entries = fs.readdirSync(dirPath, { withFileTypes: true });
    return filterFn ? entries.filter(filterFn).length : entries.length;
  } catch {
    return 0;
  }
}

function tcpProbe(host, port, timeoutMs = 350) {
  return new Promise((resolve) => {
    const p = Number(port);
    if (!Number.isInteger(p) || p <= 0 || p > 65535) {
      resolve(false);
      return;
    }
    const sock = net.connect({ host, port: p });
    let done = false;
    const finish = (ok) => {
      if (done) return;
      done = true;
      try {
        sock.destroy();
      } catch {}
      resolve(ok);
    };
    sock.setTimeout(timeoutMs, () => finish(false));
    sock.once("connect", () => finish(true));
    sock.once("error", () => finish(false));
  });
}

function readTailUtf8(filePath, maxBytes = 8192) {
  try {
    if (!filePath || !fs.existsSync(filePath)) return "";
    const st = fs.statSync(filePath);
    const size = st.size;
    if (size <= 0) return "";
    const start = Math.max(0, size - maxBytes);
    const len = size - start;
    const fd = fs.openSync(filePath, "r");
    try {
      const buf = Buffer.alloc(len);
      fs.readSync(fd, buf, 0, len, start);
      return buf.toString("utf8");
    } finally {
      fs.closeSync(fd);
    }
  } catch {
    return "";
  }
}

function resolveUsageMonitorLeasePath(homeDir) {
  const explicit = String(process.env.USAGE_MONITOR_BRIDGE_LEASE_FILE || "").trim();
  if (explicit) return explicit;
  const geminiBase = String(process.env.ANTIGRAVITY_GEMINI_DIR || "").trim() || path.join(homeDir, ".gemini");
  const normalized =
    process.platform === "win32"
      ? geminiBase.replace(/\//g, "\\").replace(/\\+$/, "").toLowerCase()
      : geminiBase.replace(/\/+$/, "") || "/";
  const scopeHash = crypto.createHash("sha256").update(normalized || "default").digest("hex").slice(0, 12);
  return path.join(os.tmpdir(), `antigravity-usage-monitor-lease-${scopeHash}.json`);
}

function parseLatestListeningPort(logPath) {
  const tail = readTailUtf8(logPath, 8192);
  if (!tail) return 0;
  let port = 0;
  const re = /\[sidecar\]\s+listening on\s+(?:127\.0\.0\.1|localhost):(\d+)/gi;
  let m;
  while ((m = re.exec(tail)) !== null) {
    const p = Number(m[1]);
    if (Number.isInteger(p) && p > 0 && p <= 65535) port = p;
  }
  return port;
}

function httpGetJson(urlStr, timeoutMs = 600) {
  return new Promise((resolve) => {
    try {
      const req = http.get(urlStr, { timeout: timeoutMs }, (res) => {
        let data = "";
        res.setEncoding("utf8");
        res.on("data", (chunk) => {
          if (data.length < 32768) data += chunk;
        });
        res.on("end", () => {
          try {
            resolve({ status: res.statusCode || 0, json: JSON.parse(data) });
          } catch {
            resolve({ status: res.statusCode || 0, json: null });
          }
        });
      });
      req.on("timeout", () => {
        req.destroy();
        resolve(null);
      });
      req.on("error", () => resolve(null));
    } catch {
      resolve(null);
    }
  });
}

function findSidecarLogs(sidecarPluginDataDir) {
  const logs = [];
  if (!fs.existsSync(sidecarPluginDataDir)) return logs;
  try {
    for (const sub of fs.readdirSync(sidecarPluginDataDir, { withFileTypes: true })) {
      if (!sub.isDirectory()) continue;
      for (const candidate of [
        path.join(sidecarPluginDataDir, sub.name, "logs", "sidecar.log"),
        path.join(sidecarPluginDataDir, sub.name, "data", "logs", "sidecar.log"),
      ]) {
        if (fs.existsSync(candidate)) {
          try {
            const st = fs.statSync(candidate);
            logs.push({
              sidecar: sub.name,
              path: candidate,
              mtimeMs: st.mtimeMs,
              size: st.size,
            });
          } catch {}
        }
      }
    }
  } catch {}
  logs.sort((a, b) => b.mtimeMs - a.mtimeMs);
  return logs;
}

async function inspectSidecarRuntime(dirName, pluginDir, sidecarDataRoot, pluginDataRoot) {
  const sidecarDataDir = path.join(sidecarDataRoot, dirName);
  const pluginDataDir = path.join(pluginDataRoot, dirName);
  const logs = findSidecarLogs(sidecarDataDir);
  const latestLog = logs[0] ? logs[0].path : "";

  let online = false;
  let port = 0;
  let pid = 0;
  let webUrl = "";
  let runtimeNote = "";

  // 1. Check server_info.json pattern (e.g. agy-wallpaper-prism)
  if (fs.existsSync(sidecarDataDir)) {
    try {
      for (const sub of fs.readdirSync(sidecarDataDir, { withFileTypes: true })) {
        if (!sub.isDirectory()) continue;
        for (const infoPath of [
          path.join(sidecarDataDir, sub.name, "data", "server_info.json"),
          path.join(sidecarDataDir, sub.name, "server_info.json"),
        ]) {
          const info = readJsonSafe(infoPath);
          if (info && info.port && info.pid && isPidAlive(info.pid)) {
            const probe = await httpGetJson(`http://127.0.0.1:${info.port}/api/status`);
            if (probe && probe.status === 200) {
              online = true;
              port = Number(info.port);
              pid = Number(info.pid);
              webUrl = info.token
                ? `http://127.0.0.1:${port}/?token=${encodeURIComponent(info.token)}`
                : `http://127.0.0.1:${port}/`;
              runtimeNote = `Web 面板在线 :${port} (PID ${pid})`;
              break;
            }
          }
        }
        if (online) break;
      }
    } catch {}
  }

  // 2. Check runtime/<pid>-*.json pattern (e.g. agy-powertools)
  const runtimeDir = path.join(pluginDataDir, "runtime");
  if (!online && fs.existsSync(runtimeDir)) {
    try {
      const files = fs.readdirSync(runtimeDir).filter((n) => /^\d+-[\da-f-]+\.json$/i.test(n));
      for (const f of files) {
        const info = readJsonSafe(path.join(runtimeDir, f));
        const match = f.match(/^(\d+)-/);
        const recPid = match ? Number(match[1]) : 0;
        if (info && recPid && isPidAlive(recPid)) {
          online = true;
          pid = recPid;
          port = Number(info.port || 0);
          runtimeNote = `IDE Sidecar 运行中 (PID ${pid})`;
          break;
        }
      }
    } catch {}
  }

  // 2.5 Check usage-monitor shared bridge lease & sidecar listening port
  let usageMonitorLease = null;
  if (!online && dirName === "usage-monitor") {
    const leasePath = resolveUsageMonitorLeasePath(os.homedir());
    const lease =
      readJsonSafe(leasePath) ||
      readJsonSafe(path.join(sidecarDataDir, "panel", "data", "window-bridge-lease.json"));
    const logPort = parseLatestListeningPort(latestLog);
    const leasePid = lease && Number.isInteger(Number(lease.pid)) ? Number(lease.pid) : 0;
    const bridgePort = lease && Number.isInteger(Number(lease.bridgePort)) ? Number(lease.bridgePort) : 0;
    const pidAlive = leasePid > 0 && isPidAlive(leasePid);
    const sidecarPortOpen = logPort > 0 ? await tcpProbe("127.0.0.1", logPort) : false;
    const bridgePortOpen = bridgePort > 0 ? await tcpProbe("127.0.0.1", bridgePort) : false;

    if ((pidAlive && (sidecarPortOpen || bridgePortOpen)) || sidecarPortOpen) {
      online = true;
      pid = pidAlive ? leasePid : 0;
      port = sidecarPortOpen ? logPort : bridgePort;
      runtimeNote =
        port > 0 && pid > 0
          ? `Sidecar 在线 :${port} (PID ${pid})`
          : port > 0
            ? `Sidecar 在线 :${port}`
            : `Sidecar 在线 (PID ${pid})`;
      if (lease) {
        usageMonitorLease = {
          syncState: String(lease.syncState || ""),
          role: String(lease.role || ""),
          aliveCount: Number(lease.aliveCount || 0),
          targets: Number(lease.targets || 0),
          bridgePort: bridgePortOpen ? bridgePort : 0,
        };
      }
    }
  }

  // 3. Fallback hint if sidecar.log was modified recently while IDE runs
  if (!online && logs.length > 0) {
    const ageMin = Math.round((Date.now() - logs[0].mtimeMs) / 60000);
    if (ageMin <= 10) {
      runtimeNote = `最近活跃 (${ageMin} 分钟前)`;
    }
  }

  return {
    online,
    port,
    pid,
    webUrl,
    logPath: latestLog,
    runtimeNote,
    sidecarDataDir: fs.existsSync(sidecarDataDir) ? sidecarDataDir : "",
    pluginDataDir: fs.existsSync(pluginDataDir) ? pluginDataDir : "",
    usageMonitorLease,
  };
}

async function scanPlugins() {
  const home = os.homedir();
  const pluginsRoot = path.join(home, ".gemini", "config", "plugins");
  const configPath = path.join(home, ".gemini", "config", "config.json");
  const sidecarDataRoot = path.join(home, ".gemini", "antigravity", "sidecar_data");
  const pluginDataRoot = path.join(home, ".gemini", "antigravity", "plugin_data");

  const cfg = readJsonSafe(configPath) || {};
  const cfgPlugins = (cfg && typeof cfg.plugins === "object" && cfg.plugins) || {};

  const items = [];
  if (fs.existsSync(pluginsRoot)) {
    const dirs = fs.readdirSync(pluginsRoot, { withFileTypes: true }).filter((d) => d.isDirectory());
    for (const d of dirs) {
      const dirName = d.name;
      const fullDir = path.join(pluginsRoot, dirName);
      const manifestPath = path.join(fullDir, "plugin.json");
      const manifest = readJsonSafe(manifestPath);
      const hasManifest = Boolean(manifest);
      const cfgEntry = cfgPlugins[dirName];
      const enabled = cfgEntry && cfgEntry.enabled === false ? false : true;

      const skillsCount = countEntries(path.join(fullDir, "skills"), (x) => x.isDirectory());
      const agentsCount = countEntries(path.join(fullDir, "agents"), (x) => x.isFile());
      const sidecarsDir = path.join(fullDir, "sidecars");
      const sidecarDirs = fs.existsSync(sidecarsDir)
        ? fs.readdirSync(sidecarsDir, { withFileTypes: true }).filter((x) => x.isDirectory()).map((x) => x.name)
        : [];
      const hasMcp = fs.existsSync(path.join(fullDir, "mcp_config.json"));
      const hasRules = fs.existsSync(path.join(fullDir, "rules"));
      const hasHooks = fs.existsSync(path.join(fullDir, "hooks.json"));

      const sidecar = await inspectSidecarRuntime(dirName, fullDir, sidecarDataRoot, pluginDataRoot);

      // Plugin-specific read-only health/diagnostics
      let extraNote = "";
      let warningNote = "";
      let prismInfo = null;
      let powertoolsInfo = null;

      if (dirName === "agy-wallpaper-prism") {
        const prismDataDir = path.join(sidecarDataRoot, "agy-wallpaper-prism", "prism_studio", "data");
        const canary = readJsonSafe(path.join(prismDataDir, "canary.json"));
        const pcfg = readJsonSafe(path.join(prismDataDir, "config.json"));
        const cliPath = path.join(fullDir, "host", "cli.mjs");
        const canaryState = (canary && canary.state) || "idle";
        const skinEnabled = pcfg && typeof pcfg.skinEnabled === "boolean" ? pcfg.skinEnabled : true;
        if (canaryState === "tripped") {
          warningNote = `Canary 安全模式已触发 (${(canary && canary.trippedReason) || "boot_canary"})，皮肤已暂停`;
        } else {
          extraNote = `皮肤: ${skinEnabled ? "已开启" : "已暂停"} · Canary: ${canaryState}`;
        }
        prismInfo = {
          canaryState,
          skinEnabled,
          cliPath: fs.existsSync(cliPath) ? cliPath : "",
        };
      } else if (dirName === "usage-monitor") {
        const um = sidecar && sidecar.usageMonitorLease;
        if (sidecar && sidecar.online && um) {
          const bridgeTag = um.bridgePort > 0 ? ` · 桥接 :${um.bridgePort}` : "";
          const targetTag = um.targets > 0 ? ` · 顶栏挂载 ${um.aliveCount}/${um.targets}` : "";
          const roleTag = um.role ? ` · 模式: ${um.role}` : "";
          extraNote = `CDP 状态: ${um.syncState || "active"}${targetTag}${bridgeTag}${roleTag}`;
          if (um.targets > 0 && um.aliveCount === 0) {
            warningNote = "Usage Monitor Sidecar 在线，但 CDP 顶栏胶囊未挂载（请确认带 --remote-debugging-port=0 启动）";
          }
        }
      } else if (dirName === "agy-powertools") {
        const ptSettings = readJsonSafe(path.join(pluginDataRoot, "agy-powertools", "settings.json")) || {};
        const proxyEnabled = Boolean(ptSettings.proxyEnabled);
        const proxyForceHttp1 = Boolean(ptSettings.proxyForceHttp1);
        if (proxyEnabled || proxyForceHttp1) {
          warningNote = `Powertools 独立代理(${proxyEnabled ? "开" : "关"})/HTTP1.1(${proxyForceHttp1 ? "开" : "关"}) 已启用，可能与 H2 保活冲突`;
        } else {
          extraNote = "免 TUN 代理与强转 HTTP/1.1 已关闭（与 H2 保活兼容）";
        }
        powertoolsInfo = { proxyEnabled, proxyForceHttp1 };
      }

      let statusKind = "enabled";
      let statusLabel = "已启用";
      if (!hasManifest) {
        statusKind = "residual";
        statusLabel = "残余目录";
      } else if (!enabled) {
        statusKind = "disabled";
        statusLabel = "已禁用";
      }

      // Priority sort key: Sidecar plugins first, then user MCP/rules, then disabled/residual
      let sortWeight = 50;
      if (dirName === "agy-wallpaper-prism" || dirName === "agy-powertools") sortWeight = 10;
      else if (sidecarDirs.length > 0) sortWeight = 20;
      else if (hasMcp) sortWeight = 30;
      else if (!hasManifest || !enabled) sortWeight = 90;

      items.push({
        dirName,
        path: fullDir,
        hasManifest,
        name: (manifest && manifest.name) || dirName,
        displayName: (manifest && (manifest.displayName || manifest.name)) || dirName,
        version: (manifest && manifest.version) || "",
        description: (manifest && manifest.description) || (hasManifest ? "" : "缺少 plugin.json（历史数据或残留目录）"),
        enabled,
        statusKind,
        statusLabel,
        skillsCount,
        agentsCount,
        sidecarCount: sidecarDirs.length,
        hasMcp,
        hasRules,
        hasHooks,
        sidecar,
        extraNote,
        warningNote,
        prismInfo,
        powertoolsInfo,
        sortWeight,
      });
    }
  }

  items.sort((a, b) => a.sortWeight - b.sortWeight || a.displayName.localeCompare(b.displayName, "zh-CN"));

  return {
    scannedAt: new Date().toISOString(),
    pluginsRoot,
    pluginDataRoot,
    sidecarDataRoot,
    totalCount: items.length,
    onlineSidecarCount: items.filter((x) => x.sidecar && x.sidecar.online).length,
    plugins: items,
  };
}

const argv = process.argv.slice(2);
let outPath = "";
for (let i = 0; i < argv.length; i++) {
  if (argv[i] === "--out" && argv[i + 1]) {
    outPath = argv[++i];
  }
}

scanPlugins()
  .then((res) => {
    const json = JSON.stringify(res, null, 2);
    if (outPath) {
      fs.mkdirSync(path.dirname(outPath), { recursive: true });
      const tmp = `${outPath}.tmp`;
      fs.writeFileSync(tmp, json, "utf8");
      fs.renameSync(tmp, outPath);
    } else {
      process.stdout.write(json);
    }
  })
  .catch((err) => {
    process.stderr.write(String(err && err.stack ? err.stack : err));
    process.exit(1);
  });
