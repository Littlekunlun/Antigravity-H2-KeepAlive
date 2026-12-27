import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { execFileSync } from "node:child_process";
import { fileURLToPath } from "node:url";

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const REPO_ROOT = path.resolve(__dirname, "..");
const CSC_EXE = "C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe";

function run(cmd, args, opts = {}) {
  execFileSync(cmd, args, { stdio: "inherit", cwd: REPO_ROOT, ...opts });
}

function main() {
  console.log("=== [1/3] Running Node.js Antigravity H2 core unit tests ===");
  run(process.execPath, ["--test", path.join(REPO_ROOT, "tests", "antigravity-h2.test.cjs")]);

  console.log("\n=== [2/3] Compiling & running C# core unit tests ===");
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "h2-cs-tests-"));
  try {
    const testExe = path.join(tmpDir, "KeepAliveTray.Tests.exe");
    const srcFiles = [
      "NativeMethods.cs",
      "Models.cs",
      "RuntimeResolver.cs",
    ].map((f) => path.join(REPO_ROOT, "src", "KeepAliveTray", f));
    srcFiles.push(path.join(REPO_ROOT, "tests", "KeepAliveTray.Tests.cs"));

    run(CSC_EXE, [
      "/nologo",
      "/target:exe",
      "/platform:x64",
      "/optimize+",
      "/utf8output",
      "/codepage:65001",
      "/out:" + testExe,
      "/r:System.dll",
      "/r:System.Core.dll",
      "/r:System.Web.Extensions.dll",
      "/r:System.Net.Http.dll",
      ...srcFiles,
    ]);
    run(testExe, []);
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }

  const distIdx = process.argv.indexOf("--dist-dir");
  const distDir = distIdx >= 0 && process.argv[distIdx + 1]
    ? path.resolve(REPO_ROOT, process.argv[distIdx + 1])
    : path.join(REPO_ROOT, "dist");
  const liteExe = path.join(distDir, "Antigravity-H2-KeepAlive-Lite-win-x64.exe");
  if (fs.existsSync(liteExe)) {
    console.log("\n=== [3/3] Running built Lite EXE UI self-test ===");
    const out = execFileSync(liteExe, ["--self-test-ui"], { encoding: "utf8" }).trim();
    console.log(out);
    if (!out.includes("UI_SELF_TEST_OK")) {
      throw new Error("Lite EXE UI self-test failed: " + out);
    }
  } else {
    console.log("\n=== [3/3] Skipped EXE UI self-test (run scripts/build-release.mjs first) ===");
  }

  console.log("\nAll tests passed.");
}

main();
