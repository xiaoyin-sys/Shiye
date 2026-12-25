using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Shiye.Core;

static partial class Program
{
    static void CheckProxySettings()
    {
        win.Close(); Flush();
        using var site = new ProxyTestSite();
        string directory = Path.Combine(folder, "proxy-settings");
        Board board;
        using (var seed = new LocalStore(directory))
        {
            seed.Register("小林", "TestOnly-123", true);
            board = seed.AddBoard("日常办公");
            seed.LastBoardId = board.Id;
            seed.AddApp(board.Id, "内网门户", "briefcase", ProxyTestSite.ProxyUrl, OpenMode.Internal);
            seed.AddApp(board.Id, "本机服务", "globe", site.DirectUrl, OpenMode.Internal);
        }
        static bool Selected(string label) =>
            Find<Button>(label) is { } button && AutomationProperties.GetItemStatus(button) == "已选择";
        static ComboBox Protocol() => Find<ComboBox>("代理协议")
            ?? throw new Exception("Missing proxy protocol selector");

        Show(directory);
        var manual = new WebProxySettings(WebProxyMode.Http, "127.0.0.1", site.Port);
        var port = site.Port.ToString(CultureInfo.InvariantCulture);
        Click("网络代理");
        Check(Selected("跟随系统") && store.GetWebProxy().Mode == WebProxyMode.System);
        Click("手动代理");
        Check(Selected("手动代理") && Equals(Protocol().SelectedValue, WebProxyMode.Http));
        foreach (var mode in new[] { WebProxyMode.Https, WebProxyMode.Socks5, WebProxyMode.Http })
        {
            Protocol().SelectedValue = mode; Flush();
            Check(Equals(Protocol().SelectedValue, mode));
        }
        Set("代理地址", "127.0.0.1/path");
        Set("代理端口", port);
        Click("保存代理");
        Check(store.GetWebProxy().Mode == WebProxyMode.System && Find<Button>("保存代理") != null);
        Set("代理地址", manual.Host);
        Set("代理端口", "65536");
        Click("保存代理");
        Check(store.GetWebProxy().Mode == WebProxyMode.System && Find<Button>("保存代理") != null);
        Set("代理端口", port);
        Click("取消");
        Check(store.GetWebProxy().Mode == WebProxyMode.System);
        Click("网络代理"); Click("手动代理");
        Set("代理地址", manual.Host); Set("代理端口", port);
        Snap("proxy-settings");
        Click("保存代理");
        Wait(() => store.GetWebProxy() == manual && Find<Button>("网络代理") != null);
        win.Close(); Flush();
        Show(directory);
        Check(store.GetWebProxy() == manual);
        Click("网络代理");
        Check(Selected("手动代理") && Equals(Protocol().SelectedValue, WebProxyMode.Http));
        Check(Find<TextBox>("代理地址")?.Text == manual.Host && Find<TextBox>("代理端口")?.Text == port);
        Click("取消");

        var environments = new Dictionary<uint, CoreWebView2Environment>();
        CoreWebView2 Page(string url, string title)
        {
            Wait(() => win.ActiveWebView?.CoreWebView2 != null, 30_000);
            var core = win.ActiveWebView!.CoreWebView2!;
            var id = (uint)core.BrowserProcessId;
            var env = core.Environment;
            if (environments.TryAdd(id, env))
                env.BrowserProcessExited += (_, _) => environments.Remove(id);
            Check(Path.GetFullPath(env.UserDataFolder).StartsWith(directory + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase));
            Wait(() => core.Source == url && core.DocumentTitle == title, 20_000);
            return core;
        }
        try
        {
            // The reserved hostname is opened only after checking the loopback proxy was saved and restored.
            Check(store.GetWebProxy() == manual);
            Click("打开 内网门户");
            var original = Page(ProxyTestSite.ProxyUrl, "代理访问成功");
            var oldEnvironment = original.Environment;
            Check(site.SawProxyRequest && !site.SawDirectRequest);
            Click("工作台首页"); Click("网络代理"); Click("直接连接");
            Check(Selected("直接连接"));
            Click("保存代理");
            Check(store.GetWebProxy() == manual && win.WebTabCount(board.Id) == 1);
            Snap("proxy-confirm");
            Click("取消");
            if (Find<Button>("保存代理") != null) Click("取消");
            Check(store.GetWebProxy() == manual && win.WebTabCount(board.Id) == 1);
            Click("切换标签 内网门户");
            Check(win.ActiveWebView?.CoreWebView2 == original && original.DocumentTitle == "代理访问成功");

            Click("工作台首页"); Click("网络代理"); Click("直接连接"); Click("保存代理");
            Click("确认切换");
            Wait(() => win.WebTabCount(board.Id) == 0 && environments.Count == 0 &&
                store.GetWebProxy().Mode == WebProxyMode.Direct && Find<Button>("打开 本机服务") != null, 25_000);
            Click("打开 本机服务");
            var direct = Page(site.DirectUrl, "直接访问成功");
            Wait(() => !((System.Windows.FrameworkElement)win.FindName("Notice")).IsVisible, 5500);
            Check(site.SawDirectRequest && direct.Environment != oldEnvironment);
            Check(win.WebTabCount(board.Id) == 1 && store.GetWebProxy() == new WebProxySettings(WebProxyMode.Direct));

            using var tls = new UntrustedLoopbackSite();
            Click("工作台首页");
            store.AddApp(board.Id, "安全连接测试", "shield", tls.Url, OpenMode.Internal);
            Click(board.Name);
            Click("打开 安全连接测试");
            Button CertificateError(Button? previous = null)
            {
                Wait(() => Find<Button>("重试") is { } current && current != previous, 20_000);
                if (!All<TextBlock>().Any(text => text.Text == "无法验证网站证书"))
                    throw new Exception("Unexpected TLS status: " + string.Join(", ", All<TextBlock>()
                        .Select(t => t.Text).Where(t => t.Contains("直接连接"))));
                Check(All<TextBlock>().Any(text => text.Text.Contains("CertificateIsInvalid") &&
                    text.Text.Contains("直接连接")));
                Check(Find<Button>("网络代理") != null && Find<Button>("用 Chrome 打开") != null);
                Check(All<TextBlock>().Any(text => text.Text == new Uri(tls.Url).GetLeftPart(UriPartial.Authority)));
                Check(!tls.ReceivedHttp && win.ActiveWebView is { IsVisible: false });
                return Find<Button>("重试")!;
            }
            var retry = CertificateError();
            Snap("certificate-error");
            Click("网络代理");
            Check(Selected("直接连接") && Find<Button>("保存代理") != null);
            Click("取消");
            Check(CertificateError() == retry);
            Click("重试");
            CertificateError(retry);
            Check(win.WebTabCount(board.Id) == 2 && store.GetWebProxy().Mode == WebProxyMode.Direct);
        }
        finally
        {
            win.Close(); Flush();
            Wait(() => environments.Count == 0, 15_000);
        }
    }

