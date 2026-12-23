const KEY = "shiyeTabs";

function safeUrl(url) {
  if (typeof url !== "string" || url.length > 8192 ||
      !/^https?:\/\/[^/?#@]+(?:[/?#]|$)/i.test(url) ||
      /[\s\x00-\x1f\x7f-\x9f\\"]/.test(url)) return null;
  try {
    const parsed = new URL(url);
    return parsed.username || parsed.password ? null : parsed.href;
  } catch {
    return null;
  }
}

function errorResult(requestId, error) {
  return { type: "result", requestId, ok: false, action: "error", error };
}

// The original configured URL is used only to detect edits. Never inspect the
// current page URL or navigate an existing tab back to the application home.
export function createTabManager({ tabs, windows, storage }) {
  let entries;
  let tail = Promise.resolve();
  const completed = new Map();

  // Serialize changes to the session map, including tab events that arrive
  // during an asynchronous create or focus operation.
  function enqueue(task) {
    const work = tail.then(async () => {
      if (!entries) {
        const data = await storage.session.get(KEY);
        entries = new Map(data[KEY] ?? []);
      }
      return task();
    });
    tail = work.catch(() => {});
    return work;
  }

  function save() {
    return storage.session.set({ [KEY]: [...entries] });
  }

  function replaceTab(oldId, newId) {
    return enqueue(async () => {
      for (const [appId, entry] of entries) {
        if (entry.tabId !== oldId) continue;
        if (newId === undefined) entries.delete(appId);
        else entries.set(appId, { ...entry, tabId: newId });
        await save();
        break;
      }
    });
  }

  async function create(url, isCurrent) {
    // A profile may be running with no open windows, e.g. Edge startup boost.
    const normal = await windows.getAll({ windowTypes: ["normal"], populate: false });
    if (!isCurrent()) return;
    if (!normal.length) {
      const win = await windows.create({ url, type: "normal", focused: true });
      return win?.tabs?.[0];
    }
    const win = normal.find(w => w.focused) ?? normal.at(-1);
    return tabs.create({ windowId: win.id, url, active: true });
  }

  async function activate(tabId) {
    let tab;
    try {
      tab = await tabs.update(tabId, { active: true });
    } catch (error) {
      // Only a confirmed missing tab warrants replacing it. Browser or window
      // focus failures must never create a second copy of an unsaved form.
      if (/^No tab with id:\s*\d+\.?$/i.test(error.message)) return false;
      throw error;
    }
    const win = await windows.get(tab.windowId);
    if (win.state === "minimized") await windows.update(win.id, { state: "normal" });
    await windows.update(win.id, { focused: true });
    return true;
  }

  function open({ requestId, appId, url }, isCurrent = () => true) {
    const target = safeUrl(url);
    if (!target || typeof appId !== "string" || !/^[a-z0-9_-]{1,128}$/i.test(appId) ||
        typeof requestId !== "string" || !requestId.trim()) {
      return Promise.resolve(errorResult(requestId, "打开请求无效，请检查应用链接。"));
    }
    return enqueue(async () => {
      if (!isCurrent()) return errorResult(requestId, "连接已断开，请在拾页中重试。");
      const previous = completed.get(requestId);
      if (previous) {
        return previous.appId === appId && previous.url === target
          ? previous.result : errorResult(requestId, "请求编号重复，请重试。");
      }
      const entry = entries.get(appId);
      let action = "focused";
      if (!entry || entry.url !== target || !await activate(entry.tabId)) {
        if (!isCurrent()) return errorResult(requestId, "连接已断开，请在拾页中重试。");
        const tab = await create(target, isCurrent);
        if (!Number.isInteger(tab?.id) || tab.id < 0) {
          return errorResult(requestId, "未能确认新标签页，请先查看浏览器。");
        }
        entries.set(appId, { tabId: tab.id, url: target });
        await save();
        if (!await activate(tab.id)) {
          return errorResult(requestId, "新标签页已关闭，请重新打开。");
        }
        action = "opened";
      }
      const result = { type: "result", requestId, ok: true, action };
      completed.set(requestId, { appId, url: target, result });
      if (completed.size > 64) completed.delete(completed.keys().next().value);
      return result;
    }).catch(() => errorResult(requestId, "未能确认标签页已切到前台，请先查看浏览器。"));
  }

  return { open, replaceTab };
}
