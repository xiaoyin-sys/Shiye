using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using Shiye.Core;
using static Shiye.Ui;

namespace Shiye;

public partial class MainWindow
{
    bool switchingProxy;

    static string ProxyDescription(WebProxySettings proxy) => proxy.Mode switch
    {
        WebProxyMode.System => "跟随系统",
        WebProxyMode.Direct => "直接连接",
        _ => proxy.Mode.ToString().ToUpperInvariant() + " 代理"
    };

    string CurrentProxyDescription()
    {
        try { return ProxyDescription(store.GetWebProxy()); }
        catch (InvalidDataException) { return "代理配置无效"; }
    }

    // Offer a shortcut for local proxy clients. Never copy PAC URLs, credentials,
    // remote addresses or bypass lists from Windows into the application's settings.
    static int LocalProxyPort()
    {
        try
        {
            const string path = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Internet Settings";
            if (Registry.GetValue(path, "ProxyEnable", null) is 1 &&
                Registry.GetValue(path, "ProxyServer", null) is string endpoint &&
                endpoint.StartsWith("127.0.0.1:", StringComparison.Ordinal) &&
                int.TryParse(endpoint[10..], NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                && port is > 0 and <= 65535) return port;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return 0;
    }

    void ProxySettings(WebTab? failed = null)
    {
        if (switchingProxy) return;
        WebProxySettings? saved;
        try { saved = store.GetWebProxy(); }
        catch (InvalidDataException) { saved = null; }
        catch (Exception ex) { Toast(Explain(ex)); return; }
        Dialog("网络代理", 532);
        Paragraph("应用于所有工作台的内置网页，不更改 Windows、Chrome 或 Edge 的设置。").Place(Form, 12);
        var choices = Columns(-1, 8, -1, 8, -1).Place(Form, 18);
        var hint = Paragraph("").Place(Form, 9);
        var manual = new StackPanel().Place(Form, 13);
        var fields = Columns(110, 10, -1, 10, 88).Place(manual);
        var types = new StackPanel().Cell(fields, 0);
        var hosts = new StackPanel().Cell(fields, 2);
        var ports = new StackPanel().Cell(fields, 4);
        Text("协议", 13, Ink, true).Place(types);
        Text("代理地址", 13, Ink, true).Place(hosts);
        Text("端口", 13, Ink, true).Place(ports);
        bool custom = saved?.Mode is WebProxyMode.Http or WebProxyMode.Https or WebProxyMode.Socks5;
        var protocol = new ComboBox
        {
            ItemsSource = new[] { WebProxyMode.Http, WebProxyMode.Https, WebProxyMode.Socks5 }
                .Select(mode => new { Mode = mode, Name = mode.ToString().ToUpperInvariant() }).ToArray(),
            DisplayMemberPath = "Name", SelectedValuePath = "Mode",
            SelectedValue = custom ? saved!.Mode : WebProxyMode.Http
        }.Label("代理协议").Place(types, 6);
        var host = Field("代理地址", "主机名或 IP", 253, custom ? saved!.Host : "127.0.0.1").Place(hosts, 6);
        var port = Field("代理端口", "端口", 5, custom ? saved!.Port.ToString(CultureInfo.InvariantCulture) : "").Place(ports, 6);
        var helper = Columns(-1, 0).Place(manual, 10);
        Paragraph("使用 Clash Verge 时，选 HTTP 并填写 HTTP 或混合端口。", 12).Gap(0, 0, 8).Cell(helper, 0);
        var fill = Ui.Button("填入本机代理", () =>
        {
            var local = LocalProxyPort();
            if (local == 0) { Toast("未检测到可填入的本机代理，请手动填写端口。"); return; }
            protocol.SelectedValue = WebProxyMode.Http;
            host.Text = "127.0.0.1";
            port.Text = local.ToString(CultureInfo.InvariantCulture);
        }, "Outline").Cell(helper, 1);
        fill.Height = 34;
        fill.FontSize = 13;
        Paragraph("只使用可信的代理。地址中不要填写协议、账号、密码或路径。", 12, "#905015").Place(manual, 8);
        var error = ErrorLine(Form);
        var modes = new[] { "跟随系统", "直接连接", "手动代理" };
        var descriptions = new[] {
            "使用 Windows 的网络代理设置。建议优先使用此方式。",
            "内置浏览器不使用代理。系统 VPN 和虚拟网卡仍可能影响连接。",
            "指定一个用于访问网页的代理服务器。此设置不会关闭网站证书校验。"
        };
        int selected = custom ? 2 : saved?.Mode == WebProxyMode.Direct ? 1 : 0;
        void Select(int index)
        {
            selected = index;
            hint.Text = descriptions[index];
            manual.Visibility = selected == 2 ? Visibility.Visible : Visibility.Collapsed;
            error.Visibility = Visibility.Collapsed;
            foreach (Button option in choices.Children)
            {
                bool active = Grid.GetColumn(option) == index * 2;
                option.Background = Paint(active ? "#F4F3FF" : "White");
                option.BorderBrush = Paint(active ? Accent : Line);
                option.Foreground = Paint(active ? Accent : Ink);
                AutomationProperties.SetItemStatus(option, active ? "已选择" : "");
            }
        }
        foreach (var (index, label) in modes.Index())
            Ui.Button(label, () => Select(index), "Outline").Cell(choices, index * 2);
        Select(selected);
        if (saved == null) Fail(error, "原代理配置无效，请选择连接方式并保存。");
        Actions("保存代理", () =>
        {
            try
            {
                var next = selected switch
                {
                    0 => new WebProxySettings(),
                    1 => new WebProxySettings(WebProxyMode.Direct),
                    _ => new WebProxySettings((WebProxyMode)protocol.SelectedValue, host.Text.Trim(),
                        int.TryParse(port.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int p) ? p : 0).Normalize()
                };
                if (next == saved)
                {
                    Dismiss();
                    if (failed is { Failed: true }) RetryPage(failed);
                    return;
                }
                if (tabs.Count == 0 && sessionHosts.Count == 0) { _ = ApplyProxy(next, null); return; }
                string warning = $"切换到「{ProxyDescription(next)}」会重新启动拾页内置浏览器。部分网站可能需要重新登录。";
                if (tabs.Count > 0) warning += $"\n将关闭所有工作台共 {tabs.Count} 个内置标签页，请先保存未完成的内容。";
                if (failed != null) warning += $"\n切换后会重新打开「{failed.App.Name}」的应用入口。";
                Confirm("切换网络代理", warning, "确认切换", () => _ = ApplyProxy(next, failed?.App));
            }
            catch (Exception ex) { Fail(error, Explain(ex)); }
        });
    }

    async Task ApplyProxy(WebProxySettings next, AppEntry? reopen)
    {
        if (switchingProxy) return;
        switchingProxy = true;
        PanelBox.IsEnabled = false;
        try
        {
            if (cleaning.Count != 0) { Toast("正在清理工作台资料，请稍后再试。"); return; }
            store.SetWebProxy(next);
            var env = webEnvironment?.IsCompletedSuccessfully == true ? webEnvironment.Result : null;
            webEnvironment = null;
            // WebView2 reuses a process per data folder. Release its controllers
            // and wait for shutdown before creating an environment with new options.
            var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool timedOut = false;
            void Exited(object? sender, CoreWebView2BrowserProcessExitedEventArgs args) => stopped.TrySetResult();
            try
            {
                if (env != null) env.BrowserProcessExited += Exited;
                bool running = sessionHosts.Count > 0 || tabs.Any(t => t.View != null);
                CloseAllPages();
                if (running && env != null)
                {
                    Toast("正在切换网络代理…");
                    timedOut = await Task.WhenAny(stopped.Task, Task.Delay(TimeSpan.FromSeconds(6))) != stopped.Task;
                }
            }
            finally { if (env != null) env.BrowserProcessExited -= Exited; }
            if (closing) return;
            Dismiss();
            ShowBoardHome();
            if (timedOut)
            {
                Toast("代理已保存，内置浏览器尚未退出。请从托盘退出拾页后重新打开。");
                return;
            }
            if (reopen != null && board?.Id == reopen.BoardId) OpenInside(reopen);
            Toast("网络代理已更新 · " + ProxyDescription(next));
        }
        catch (Exception ex) { if (!closing) Toast(Explain(ex)); }
        finally
        {
            PanelBox.IsEnabled = true;
            switchingProxy = false;
        }
    }
}
