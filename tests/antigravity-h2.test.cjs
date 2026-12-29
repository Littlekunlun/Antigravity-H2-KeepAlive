"use strict";

// Offline unit tests for the Antigravity HTTP/2 KeepAlive core (no external traffic).
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const http2 = require("node:http2");
const https = require("node:https");
const net = require("node:net");
const tls = require("node:tls");
const crypto = require("node:crypto");
const { once } = require("node:events");
const { setTimeout: wait } = require("node:timers/promises");

const cmdFile = path.resolve(__dirname, "../Antigravity_H2_KeepAlive.cmd");
const source = fs.readFileSync(cmdFile, "utf8").split("\n//@@NODE_JS_START@@")[1].split("main().catch(")[0];
const LOOP = "127.0.0.1";
const TEST_HOST = "daily-cloudcode-pa.googleapis.com";

async function createFixture(t) {
  const memory = new Map();
  const fakeFs = {
    existsSync: (k) => memory.has(k),
    writeFileSync: (k, v) => memory.set(k, v),
    readFileSync: (k) => memory.get(k),
    mkdirSync() {},
  };
  let origin;
  let certs;
  const logs = [];
  const calls = [];

  const load = (name) => {
    if (name === "node:fs") return fakeFs;
    if (name === "node:net") {
      return {
        connect: () => net.connect(origin.address().port, LOOP),
      };
    }
    if (name === "node:tls") {
      return {
        createSecureContext: tls.createSecureContext.bind(tls),
        TLSSocket: tls.TLSSocket,
        connect: (options) =>
          tls.connect({
            ...options,
            servername: TEST_HOST,
            ca: memory.get(certs.caCertPath),
          }),
      };
    }
    return require(name);
  };

  const core = new Function(
    "require",
    "__filename",
    "__dirname",
    "console",
    source + "\nreturn { createKeepAliveProxy, ensureCerts, parseArgs };"
  )(load, cmdFile, path.dirname(cmdFile), {
    log: (...args) => logs.push(args.join(" ")),
  });

  certs = core.ensureCerts(new Set([TEST_HOST]));
  origin = http2.createSecureServer({ cert: certs.leafCert, key: certs.leafKey });
  let pings = 0;
  const sessions = new Set();
  origin.on("session", (s) => {
    sessions.add(s);
    s.on("ping", () => pings++);
    s.on("close", () => sessions.delete(s));
    s.on("error", () => {});
  });
  origin.on("stream", (stream, headers) => {
    stream.on("error", () => {});
    calls.push({ stream, headers });
  });
  origin.listen(0, LOOP);
  await once(origin, "listening");

  const opts = {
    port: 0,
    pingMs: 1000,
    mitmHosts: new Set([TEST_HOST]),
    quiet: false,
  };
  const { server, h2Pool } = core.createKeepAliveProxy(opts, certs, null);
  server.listen(0, LOOP);
  await once(server, "listening");

  t.after(() => {
    for (const entry of h2Pool.values()) entry.session?.destroy();
    for (const s of sessions) s.destroy();
    server.closeAllConnections?.();
    server.close();
    origin.close();
  });

  return {
    origin,
    proxyPort: server.address().port,
    caPem: memory.get(certs.caCertPath),
    h2Pool,
    logs,
    calls,
    pings: () => pings,
  };
}

function sendViaConnect(proxyPort, caPem, method, reqPath, bodyBuf) {
  return new Promise((resolve, reject) => {
    const raw = net.connect(proxyPort, LOOP);
    let headBuf = Buffer.alloc(0);
    const onConnectData = (chunk) => {
      headBuf = Buffer.concat([headBuf, chunk]);
      const idx = headBuf.indexOf("\r\n\r\n");
      if (idx === -1) return;
      raw.off("data", onConnectData);
      const rest = headBuf.subarray(idx + 4);
      if (rest.length) raw.unshift(rest);

      const sock = tls.connect({
        socket: raw,
        servername: TEST_HOST,
        ca: caPem,
        ALPNProtocols: ["http/1.1"],
      });
      const req = https.request(
        {
          host: TEST_HOST,
          path: reqPath,
          method,
          headers: {
            "Content-Length": bodyBuf.length,
            Connection: "close",
          },
          createConnection: () => sock,
        },
        (res) => {
          const chunks = [];
          res.on("data", (c) => chunks.push(c));
          res.on("end", () => {
            resolve({
              statusLine: `HTTP/${res.httpVersion} ${res.statusCode} ${res.statusMessage}`,
              statusCode: res.statusCode,
              body: Buffer.concat(chunks).toString("utf8"),
            });
          });
        }
      );
      req.on("error", reject);
      if (bodyBuf.length > 0) req.write(bodyBuf);
      req.end();
    };
    raw.on("error", reject);
    raw.on("data", onConnectData);
    raw.once("connect", () => {
      raw.write(`CONNECT ${TEST_HOST}:443 HTTP/1.1\r\nHost: ${TEST_HOST}:443\r\n\r\n`);
    });
  });
}

