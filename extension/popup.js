const labels = {
  connecting: ["正在连接…", "正在尝试连接本机的拾页客户端。"],
  retrying: ["正在重试连接", "请确认已安装拾页客户端，并在客户端中检查浏览器设置。"],
  waiting: ["等待客户端启动", "请打开拾页客户端。连接就绪后，可从工作台打开应用。"],
  connected: ["已连接到拾页", "从工作台再次点击应用时，会切回本次浏览器会话中打开的原标签页。"],
  offline: ["连接未建立", "请在拾页客户端中检查浏览器设置，然后重新连接。"]
};

const retry = document.getElementById("retry");
let channel;

function render({ state, browser }) {
  if (browser) document.getElementById("browser").textContent =
    browser === "edge" ? "Microsoft Edge" : "Google Chrome";
  document.body.dataset.state = state;
  document.getElementById("title").textContent = labels[state][0];
  document.getElementById("hint").textContent = labels[state][1];
  retry.disabled = state === "connecting";
}

function connect() {
  channel = chrome.runtime.connect({ name: "shiye-status" });
  channel.onMessage.addListener(render);
  channel.onDisconnect.addListener(() => {
    void chrome.runtime.lastError;
    channel = undefined;
    render({ state: "offline" });
  });
}

retry.addEventListener("click", () => {
  render({ state: "connecting" });
  if (channel) channel.postMessage({ type: "reconnect" });
  else connect();
});
connect();
