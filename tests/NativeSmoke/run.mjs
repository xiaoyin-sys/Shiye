// Build with: dotnet build tests/NativeSmoke -c Release
// Then run: node tests/NativeSmoke/run.mjs edge <path-to-msedge.exe>
//       or: node tests/NativeSmoke/run.mjs chrome <path-to-Chrome-for-Testing>
// Requires Playwright and Node 22+. Runs a genuine native messaging session.
import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { cp, mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import { createServer } from "node:http";
import { createRequire } from "node:module";
import { tmpdir } from "node:os";
import { basename, dirname, join } from "node:path";
import { createInterface } from "node:readline";
import { setTimeout as delay } from "node:timers/promises";

const { chromium } = createRequire(import.meta.url)("playwright");
const [browser, executablePath] = process.argv.slice(2);
assert.ok(["edge", "chrome"].includes(browser) && executablePath);
const temp = await mkdtemp(join(tmpdir(), "shiye-native-"));
const extension = join(temp, "extension");
const id = "ckpnjnncekeidlkljdhgbdpfbaodojkp";
const server = createServer((req, res) => {
  res.setHeader("content-type", "text/html; charset=utf-8");
  res.end(req.url === "/detail" ? '<textarea aria-label="草稿"></textarea>' :
    '<a href="/detail">填写报销单</a>');
});
const app = spawn(join(import.meta.dirname, "bin/Release/net10.0-windows/NativeSmoke.exe"), [browser],
  { windowsHide: true, stdio: ["pipe", "pipe", "inherit"] });
const terminated = once(app, "exit");
const lines = createInterface({ input: app.stdout })[Symbol.asyncIterator]();
async function request(command) {
  if (command) app.stdin.write(command + "\n");
  const { value, done } = await lines.next();
  assert.ok(!done, "Native test process terminated early");
  return value;
}
async function connected() {
  for (let attempt = 0; attempt < 100; attempt++) {
    if (await request("status") === "connected") return;
    await delay(100);
  }
  throw new Error("The real extension could not connect to the desktop pipe.");
}
let context;
try {
  const name = await request();
  assert.match(name, /^com\.shiye\.test_[0-9a-f]{32}$/);
  console.log("Isolated native host " + name);
  server.listen(0, "127.0.0.1");
  await once(server, "listening");
  const url = "http://127.0.0.1:" + server.address().port + "/";
  await cp(new URL("../../extension/", import.meta.url), extension, { recursive: true });
  const adapter = join(extension, "bridge.mjs");
  const source = await readFile(adapter, "utf8");
  assert.ok(source.includes('"com.shiye.bridge"'));
  await writeFile(adapter, source.replace('"com.shiye.bridge"', JSON.stringify(name)));
  const launch = (...extra) => chromium.launchPersistentContext(join(temp, "profile"), {
    channel: "chromium", executablePath, chromiumSandbox: true, headless: true,
    timeout: 15000, ignoreDefaultArgs: ["--disable-extensions"],
    args: ["--disable-extensions-except=" + extension, "--load-extension=" + extension, ...extra]
  });
  context = await launch();
  context.setDefaultTimeout(10000);
  const ours = worker => worker.url() === "chrome-extension://" + id + "/background.js";
  const worker = context.serviceWorkers().find(ours) ??
    await context.waitForEvent("serviceworker", { predicate: ours });
  console.log("Testing " + browser + " " + context.browser()?.version() + ", worker " + worker.url());
  await connected();
  console.log("PASS real extension / native bridge / desktop handshake");
  const selected = () => worker.evaluate(async () => {
    const [tab] = await chrome.tabs.query({ active: true, lastFocusedWindow: true });
    return tab?.id;
  });
  const manual = await context.newPage();
  await manual.goto(url);
  const manualId = await selected();
  assert.ok(Number.isInteger(manualId));
  const before = context.pages().length;
  const ready = context.waitForEvent("page");
  assert.equal(await request(url), "opened");
  const tab = await ready;
  await tab.getByText("填写报销单").click();
  await tab.getByLabel("草稿").fill("未提交的报销单");
  const appTabId = await selected();
  assert.notEqual(appTabId, manualId);
  await worker.evaluate(id => chrome.tabs.update(id, { active: true }), manualId);
  assert.equal(await selected(), manualId);
  assert.equal(await request(url), "focused");
  assert.equal(await selected(), appTabId);
  assert.equal(tab.url(), url + "detail");
  assert.equal(await tab.getByLabel("草稿").inputValue(), "未提交的报销单");
  assert.equal(context.pages().length, before + 1);
  console.log("PASS manual tab untouched, app tab selected, form and detail URL preserved");

  assert.equal(await request("restart"), "restarted");
  await connected();
  assert.equal(await request(url), "focused");
  assert.equal(await selected(), appTabId);
  assert.equal(await tab.getByLabel("草稿").inputValue(), "未提交的报销单");
  await tab.close();
  const reopened = context.waitForEvent("page");
  assert.equal(await request(url), "opened");
  await (await reopened).waitForURL(url);
  assert.equal(context.pages().length, before + 1);
  console.log("PASS desktop restart retains association, closed tab reopens exactly once");

  await context.close();
  context = await launch("--restore-last-session");
  context.setDefaultTimeout(10000);
  await connected();
  const restored = context.pages().filter(p => p.url() === url);
  // Some test builds do not restore browser tabs in headless mode.
  const newPage = context.waitForEvent("page");
  assert.equal(await request(url), "opened");
  const fresh = await newPage;
  await fresh.waitForURL(url);
  assert.ok(restored.every(p => !p.isClosed() && p !== fresh && p.url() === url));
  assert.equal(await request(url), "focused");
  console.log("PASS full browser restart starts a fresh association, restored tabs retained: " + restored.length);
} finally {
  try {
    await context?.close();
  } finally {
    if (app.exitCode === null) app.stdin.end("stop\n");
    const [code] = await terminated;
    server.close();
    if (dirname(temp) === tmpdir() && basename(temp).startsWith("shiye-native-"))
      await rm(temp, { recursive: true, force: true, maxRetries: 5 });
    assert.equal(code, 0, "Native host registration cleanup failed");
    console.log("PASS isolated registry, manifest and profile cleanup");
  }
}
