import fs from "node:fs";
import path from "node:path";
import crypto from "node:crypto";
import { execFileSync } from "node:child_process";
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";

const require = createRequire(import.meta.url);
const { buildSeaBundle } = require("./gen-sea-bundle.cjs");

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const REPO_ROOT = path.resolve(__dirname, "..");
const SRC_DIR = path.join(REPO_ROOT, "src", "KeepAliveTray");
const BUILD_DIR = path.join(REPO_ROOT, "build");
const DIST_DIR = path.join(REPO_ROOT, "dist");

const FW_DIR = "C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319";
const CSC_EXE = path.join(FW_DIR, "csc.exe");

const LITE_EXE_NAME = "Antigravity-H2-KeepAlive-Lite-win-x64.exe";
const STANDALONE_ZIP_NAME = "Antigravity-H2-KeepAlive-Standalone-win-x64.zip";
const CLI_CMD_NAME = "Antigravity_H2_KeepAlive_CLI.cmd";

function ensureCleanDir(dir) {
  fs.rmSync(dir, { recursive: true, force: true });
  fs.mkdirSync(dir, { recursive: true });
}

function sha256File(filePath) {
  const hash = crypto.createHash("sha256");
  hash.update(fs.readFileSync(filePath));
  return hash.digest("hex");
}

function compileWpfExe(outExePath) {
  if (!fs.existsSync(CSC_EXE)) {
    throw new Error("C# compiler not found at " + CSC_EXE);
  }
  const csFiles = fs
    .readdirSync(SRC_DIR)
    .filter((f) => f.endsWith(".cs"))
    .sort()
    .map((f) => path.join(SRC_DIR, f));

  const refs = [
    "System.dll",
    "System.Core.dll",
    "System.Xml.dll",
    "System.Xaml.dll",
    "System.Net.Http.dll",
    "System.Web.Extensions.dll",
    "System.Management.dll",
    "System.Drawing.dll",
    "System.Windows.Forms.dll",
    path.join(FW_DIR, "WPF", "WindowsBase.dll"),
    path.join(FW_DIR, "WPF", "PresentationCore.dll"),
    path.join(FW_DIR, "WPF", "PresentationFramework.dll"),
  ];

  const resources = [
    [path.join(REPO_ROOT, "tray", "panel.xaml"), "panel.xaml"],
    [path.join(REPO_ROOT, "Antigravity_H2_KeepAlive.cmd"), "Antigravity_H2_KeepAlive.cmd"],
    [path.join(REPO_ROOT, "tray", "run-keepalive-node.cjs"), "run-keepalive-node.cjs"],
    [path.join(REPO_ROOT, "tray", "plugins-inspect.mjs"), "plugins-inspect.mjs"],
  ];

  const args = [
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/utf8output",
    "/codepage:65001",
    "/win32manifest:" + path.join(SRC_DIR, "app.manifest"),
    "/win32icon:" + path.join(SRC_DIR, "app.ico"),
    "/out:" + outExePath,
    ...refs.map((r) => "/r:" + r),
    ...resources.map(([file, id]) => `/resource:${file},${id}`),
    ...csFiles,
  ];

  fs.mkdirSync(path.dirname(outExePath), { recursive: true });
  try {
    execFileSync(CSC_EXE, args, { stdio: "inherit", cwd: REPO_ROOT });
  } catch (err) {
    throw new Error("csc.exe compilation failed with exit code " + (err.status || 1));
  }
  const st = fs.statSync(outExePath);
  console.log(`[OK] Built WPF EXE: ${outExePath} (${(st.size / 1024).toFixed(1)} KB)`);
}

function buildStandaloneEngine(outEngineExe) {
  const bundlePath = path.join(BUILD_DIR, "sea-bundle.cjs");
  buildSeaBundle(REPO_ROOT, bundlePath);

  const seaCfgPath = path.join(BUILD_DIR, "sea-config.json");
  fs.mkdirSync(path.dirname(outEngineExe), { recursive: true });
  const seaCfg = {
    main: bundlePath,
    output: outEngineExe,
    disableExperimentalSEAWarning: true,
    useCodeCache: false,
  };
  fs.writeFileSync(seaCfgPath, JSON.stringify(seaCfg, null, 2), "utf8");

  console.log(`[BUILD] Running node --build-sea (Node ${process.versions.node})...`);
  execFileSync(process.execPath, ["--build-sea=" + seaCfgPath], {
    stdio: "inherit",
    cwd: REPO_ROOT,
  });

  if (!fs.existsSync(outEngineExe)) {
    throw new Error("SEA engine was not created at " + outEngineExe);
  }
  const st = fs.statSync(outEngineExe);
  console.log(`[OK] Built SEA engine: ${outEngineExe} (${(st.size / (1024 * 1024)).toFixed(2)} MB)`);
}

function createZipWithTar(stageDir, outZipPath) {
  fs.rmSync(outZipPath, { force: true });
  const tarExe = path.join(process.env.WINDIR || "C:\\Windows", "System32", "tar.exe");
  const items = fs.readdirSync(stageDir);
  execFileSync(tarExe, ["-a", "-c", "-f", outZipPath, ...items], {
    cwd: stageDir,
    stdio: "inherit",
  });
  const st = fs.statSync(outZipPath);
  console.log(`[OK] Packaged ZIP: ${outZipPath} (${(st.size / (1024 * 1024)).toFixed(2)} MB)`);
}

function parseArgValue(flag) {
  const idx = process.argv.indexOf(flag);
  return idx >= 0 && process.argv[idx + 1] ? process.argv[idx + 1] : "";
}

function main() {
  const liteOnly = process.argv.includes("--lite-only");
  const customOut = parseArgValue("--out-dir");
  const outDir = customOut ? path.resolve(REPO_ROOT, customOut) : DIST_DIR;
  fs.mkdirSync(BUILD_DIR, { recursive: true });
  fs.mkdirSync(outDir, { recursive: true });

  // 1. Build Lite single-file green EXE
  const liteExe = path.join(outDir, LITE_EXE_NAME);
  compileWpfExe(liteExe);

  // Copy CLI .cmd artifact
  const cliOut = path.join(outDir, CLI_CMD_NAME);
  fs.copyFileSync(path.join(REPO_ROOT, "Antigravity_H2_KeepAlive.cmd"), cliOut);

  const artifacts = [liteExe, cliOut];

  // 2. Build Standalone zero-dependency portable ZIP (same WPF EXE + engine/h2-engine.exe)
  if (!liteOnly) {
    const stageDir = path.join(BUILD_DIR, "standalone-stage");
    ensureCleanDir(stageDir);
    const engineExe = path.join(stageDir, "engine", "h2-engine.exe");
    buildStandaloneEngine(engineExe);

    fs.copyFileSync(liteExe, path.join(stageDir, "Antigravity-H2-KeepAlive.exe"));
    fs.copyFileSync(path.join(REPO_ROOT, "README.md"), path.join(stageDir, "README.md"));

    const standaloneZip = path.join(outDir, STANDALONE_ZIP_NAME);
    createZipWithTar(stageDir, standaloneZip);
    artifacts.push(standaloneZip);
  }

  // 3. Write SHA256SUMS.txt
  const sums = artifacts.map((fp) => `${sha256File(fp)}  ${path.basename(fp)}`).join("\n") + "\n";
  const sumsPath = path.join(outDir, "SHA256SUMS.txt");
  fs.writeFileSync(sumsPath, sums, "utf8");
  console.log("\n=== Release Checksums (SHA256SUMS.txt) ===\n" + sums.trim());
}

main();