    // Only the issuer is untrusted. The loopback IP matches the SAN and the
    // validity period covers the test. Neither the key nor the certificate is installed.
    sealed class UntrustedLoopbackSite : IDisposable
    {
        // Windows Schannel cannot always use an ephemeral key. A loopback-only
        // Node fixture accepts this one disposable test pair over a private pipe.
        const string Script = """
            const https = require('node:https');
            const lines = require('node:readline').createInterface({input: process.stdin});
            lines.once('line', json => {
              const server = https.createServer(JSON.parse(json), (req, res) => {
                console.log('unexpected request');
                res.end('Untrusted');
              });
              server.listen(0, '127.0.0.1', () => console.log(server.address().port));
            });
            lines.once('close', () => process.exit(0));
            """;
        readonly Process server;
        internal string Url { get; }
        internal volatile bool ReceivedHttp;

        internal UntrustedLoopbackSite()
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var names = new SubjectAlternativeNameBuilder();
            names.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(names.Build());
            var now = DateTimeOffset.UtcNow;
            using var certificate = request.CreateSelfSigned(now.AddHours(-1), now.AddHours(1));
            server = Process.Start(new ProcessStartInfo("node")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, ArgumentList = { "-e", Script }
            })!;
            try
            {
                server.StandardInput.WriteLine(System.Text.Json.JsonSerializer.Serialize(
                    new { cert = certificate.ExportCertificatePem(), key = key.ExportPkcs8PrivateKeyPem() }));
                var port = server.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                Url = $"https://127.0.0.1:{int.Parse(port!, CultureInfo.InvariantCulture)}/";
                _ = Task.Run(async () =>
                {
                    if (await server.StandardOutput.ReadLineAsync() != null) ReceivedHttp = true;
                });
            }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
            server.StandardInput.Close();
            if (!server.WaitForExit(3000)) server.Kill();
            server.Dispose();
        }
    }

    // Loopback only. This fixture responds to two exact request targets and never
    // forwards traffic, resolves a name, or records the browser's request headers.
    sealed class ProxyTestSite : IDisposable
    {
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        readonly CancellationTokenSource stop = new();
        readonly Task server;
        internal const string ProxyUrl = "http://portal.invalid/office";
        internal int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
        internal string DirectUrl => $"http://127.0.0.1:{Port}/direct";
        internal volatile bool SawProxyRequest, SawDirectRequest;

        internal ProxyTestSite()
        {
            listener.Start();
            server = Task.Run(ListenAsync);
        }

        async Task ListenAsync()
        {
            var replies = new List<Task>();
            try
            {
                while (!stop.IsCancellationRequested)
                    replies.Add(ReplyAsync(await listener.AcceptTcpClientAsync(stop.Token), stop.Token));
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            await Task.WhenAll(replies);
        }

        async Task ReplyAsync(TcpClient client, CancellationToken token)
        {
            using (client)
            try
            {
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII);
                string? request = await reader.ReadLineAsync(token);
                if (request?.Split(' ') is not ["GET", var target, _]) return;
                while (await reader.ReadLineAsync(token) is { Length: > 0 }) { }
                string title;
                if (target == ProxyUrl) { SawProxyRequest = true; title = "代理访问成功"; }
                else if (target == "/direct") { SawDirectRequest = true; title = "直接访问成功"; }
                else return;
                var page = Encoding.UTF8.GetBytes($"<!doctype html><title>{title}</title><link rel='icon' href='data:,'><p>{title}</p>");
                var headers = $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {page.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(headers), token);
                await stream.WriteAsync(page, token);
            }
            catch (IOException) { } // WebView2 can abandon speculative connections.
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        }

        public void Dispose()
        {
            stop.Cancel();
            try { server.GetAwaiter().GetResult(); }
            finally { listener.Stop(); stop.Dispose(); }
        }
    }
}
