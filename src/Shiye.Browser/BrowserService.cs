using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;

namespace Shiye.Browser;

/// <summary>One desktop endpoint per Windows login and installation.</summary>
public sealed class BrowserService : IDisposable
{
    private const string Unconfirmed = "未确认是否已打开。请先查看浏览器中的标签页，确认扩展已连接后再试。";
    private readonly object _sync = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly List<Connection> _connections = [];
    private readonly Dictionary<(string Browser, string Id, string Url), Task<string>> _inflight = [];
    private readonly SemaphoreSlim _chrome = new(1, 1);
    private readonly SemaphoreSlim _edge = new(1, 1);
    private readonly TimeSpan _responseTimeout;
    private bool _disposed;

    public BrowserService() : this(TimeSpan.FromSeconds(10)) { }

    internal BrowserService(TimeSpan responseTimeout)
    {
        _responseTimeout = responseTimeout;
        _ = Task.Run(() => ListenAsync(_shutdown.Token));
    }

    public void Register() => WindowsIntegration.Register();
    public static void Unregister() => WindowsIntegration.Unregister();

    private static string? Normalize(string? browser) => browser?.ToLowerInvariant() switch
    {
        "edge" or "msedge" => "edge",
        "chrome" => "chrome",
        _ => null
    };

    public bool IsInstalled(string browser) =>
        Normalize(browser) is { } name && WindowsIntegration.Find(name) != null;

    public bool IsConnected(string browser)
    {
        if (Normalize(browser) is not { } name) return false;
        lock (_sync) return !_disposed && _connections.Count(c => c.Browser == name) == 1;
    }

