const HOST = "com.shiye.bridge";
const RETRY_MS = [750, 2000, 5000, 10000];

export function createBridge(runtime, manager, userAgent, notify, timer = globalThis) {
  const browser = /\bEdg\//i.test(userAgent) ? "edge" : "chrome";
  let port;
  let revision = 0;
  let state = "offline";
  let retry = 0;
  let retryTimer;
  let handshakeTimer;
  let readySince;

  function status() {
    return { browser, state };
  }

  function setState(next) {
    state = next;
    notify(status());
  }

  function reset() {
    revision++;
    timer.clearTimeout(handshakeTimer);
    timer.clearTimeout(retryTimer);
    retryTimer = undefined;
    const old = port;
    port = undefined;
    readySince = undefined;
    old?.disconnect();
  }

  function failed() {
    // A host that dies right after each handshake must not loop forever.
    if (readySince && Date.now() - readySince > 30000) retry = 0;
    reset();
    if (retry >= RETRY_MS.length) {
      setState("offline");
      return;
    }
    setState("retrying");
    retryTimer = timer.setTimeout(() => {
      retryTimer = undefined;
      start();
    }, RETRY_MS[retry++]);
  }

  function start() {
    if (port || retryTimer !== undefined) return;
    setState("connecting");
    try {
      const current = runtime.connectNative(HOST);
      port = current;
      current.onDisconnect.addListener(() => {
        // Read the native API error here, without displaying internal paths.
        void runtime.lastError;
        if (port === current) failed();
      });
      current.onMessage.addListener(async message => {
        if (port !== current) return;
        if (message?.type === "status" && typeof message.connected === "boolean") {
          timer.clearTimeout(handshakeTimer);
          readySince ??= Date.now();
          if (!message.connected) revision++;
          setState(message.connected ? "connected" : "waiting");
          return;
        }
        if (message?.type !== "open" || typeof message.requestId !== "string") return;
        const session = revision;
        const isCurrent = () => port === current && session === revision;
        const result = await manager.open(message, isCurrent);
        if (!isCurrent()) return;
        try {
          current.postMessage(result);
        } catch {
          failed();
        }
      });
      handshakeTimer = timer.setTimeout(() => {
        if (port === current) failed();
      }, 6000);
      current.postMessage({ type: "hello", browser });
    } catch {
      failed();
    }
  }

  function reconnect() {
    reset();
    retry = 0;
    start();
  }

  return { start, reconnect, status };
}
