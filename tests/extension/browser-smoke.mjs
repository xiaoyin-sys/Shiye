// Run with Node 22+ and Playwright. Set SHIYE_TEST_BROWSER to the executable
// of a Chromium build that supports loading unpacked extensions from the CLI.
import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
import { once } from "node:events";
import { cp, mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import { createServer } from "node:http";
import { createRequire } from "node:module";
import { tmpdir } from "node:os";
import { basename, dirname, join } from "node:path";

const { chromium } = createRequire(import.meta.url)("playwright");
const id = "ckpnjnncekeidlkljdhgbdpfbaodojkp";
const root = await mkdtemp(join(tmpdir(), "shiye-smoke-"));
const folder = join(root, "extension");
const server = createServer((req, res) => {
  res.setHeader("Content-Type", "text/html; charset=utf-8");
  res.end(req.url === "/detail" ? '<textarea aria-label="草稿"></textarea>' :
    '<a href="/detail">填写报销单</a>');
});
let context;
try {
  server.listen(0, "127.0.0.1");
  await once(server, "listening");
  const url = "http://127.0.0.1:" + server.address().port + "/";
  await cp(new URL("../../extension/", import.meta.url), folder, { recursive: true });
  // Exercise the actual extension with only the native port substituted. This
  // keeps the test independent of user registration and installed desktop apps.
  const workerPath = join(folder, "background.js");
  const source = await readFile(workerPath, "utf8");
  assert.match(source, /createBridge\(chrome\.runtime,/);
  const mock = `
    globalThis.pending = new Map();
    const port = {
      onDisconnect: { addListener() {} },
      onMessage: { addListener(callback) { globalThis.receive = callback; } },
      postMessage(message) {
        if (message.type === "hello") {
          globalThis.client = message.browser;
          globalThis.receive({ type: "status", connected: true });
        } else {
          globalThis.pending.get(message.requestId)(message);
          globalThis.pending.delete(message.requestId);
        }
      },
      disconnect() {}
    };
    const host = { connectNative() { return port; } };
  `;
  await writeFile(workerPath, mock + source.replace("createBridge(chrome.runtime,", "createBridge(host,"));
  context = await chromium.launchPersistentContext(join(root, "profile"), {
    channel: "chromium",
    executablePath: process.env.SHIYE_TEST_BROWSER || undefined,
    headless: true,
    chromiumSandbox: true,
    timeout: 15000,
    ignoreDefaultArgs: ["--disable-extensions"],
    args: ["--disable-extensions-except=" + folder, "--load-extension=" + folder]
  });
  context.setDefaultTimeout(8000);
  const ours = w => w.url() === "chrome-extension://" + id + "/background.js";
  const worker = context.serviceWorkers().find(ours) ??
    await context.waitForEvent("serviceworker", { predicate: ours });
  const browser = await worker.evaluate(() => globalThis.client);
  assert.ok(["edge", "chrome"].includes(browser));
  console.log("Running " + browser + " in isolated profile, extension " + id);
  const open = (target = url) => worker.evaluate(message =>
    new Promise((resolve, reject) => {
      const timer = setTimeout(() => reject(new Error("No extension reply")), 8000);
      globalThis.pending.set(message.requestId, result => {
        clearTimeout(timer);
        resolve(result);
      });
      globalThis.receive(message);
    }), { type: "open", requestId: randomUUID(), appId: "expense", url: target });
  const manual = await context.newPage();
  await manual.goto(url);
  // In headless mode document.visibilityState may be "visible" for all tabs.
  // Read the browser's actual selected tab in this isolated test window.
  const selected = () => worker.evaluate(async () => {
    const [tab] = await chrome.tabs.query({ active: true, lastFocusedWindow: true });
    return tab?.id;
  });
  const manualId = await selected();
  assert.ok(Number.isInteger(manualId));
  const originalCount = context.pages().length;
  const pageReady = context.waitForEvent("page");
  const first = await open();
  assert.equal(first.action, "opened", JSON.stringify(first));
  const expense = await pageReady;
  await expense.getByText("填写报销单").click();
  await expense.getByLabel("草稿").fill("尚未提交的单据");
  const expenseId = await selected();
  assert.notEqual(expenseId, manualId);
  await worker.evaluate(id => chrome.tabs.update(id, { active: true }), manualId);
  assert.equal(await selected(), manualId);
  const clicks = await Promise.all([open(), open(), open()]);
  assert.ok(clicks.every(r => r.action === "focused"), JSON.stringify(clicks));
  assert.equal(context.pages().length, originalCount + 1);
  assert.equal(expense.url(), url + "detail");
  assert.equal(await expense.getByLabel("草稿").inputValue(), "尚未提交的单据");
  assert.equal(await selected(), expenseId);
  console.log("PASS separate manual tab, repeated activation, preserved draft");
  const movedId = await worker.evaluate(async ({ expenseId, manualId }) => {
    const original = await chrome.tabs.get(manualId);
    const moved = await chrome.windows.create({ tabId: expenseId });
    await chrome.windows.update(original.windowId, { focused: true });
    return moved.id;
  }, { expenseId, manualId });
  assert.equal((await open()).action, "focused");
  const currentWindow = await worker.evaluate(() => chrome.windows.getLastFocused());
  assert.equal(currentWindow.id, movedId);
  assert.equal(await expense.getByLabel("草稿").inputValue(), "尚未提交的单据");
  console.log("PASS focus after moving the tab to a different window");
  await expense.close();
  const reopened = context.waitForEvent("page");
  assert.equal((await open()).action, "opened");
  const restored = await reopened;
  await restored.waitForURL(url);
  assert.equal(context.pages().length, originalCount + 1);
  const edited = context.waitForEvent("page");
  assert.equal((await open(url + "detail")).action, "opened");
  await (await edited).waitForURL(url + "detail");
  assert.equal(restored.url(), url);
  console.log("PASS reopen after close, edited URL in separate tab");
  const popup = await context.newPage();
  await popup.goto("chrome-extension://" + id + "/popup.html");
  await popup.getByText("已连接到拾页").waitFor();
  await popup.getByRole("button", { name: "重新连接" }).click();
  await popup.getByText("已连接到拾页").waitFor();
  console.log("PASS status panel and reconnect");
} finally {
  await context?.close();
  server.close();
  if (dirname(root) === tmpdir() && basename(root).startsWith("shiye-smoke-")) {
    await rm(root, { force: true, recursive: true, maxRetries: 5 });
  }
}
