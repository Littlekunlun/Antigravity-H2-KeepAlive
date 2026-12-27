"use strict";

/**
 * Generates the self-contained CommonJS bundle for Node.js SEA (`h2-engine.exe`).
 * Combines the single-source JS core from Antigravity_H2_KeepAlive.cmd,
 * tray/run-keepalive-node.cjs, and tray/plugins-inspect.mjs without duplicating logic.
 */

const fs = require("node:fs");
const path = require("node:path");

function extractEmbeddedCore(cmdFilePath) {
  const raw = fs.readFileSync(cmdFilePath, "utf8");
  const marker = "\n//@@NODE_JS_START@@";
  const idx = raw.indexOf(marker);
  if (idx < 0) {
    throw new Error("NODE_JS_START marker missing in " + cmdFilePath);
  }
  return raw.slice(idx + marker.length);
}

function convertPluginsInspectToCjs(mjsFilePath) {
  let src = fs.readFileSync(mjsFilePath, "utf8");
  src = src.replace(/^import\s+fs\s+from\s+"node:fs";\r?\n/m, 'const fs = require("node:fs");\n');
  src = src.replace(/^import\s+path\s+from\s+"node:path";\r?\n/m, 'const path = require("node:path");\n');
  src = src.replace(/^import\s+os\s+from\s+"node:os";\r?\n/m, 'const os = require("node:os");\n');
  src = src.replace(/^import\s+http\s+from\s+"node:http";\r?\n/m, 'const http = require("node:http");\n');
  return src;
}

function buildSeaBundle(repoRoot, outBundlePath) {
  const cmdPath = path.join(repoRoot, "Antigravity_H2_KeepAlive.cmd");
  const runnerPath = path.join(repoRoot, "tray", "run-keepalive-node.cjs");
  const pluginsPath = path.join(repoRoot, "tray", "plugins-inspect.mjs");

  const coreSrc = extractEmbeddedCore(cmdPath);
  const runnerSrc = fs.readFileSync(runnerPath, "utf8");
  const pluginsCjs = convertPluginsInspectToCjs(pluginsPath);

  // Patch runnerSrc so when invoked in SEA mode with "__EMBEDDED_CORE__", it executes embedded source directly.
  const patchedRunner = runnerSrc.replace(
    'const src = fs.readFileSync(cmdPath, "utf8");',
    'const src = (cmdPath === "__EMBEDDED_CORE__" && globalThis.__H2_EMBEDDED_CMD_SRC__) ? globalThis.__H2_EMBEDDED_CMD_SRC__ : fs.readFileSync(cmdPath, "utf8");'
  );
  if (patchedRunner === runnerSrc) {
    throw new Error("Failed to patch runner source for SEA embedding.");
  }

  const bundle = [
    '"use strict";',
    "// Auto-generated Node SEA entry from single-source repo files.",
    "const EMBEDDED_CMD_SRC = " + JSON.stringify("\n//@@NODE_JS_START@@" + coreSrc) + ";",
    "globalThis.__H2_EMBEDDED_CMD_SRC__ = EMBEDDED_CMD_SRC;",
    "const mode = process.argv[2] || 'relay';",
    "if (mode === 'plugins') {",
    "  process.argv = [process.argv[0], 'plugins-inspect.cjs', ...process.argv.slice(3)];",
    "  (function() {",
    pluginsCjs,
    "  })();",
    "} else if (mode === 'relay') {",
    "  process.argv = [process.argv[0], 'run-keepalive-node.cjs', '__EMBEDDED_CORE__', ...process.argv.slice(3)];",
    "  (function() {",
    patchedRunner,
    "  })();",
    "} else if (mode === 'cli') {",
    "  const vm = require('node:vm');",
    "  process.argv = [process.argv[0], 'Antigravity_H2_KeepAlive.cmd', ...process.argv.slice(3)];",
    "  const m = '\\n//@@NODE_JS_START@@';",
    "  const i = EMBEDDED_CMD_SRC.indexOf(m);",
    "  vm.runInThisContext('(function(require,__filename,__dirname){' + EMBEDDED_CMD_SRC.slice(i + m.length) + '\\n})', { filename: 'Antigravity_H2_KeepAlive.cmd' })(require, 'Antigravity_H2_KeepAlive.cmd', process.cwd());",
    "} else if (mode === '--version' || mode === 'version') {",
    "  console.log('h2-engine 2.0.0 (node ' + process.versions.node + ')');",
    "} else {",
    "  console.error('Usage: h2-engine.exe <relay|plugins|cli|version> [args...]');",
    "  process.exit(2);",
    "}",
    "",
  ].join("\n");

  fs.mkdirSync(path.dirname(outBundlePath), { recursive: true });
  fs.writeFileSync(outBundlePath, bundle, "utf8");
  return outBundlePath;
}

if (require.main === module) {
  const repoRoot = path.resolve(__dirname, "..");
  const out = process.argv[2] || path.join(repoRoot, "build", "sea-bundle.cjs");
  buildSeaBundle(repoRoot, out);
  console.log("Generated SEA bundle:", out);
}

module.exports = { buildSeaBundle };
