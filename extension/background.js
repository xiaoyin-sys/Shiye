import { createBridge } from "./bridge.mjs";
import { createTabManager } from "./tabs.mjs";

const manager = createTabManager(chrome);
const popups = new Set();
const bridge = createBridge(chrome.runtime, manager, navigator.userAgent, status => {
  for (const popup of popups) {
    try {
      popup.postMessage(status);
    } catch {
      popups.delete(popup);
    }
  }
});

chrome.runtime.onConnect.addListener(popup => {
  if (popup.name !== "shiye-status") return;
  popups.add(popup);
  popup.onDisconnect.addListener(() => popups.delete(popup));
  popup.onMessage.addListener(message => {
    if (message?.type === "reconnect") bridge.reconnect();
  });
  popup.postMessage(bridge.status());
});

function updateMapping(oldId, newId) {
  manager.replaceTab(oldId, newId).catch(() => {
    console.warn("拾页未能更新本次会话的标签关联。");
  });
}

chrome.tabs.onRemoved.addListener(id => updateMapping(id));
chrome.tabs.onReplaced.addListener((added, removed) => updateMapping(removed, added));
chrome.runtime.onStartup.addListener(bridge.start);
chrome.runtime.onInstalled.addListener(bridge.start);
bridge.start();
