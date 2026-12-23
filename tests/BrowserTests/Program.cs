using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Shiye.Browser;

// Drives the real native messaging child and the user-restricted Windows
// named pipe without touching any profile, browser or registration.
internal static class Program
{
    internal static void Assert(bool condition, string expectation)
    {
        if (!condition) throw new Exception("FAIL: " + expectation);
    }

    private static async Task ThrowsAsync<T>(Func<Task> action, string expected = "") where T : Exception
    {
        try { await action(); }
        catch (T ex) when (ex.Message.Contains(expected)) { return; }
        throw new Exception($"Expected {typeof(T).Name} {expected}");
    }

    private static void TestManifest()
    {
        using var extension = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "extension.json")));
        var key = Convert.FromBase64String(extension.RootElement.GetProperty("key").GetString()!);
        var id = new string(Convert.ToHexStringLower(SHA256.HashData(key))[..32]
            .Select(digit => (char)('a' + Convert.ToInt32(digit.ToString(), 16))).ToArray());
        using var native = JsonDocument.Parse(WindowsIntegration.HostManifest());
        var root = native.RootElement;
        Assert(root.Text("type") == "stdio" && root.Text("name") == "com.shiye.bridge", "native host name");
        Assert(root.GetProperty("allowed_origins").EnumerateArray().Single().GetString() ==
            $"chrome-extension://{id}/", "native messaging origin must match extension key");
        Assert(File.Exists(root.Text("path")), "native messaging executable must be next to the client");
        Console.WriteLine("PASS native manifest and extension identity");
    }

    public static async Task Main()
    {
        TestManifest();
        using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var token = shutdown.Token;
        using (var unauthorized = new NativeHost(token, "chrome-extension://other/"))
            await unauthorized.ExitsAsync(1);
        using (var invalidFrame = new NativeHost(token))
        {
            await invalidFrame.WriteBytesAsync(new byte[] { 255, 255, 255, 255 });
            await invalidFrame.ExitsAsync(3);
        }
        Console.WriteLine("PASS unauthorized origin and malformed frame rejection");

        using var service = new BrowserService(TimeSpan.FromSeconds(1));
        Assert(!service.IsConnected("chrome") && !service.IsConnected("edge"), "initial offline");
        Assert(!service.IsInstalled("unknown"), "invalid browser name rejected");
        const string url = "https://example.test/报销?query=1#表单";
        await ThrowsAsync<ArgumentException>(() => service.OpenAsync("invalid", "1", url, token));
        await ThrowsAsync<ArgumentException>(() => service.OpenAsync("edge", "../", url, token));
        foreach (var invalid in new[] { "file:///tmp/demo", "javascript:alert(1)", "https://a:b@host",
                                       "http://host\nab", "ftp://a", @"http://a\b" })
            await ThrowsAsync<ArgumentException>(() => service.OpenAsync("chrome", "1", invalid, token));
        Console.WriteLine("PASS browser, app and URL validation");

        using var chrome = new NativeHost(token);
        using var edge = new NativeHost(token);
        await Task.WhenAll(chrome.HelloAsync("chrome"), edge.HelloAsync("edge"));
        await Task.WhenAll(chrome.ExpectStatusAsync(true), edge.ExpectStatusAsync(true));
        await WaitAsync(() => service.IsConnected("Chrome") && service.IsConnected("Edge"), token);
        var request = service.OpenAsync("Chrome", "1", url, token);
        var duplicate = service.OpenAsync("chrome", "1", url, token);
        var parallel = service.OpenAsync("edge", "2", url, token);
        string chromeId = await chrome.ExpectOpenAsync("1", url);
        string edgeId = await edge.ExpectOpenAsync("2", url);
        await edge.ReplyAsync(edgeId, "focused");
        Assert(await parallel == "focused" && !request.IsCompleted, "independent browser routing");
        await chrome.ReplyAsync(chromeId, "opened");
        Assert(await request == "opened" && await duplicate == "opened", "coalesced double click");
        var failure = service.OpenAsync("chrome", "3", url, token);
        await chrome.ReplyAsync(await chrome.ExpectOpenAsync("3", url), "error");
        await ThrowsAsync<InvalidOperationException>(() => failure, "测试失败");
        Console.WriteLine("PASS simultaneous browsers, Unicode, click coalescing and error propagation");

        var timeout = service.OpenAsync("chrome", "4", url, token);
        string late = await chrome.ExpectOpenAsync("4", url);
        await ThrowsAsync<InvalidOperationException>(() => timeout, "未确认");
        var next = service.OpenAsync("chrome", "5", url, token);
        string current = await chrome.ExpectOpenAsync("5", url);
        await chrome.ReplyAsync(late, "opened");
        await chrome.ReplyAsync(current, "focused");
        Assert(await next == "focused", "late acknowledgement ignored");
        using (var pending = new CancellationTokenSource())
        {
            var cancelled = service.OpenAsync("edge", "6", url, pending.Token);
            string cancelledId = await edge.ExpectOpenAsync("6", url);
            pending.Cancel();
            await ThrowsAsync<OperationCanceledException>(() => cancelled);
            await edge.ReplyAsync(cancelledId, "opened");
        }
        Console.WriteLine("PASS timeout without replay, late result isolation and cancellation");

        service.Dispose();
        await Task.WhenAll(chrome.ExpectStatusAsync(false), edge.ExpectStatusAsync(false));
        using var restarted = new BrowserService();
        await Task.WhenAll(chrome.ExpectStatusAsync(true), edge.ExpectStatusAsync(true));
        await WaitAsync(() => restarted.IsConnected("chrome") && restarted.IsConnected("edge"), token);
        var reconnect = restarted.OpenAsync("chrome", "1", url, token);
        await chrome.ReplyAsync(await chrome.ExpectOpenAsync("1", url), "focused");
        Assert(await reconnect == "focused", "reconnect after restart");
        using (var otherProfile = new NativeHost(token))
        {
            await otherProfile.HelloAsync("chrome");
            await otherProfile.ExpectStatusAsync(true);
            await WaitAsync(() => !restarted.IsConnected("chrome"), token);
            await ThrowsAsync<InvalidOperationException>(() => restarted.OpenAsync("chrome", "7", url, token), "多个");
            await otherProfile.ExitsAsync(0);
        }
        await WaitAsync(() => restarted.IsConnected("chrome"), token);
        var interrupted = restarted.OpenAsync("chrome", "8", url, token);
        await chrome.ExpectOpenAsync("8", url);
        await chrome.ExitsAsync(0);
        await ThrowsAsync<InvalidOperationException>(() => interrupted, "未确认");
        await edge.ExitsAsync(0);
        await WaitAsync(() => !restarted.IsConnected("chrome") && !restarted.IsConnected("edge"), token);
        Console.WriteLine("PASS desktop restart, browser profile conflict, lost response and graceful host shutdown");
    }

    private static async Task WaitAsync(Func<bool> test, CancellationToken token)
    {
        while (!test()) await Task.Delay(30, token);
    }
}