    public async Task<string> OpenAsync(string browser, string appId, string url, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        string name = Normalize(browser) ?? throw new ArgumentException("只支持 Chrome 或 Edge。");
        if (string.IsNullOrWhiteSpace(appId) || appId.Length > 128 || appId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))
            throw new ArgumentException("应用编号无效。");
        if (string.IsNullOrWhiteSpace(url) || url.Length > 65519
            || url.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '\\' or '"')
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0 || uri.UserInfo.Length != 0)
            throw new ArgumentException("请输入有效的 HTTP 或 HTTPS 网址，链接中不能包含账号或密码。");

        // Coalesce repeated clicks through startup, tab creation and receipt.
        // Different apps queue only behind requests to the same browser.
        var key = (name, appId, url);
        Task<string> current;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_inflight.TryGetValue(key, out current!) || current.IsCompleted)
            {
                current = Task.Run(() => OpenCoreAsync(name, appId, url, token));
                _inflight[key] = current;
                _ = RemoveWhenDoneAsync(key, current);
            }
        }
        return await current.WaitAsync(token).ConfigureAwait(false);
    }

    private async Task RemoveWhenDoneAsync((string, string, string) key, Task<string> current)
    {
        try { await current.ConfigureAwait(false); }
        catch { /* The caller observes the original task's exception. */ }
        lock (_sync)
            if (_inflight.GetValueOrDefault(key) == current) _inflight.Remove(key);
    }

    private async Task<string> OpenCoreAsync(string browser, string appId, string url, CancellationToken cancellation)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _shutdown.Token);
        var token = lifetime.Token;
        var queue = browser == "edge" ? _edge : _chrome;
        await queue.WaitAsync(token);
        try
        {
            token.ThrowIfCancellationRequested();
            var connection = GetConnection(browser) ?? await StartBrowserAsync(browser, token);
            WindowsIntegration.PermitFocus(browser);
            return await connection.OpenAsync(appId, url, _responseTimeout, token);
        }
        finally { queue.Release(); }
    }

    private Connection? GetConnection(string name)
    {
        lock (_sync)
        {
            Connection? match = null;
            foreach (var connection in _connections)
            {
                if (connection.Browser != name) continue;
                if (match != null)
                    throw new InvalidOperationException($"多个 {WindowsIntegration.Label(name)} 用户配置同时连接。请只在一个配置中启用拾页扩展。");
                match = connection;
            }
            return match;
        }
    }

    private async Task<Connection> StartBrowserAsync(string name, CancellationToken token)
    {
        string label = WindowsIntegration.Label(name);
        string path = WindowsIntegration.Find(name)
            ?? throw new InvalidOperationException($"未找到 {label}，请安装该浏览器或更改默认浏览器。");
        bool running = WindowsIntegration.FindWindowProcess(path) != null;
        if (!running)
        {
            token.ThrowIfCancellationRequested();
            if (GetConnection(name) is { } justConnected) return justConnected;
            try
            {
                // Never pass the business URL here. Only the extension opens
                // an app, even during a cold start or an ambiguous timeout.
                using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = false });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                throw new InvalidOperationException($"无法启动 {label}，请检查浏览器安装状态。", ex);
            }
        }
        var timer = Stopwatch.StartNew();
        do
        {
            await Task.Delay(100, token);
            if (GetConnection(name) is { } connected) return connected;
        } while (timer.Elapsed < TimeSpan.FromSeconds(running ? 3 : 12));

        throw new InvalidOperationException($"{label} 的拾页扩展未连接。请安装并启用扩展，或在扩展中重新连接后再试。");
    }

    private async Task ListenAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(Protocol.Pipe, PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(token);
                _ = HandleAsync(pipe, token);
                pipe = null; // The connection owns the handle now.
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(1000, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            finally { pipe?.Dispose(); }
        }
    }

    private async Task HandleAsync(NamedPipeServerStream pipe, CancellationToken token)
    {
        using (pipe)
        {
            Connection? connection = null;
            try
            {
                if (!Protocol.IsSibling(pipe, expectBridge: true)) return;
                using var handshake = CancellationTokenSource.CreateLinkedTokenSource(token);
                handshake.CancelAfter(TimeSpan.FromSeconds(5));
                var hello = await Protocol.ReadAsync(pipe, handshake.Token);
                string? browser = hello.Text("browser");
                if (hello.Text("type") != "hello" || browser is not ("chrome" or "edge")) return;
                connection = new Connection(browser, pipe);
                lock (_sync) _connections.Add(connection);
                await connection.ReceiveAsync(token);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException
                                           or JsonException or OperationCanceledException)
            {
                // A disconnected native host can reconnect independently.
            }
            finally
            {
                if (connection != null)
                {
                    lock (_sync) _connections.Remove(connection);
                    connection.Disconnect();
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _shutdown.Cancel();
    }

    // Serializing OpenAsync per browser means at most one outstanding request
    // per connection. A late response must never satisfy the next request.
    private sealed class Connection(string browser, NamedPipeServerStream pipe)
    {
        private sealed record Pending(string Id, TaskCompletionSource<JsonElement?> Completion);
        private volatile Pending? _pending;
        private volatile bool _closed;
        public string Browser { get; } = browser;

        public async Task ReceiveAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                var result = await Protocol.ReadAsync(pipe, token);
                var pending = _pending;
                if (pending != null && result.Text("type") == "result" && result.Text("requestId") == pending.Id)
                    pending.Completion.TrySetResult(result);
            }
        }

        public void Disconnect()
        {
            _closed = true;
            _pending?.Completion.TrySetResult(null);
        }

        public async Task<string> OpenAsync(string appId, string url, TimeSpan timeout, CancellationToken token)
        {
            string requestId = Guid.NewGuid().ToString("N");
            var reply = new TaskCompletionSource<JsonElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(token);
            timer.CancelAfter(timeout);
            _pending = new Pending(requestId, reply);
            bool sent = false;
            try
            {
                timer.Token.ThrowIfCancellationRequested();
                if (_closed) throw new IOException();
                await Protocol.WriteAsync(pipe, new { type = "open", requestId, appId, url }, timer.Token);
                sent = true;
                if (await reply.Task.WaitAsync(timer.Token) is not { } response)
                    throw new IOException();

                string? action = response.Text("action");
                if (response.TryGetProperty("ok", out var success) && success.ValueKind == JsonValueKind.True
                    && action is "opened" or "focused")
                    return action;
                var error = response.Text("error");
                throw new InvalidOperationException(error is { Length: > 0 and < 256 } ? error : Unconfirmed);
            }
            catch (OperationCanceledException ex) when (!token.IsCancellationRequested)
            {
                throw new InvalidOperationException(Unconfirmed, ex);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                throw new InvalidOperationException(Unconfirmed, ex);
            }
            finally
            {
                _pending = null;
                // A cancelled write might leave half a frame. Do not reuse it.
                if (!sent) pipe.Dispose();
            }
        }
    }
}
