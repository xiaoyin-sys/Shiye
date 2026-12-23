import test from "node:test";
import assert from "node:assert/strict";
import { createTabManager } from "../../extension/tabs.mjs";

const home = "https://expense.example.test/";
const request = (requestId, url = home, appId = "expense") =>
  ({ type: "open", requestId, appId, url });

function fakeBrowser() {
  // No history, tabs.query(), tab URLs or host permissions available to the extension.
  const pages = new Map();
  const frames = new Map([[1, { id: 1, focused: true, state: "normal" }]]);
  const saved = {};
  let sequence = 0;
  const api = {
    storage: {
      session: {
        async get() { return structuredClone(saved); },
        async set(value) { Object.assign(saved, structuredClone(value)); }
      }
    },
    tabs: {
      async create({ url, windowId }) {
        const id = ++sequence;
        pages.set(id, { url, windowId });
        return { id, windowId };
      },
      async update(id, changes) {
        const page = pages.get(id);
        if (!page) throw new Error("No tab with id: " + id + ".");
        assert.deepEqual(changes, { active: true });
        frames.get(page.windowId).activeId = id;
        return { id, windowId: page.windowId };
      }
    },
    windows: {
      async getAll(options) {
        assert.deepEqual(options, { windowTypes: ["normal"], populate: false });
        return [...frames.values()];
      },
      async create({ url }) {
        const win = { id: 2, state: "normal", focused: true };
        frames.set(win.id, win);
        return { ...win, tabs: [await api.tabs.create({ url, windowId: win.id })] };
      },
      async get(id) { return frames.get(id); },
      async update(id, changes) {
        const win = frames.get(id);
        if (changes.focused && win.state === "minimized") throw new Error("Window minimized");
        Object.assign(win, changes);
      }
    }
  };
  return { api, pages, frames, saved, manager: createTabManager(api) };
}

test("只切回工作台打开的原标签，保留详情页和输入，恢复移动后最小化的窗口", async () => {
  const { manager, pages, api, frames } = fakeBrowser();
  await api.tabs.create({ url: home, windowId: 1 }); // manually opened
  assert.deepEqual(await manager.open(request("a")), {
    type: "result", requestId: "a", action: "opened", ok: true
  });
  assert.equal(frames.get(1).activeId, 2);
  frames.set(3, { id: 3, state: "minimized", focused: false });
  const edited = { url: home + "detail/42", draft: "未提交", windowId: 3 };
  pages.set(2, { ...edited });
  assert.equal((await manager.open(request("b"))).action, "focused");
  assert.deepEqual(pages.get(2), edited);
  assert.equal(pages.size, 2);
  assert.deepEqual(frames.get(3), { id: 3, state: "normal", focused: true, activeId: 2 });
});

test("不同入口独立复用，改链接新开，不覆盖已有页面", async () => {
  const { manager, pages, frames } = fakeBrowser();
  await manager.open(request("a"));
  await manager.open(request("b", home, "second"));
  await manager.open(request("c", home + "#/invoices"));
  assert.equal(pages.size, 3);
  assert.equal(pages.get(1).url, home);
  assert.equal(pages.get(3).url, home + "#/invoices");
  await manager.open(request("d", home, "second"));
  assert.equal(frames.get(1).activeId, 2);
});

test("并发点击只创建一次，重发同一请求返回同一结果", async () => {
  const { manager, pages } = fakeBrowser();
  const results = await Promise.all(Array.from({ length: 20 }, (_, i) =>
    manager.open(request(String(i)))));
  assert.equal(results.filter(r => r.action === "opened").length, 1);
  assert.equal(results.filter(r => r.action === "focused").length, 19);
  assert.deepEqual(await manager.open(request("0")), results[0]);
  assert.equal((await manager.open(request("0", home + "other"))).ok, false);
  assert.equal(pages.size, 1);
});

test("浏览器替换标签后迁移关联，关闭时移除；漏掉关闭事件时仍能恢复", async () => {
  const { manager, pages, frames, saved } = fakeBrowser();
  await manager.open(request("a"));
  pages.set(9, pages.get(1));
  pages.delete(1);
  await manager.replaceTab(1, 9);
  await manager.open(request("b"));
  assert.equal(frames.get(1).activeId, 9);
  pages.delete(9);
  await manager.replaceTab(9);
  assert.deepEqual(saved.shiyeTabs, []);
  assert.equal((await manager.open(request("c"))).action, "opened");
  pages.clear();
  assert.equal((await manager.open(request("d"))).action, "opened");
  assert.equal(pages.size, 1);
});

test("后台进程重建后沿用会话关联，浏览器重启后不接管自动恢复的页面", async () => {
  const { manager, api, saved, pages } = fakeBrowser();
  await manager.open(request("a"));
  assert.equal((await createTabManager(api).open(request("b"))).action, "focused");
  delete saved.shiyeTabs;
  assert.equal((await createTabManager(api).open(request("c"))).action, "opened");
  assert.equal(pages.size, 2);
});

test("尚无窗口时可启动首个标签，首次聚焦失败后重试不重复创建", async () => {
  const { manager, pages, frames, api } = fakeBrowser();
  frames.clear();
  const update = api.windows.update;
  api.windows.update = async () => { throw new Error("Focus rejected"); };
  assert.equal((await manager.open(request("a"))).action, "error");
  api.windows.update = update;
  assert.equal((await manager.open(request("a"))).action, "focused");
  assert.equal(pages.size, 1);
  api.tabs.update = async () => { throw new Error("Tabs cannot be edited right now"); };
  assert.equal((await manager.open(request("b"))).ok, false);
  assert.equal(pages.size, 1);
});

test("断开的请求与无效链接不会打开标签", async () => {
  const { manager, pages } = fakeBrowser();
  for (const url of ["file:///C:/", "javascript:void(0)", "ftp://share", "bad", "https://u:p@host/",
    "https://@host/", "https://host/a b", "https://host/" + "a".repeat(8192), "", null]) {
    assert.equal((await manager.open(request("a", url))).ok, false);
  }
  assert.equal((await manager.open(request("b"), () => false)).ok, false);
  assert.equal(pages.size, 0);
  assert.equal((await manager.open(request("c", "http://internal:8080/首页"))).ok, true);
});