internal sealed class NativeHost(CancellationToken token, string origin = Protocol.Origin) : IDisposable
{
    private readonly Process _host = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, Protocol.Exe))
    {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        ArgumentList = { origin, "--parent-window=0" }
    })!;

    public async Task WriteBytesAsync(byte[] bytes)
    {
        await _host.StandardInput.BaseStream.WriteAsync(bytes, token);
        await _host.StandardInput.BaseStream.FlushAsync(token);
    }

    public async Task HelloAsync(string browser)
    {
        await Protocol.WriteAsync(_host.StandardInput.BaseStream, new { type = "hello", browser }, token);
        await ExpectStatusAsync(false);
    }

    public async Task ExpectStatusAsync(bool connected)
    {
        var message = await Protocol.ReadAsync(_host.StandardOutput.BaseStream, token);
        Program.Assert(message.Text("type") == "status" && message.GetProperty("connected").GetBoolean() == connected,
            $"expected connected={connected}, received {message}");
    }

    public async Task<string> ExpectOpenAsync(string appId, string url)
    {
        var message = await Protocol.ReadAsync(_host.StandardOutput.BaseStream, token);
        Program.Assert(message.Text("type") == "open" && message.Text("appId") == appId && message.Text("url") == url,
            $"expected open {appId}, received {message}");
        return message.GetProperty("requestId").GetString()!;
    }

    public Task ReplyAsync(string requestId, string action) =>
        Protocol.WriteAsync(_host.StandardInput.BaseStream, new
        {
            type = "result", requestId, ok = action != "error", action, error = "测试失败"
        }, token);

    public async Task ExitsAsync(int code)
    {
        _host.StandardInput.Close();
        await _host.WaitForExitAsync(token);
        Program.Assert(_host.ExitCode == code, $"native host exit code {_host.ExitCode}, expected {code}");
    }

    public void Dispose()
    {
        if (!_host.HasExited) _host.Kill();
        _host.Dispose();
    }
}