test("MITM H2 upgrade handles large upload with SHA-256 integrity and H2 PING keepalive", async (t) => {
  const f = await createFixture(t);
  const payload = crypto.randomBytes(3 * 1024 * 1024);
  const expectedHash = crypto.createHash("sha256").update(payload).digest("hex");
  let gotHash = "";
  let gotLen = 0;
  let pingsBeforeResp = 0;

  f.origin.on("stream", async (stream) => {
    const h = crypto.createHash("sha256");
    for await (const chunk of stream) {
      h.update(chunk);
      gotLen += chunk.length;
    }
    gotHash = h.digest("hex");
    await wait(2300);
    pingsBeforeResp = f.pings();
    stream.respond({ ":status": 200, "content-type": "text/event-stream" });
    stream.end("data: ok\n\n");
  });

  const res = await sendViaConnect(f.proxyPort, f.caPem, "POST", "/v1internal:streamGenerateContent?alt=sse", payload);
  assert.match(res.statusLine, /^HTTP\/1\.1 200\b/);
  assert.equal(res.body, "data: ok\n\n");
  assert.equal(gotLen, payload.length);
  assert.equal(gotHash, expectedHash);
  assert.ok(pingsBeforeResp >= 1, "expected at least one H2 PING during idle think wait");
  assert.ok(f.logs.some((l) => l.includes("PING ACK")));
  assert.equal([...f.h2Pool.values()][0].activeStreams, 0);
});

test("cancelling client request never logs misleading [OK ]", async (t) => {
  const f = await createFixture(t);
  const streamReady = once(f.origin, "stream");

  const raw = net.connect(f.proxyPort, LOOP);
  await once(raw, "connect");
  raw.write(`CONNECT ${TEST_HOST}:443 HTTP/1.1\r\nHost: ${TEST_HOST}:443\r\n\r\n`);
  await once(raw, "data");

  const sock = tls.connect({
    socket: raw,
    servername: TEST_HOST,
    ca: f.caPem,
    ALPNProtocols: ["http/1.1"],
  });
  sock.on("error", () => {});
  await once(sock, "secureConnect");
  sock.write(`POST /v1internal:streamGenerateContent?alt=sse HTTP/1.1\r\nHost: ${TEST_HOST}\r\nContent-Length: 4\r\n\r\ntest`);

  const [upStream] = await streamReady;
  const closed = once(upStream, "close");
  sock.destroy();
  await closed;
  await wait(80);

  assert.doesNotMatch(f.logs.join("\n"), /\[OK \]/);
  assert.equal([...f.h2Pool.values()][0].activeStreams, 0);
});

test("ENHANCE_YOUR_CALM drains old H2 session smoothly while active stream completes", async (t) => {
  const f = await createFixture(t);
  let nextStream = once(f.origin, "stream");
  const req1 = sendViaConnect(f.proxyPort, f.caPem, "POST", "/v1internal:streamGenerateContent?alt=sse", Buffer.from("one"));
  const [s1] = await nextStream;
  s1.resume();
  const oldEntry = [...f.h2Pool.values()][0];

  nextStream = once(f.origin, "stream");
  const req2 = sendViaConnect(f.proxyPort, f.caPem, "POST", "/v1internal:streamGenerateContent?alt=sse", Buffer.from("two")).catch(() => null);
  const [s2] = await nextStream;
  assert.equal(s2.session, s1.session);
  s2.close(http2.constants.NGHTTP2_ENHANCE_YOUR_CALM);
  await req2;

  assert.equal(oldEntry.draining, true);
  assert.equal(oldEntry.activeStreams, 1);

  nextStream = once(f.origin, "stream");
  const req3 = sendViaConnect(f.proxyPort, f.caPem, "POST", "/v1internal:streamGenerateContent?alt=sse", Buffer.from("three"));
  const [s3] = await nextStream;
  s3.resume();
  assert.notEqual(s3.session, s1.session);

  s3.respond({ ":status": 200 });
  s3.end("fresh");
  s1.respond({ ":status": 200 });
  s1.end("held");

  const [r1, r3] = await Promise.all([req1, req3]);
  assert.equal(r1.body, "held");
  assert.equal(r3.body, "fresh");
  assert.equal(oldEntry.activeStreams, 0);
});

test("uplink-independent PING still fires during continuous downlink SSE stream", async (t) => {
  const f = await createFixture(t);
  let pingsDuringStream = 0;

  f.origin.on("stream", async (stream) => {
    stream.resume();
    stream.respond({ ":status": 200, "content-type": "text/event-stream" });
    for (let i = 0; i < 9; i++) {
      stream.write(`data: chunk-${i}\n\n`);
      await wait(300);
    }
    pingsDuringStream = f.pings();
    stream.end("data: done\n\n");
  });

  const res = await sendViaConnect(f.proxyPort, f.caPem, "POST", "/v1internal:streamGenerateContent?alt=sse", Buffer.from("hi"));
  assert.equal(res.statusCode, 200);
  assert.ok(res.body.includes("data: done"));
  assert.ok(pingsDuringStream >= 1, `expected >=1 uplink PING during 2.7s continuous downlink, got ${pingsDuringStream}`);
});
