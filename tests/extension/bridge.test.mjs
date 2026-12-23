import assert from "node:assert/strict";
import { createHash, createPublicKey } from "node:crypto";
import { readFileSync } from "node:fs";
import test from "node:test";
import { createBridge } from "../../extension/bridge.mjs";

const extension = new URL("../../extension/", import.meta.url);

test("清单固定扩展 ID，禁用无痕并只申请通信与存储权限", () => {
  const manifest = JSON.parse(readFileSync(new URL("manifest.json", extension)));
  assert.equal(manifest.manifest_version, 3);
  assert.equal(manifest.incognito, "not_allowed");
  assert.deepEqual(manifest.permissions, ["nativeMessaging", "storage"]);
  assert.equal(manifest.host_permissions, undefined);
  const key = Buffer.from(manifest.key, "base64");
  createPublicKey({ type: "spki", format: "der", key });
  const hex = createHash("sha256").update(key).digest("hex").slice(0, 32);
  const id = [...hex].map(n => String.fromCharCode(97 + parseInt(n, 16))).join("");
  assert.equal(id, "ckpnjnncekeidlkljdhgbdpfbaodojkp");
  for (const [size, path] of Object.entries(manifest.icons)) {
    const png = readFileSync(new URL(path, extension));
    assert.equal(png.readUInt32BE(16), Number(size));
    assert.equal(png.readUInt32BE(20), Number(size));
  }
});

function event() {
  const listeners = [];
  return {
    addListener(listener) { listeners.push(listener); },
    emit(data) { return Promise.all(listeners.map(listener => listener(data))); }
  };
}

function harness(agent = "Chrome/123.0", manager = {}) {
  const ports = [];
  const timers = new Set();
  const runtime = {
    connectNative(host) {
      const port = {
        host, messages: [], onDisconnect: event(), onMessage: event(),
        postMessage(message) { this.messages.push(message); },
        disconnect() { return this.onDisconnect.emit(); }
      };
      ports.push(port);
      return port;
    }
  };
  const timer = {
    setTimeout(fn) { timers.add(fn); return fn; },
    clearTimeout(fn) { timers.delete(fn); }
  };
  function next() {
    const task = [...timers][0];
    timers.delete(task);
    task();
  }
  const states = [];
  const bridge = createBridge(runtime, manager, agent, info => states.push(info.state), timer);
  bridge.start();
  return { ports, timers, states, next, bridge };
}

test("两种浏览器均只建一个连接，握手后可等待和连接桌面客户端", async () => {
  for (const expected of ["chrome", "edge"]) {
    const userAgent = expected === "edge" ? "Chrome/123.0 Safari/537.36 Edg/123.0" : "Chrome/123.0";
    const { ports, states, timers, bridge } = harness(userAgent);
    bridge.start();
    assert.equal(ports.length, 1);
    assert.equal(ports[0].host, "com.shiye.bridge");
    assert.deepEqual(ports[0].messages[0], { type: "hello", browser: expected });
    for (const connected of [false, true, false]) {
      await ports[0].onMessage.emit({ type: "status", connected });
    }
    assert.deepEqual(states, ["connecting", "waiting", "connected", "waiting"]);
    assert.equal(timers.size, 0);
    assert.deepEqual(bridge.status(), { state: "waiting", browser: expected });
  }
});

test("握手超时或主机崩溃只进行有限次重试，仍可手动重连", async () => {
  const { ports, timers, next, bridge } = harness();
  next(); // Silent host
  for (let i = 1; i <= 4; i++) {
    next();
    await ports[i].onMessage.emit({ type: "status", connected: true });
    await ports[i].disconnect();
  }
  assert.equal(timers.size, 0);
  assert.equal(bridge.status().state, "offline");
  bridge.reconnect();
  assert.equal(ports.length, 6);
  await ports.at(-1).onMessage.emit({ type: "status", connected: true });
  assert.equal(bridge.status().state, "connected");
  assert.equal(timers.size, 0);
});

test("重连和桌面断开时不把积压的请求或响应交给新会话", async () => {
  let calls = 0;
  const result = { type: "result", requestId: "1", ok: true, action: "opened" };
  const { ports, bridge } = harness("Chrome/125", {
    async open(command, isCurrent) {
      await Promise.resolve();
      if (isCurrent()) calls++;
      return result;
    }
  });
  const request = { type: "open", requestId: "1", appId: "42", url: "https://example.test/" };
  const connected = { type: "status", connected: true };
  await ports[0].onMessage.emit(connected);
  const pending = ports[0].onMessage.emit(request);
  bridge.reconnect();
  await pending;
  await ports[0].onMessage.emit(request);
  assert.equal(ports[0].messages.length, 1);
  await ports[1].onMessage.emit(connected);
  const queued = ports[1].onMessage.emit(request);
  await ports[1].onMessage.emit({ type: "status", connected: false });
  await queued;
  assert.equal(calls, 0);
  await ports[1].onMessage.emit(connected);
  await ports[1].onMessage.emit(request);
  assert.equal(calls, 1);
  assert.deepEqual(ports[1].messages.slice(1), [result]);
});
