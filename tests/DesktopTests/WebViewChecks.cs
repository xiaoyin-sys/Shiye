using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Shiye;
using Shiye.Browser;
using Shiye.Core;

static partial class Program
{
    static void CheckWebViews()
    {
        win.Close(); Flush();
        using var site = new ExpenseSite();
        string directory = Path.Combine(folder, "web-tabs");
        Board office, sandbox;
        AppEntry report, approval, test;
        using (var seed = new LocalStore(directory))
        {
            seed.Register("小林", "TestOnly-123", true);
            Check(seed.DefaultOpenMode == OpenMode.Internal);
            office = seed.AddBoard("日常办公", "生产", "green");
            sandbox = seed.AddBoard("财务联调", "测试", "orange");
            seed.LastBoardId = office.Id;
            report = seed.AddApp(office.Id, "费用报销", "money", site.Origin + "/report");
            approval = seed.AddApp(office.Id, "审批中心", "check", site.Origin + "/approval");
            test = seed.AddApp(sandbox.Id, "审批测试", "check", approval.Url);
            seed.SetAppHotkey(report.Id, "Ctrl+Alt+6");
        }

        TestHotkeys keys = null!;
        var external = new List<(string Id, string Url)>();
        store = new LocalStore(directory);
        win = new MainWindow(store, new BrowserService(), preview: true)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false,
            Left = -5000, Top = -4000, Width = 1120, Height = 735,
            PreviewHotkeys = fire => keys = new TestHotkeys(fire),
            OpenUrl = (_, id, url, _) => { external.Add((id, url)); return Task.FromResult("opened"); }
        };
        win.Show(); Flush();
        using var tray = new TrayService(win, showIcon: false);
        var environments = new Dictionary<uint, CoreWebView2Environment>();

        CoreWebView2 Page(string title)
        {
            // The local page only sets its title after its form is ready.
            Wait(() => win.ActiveWebView?.CoreWebView2 is { } view &&
                view.Source.StartsWith(site.Origin + "/", StringComparison.Ordinal) && view.DocumentTitle == title, 30_000);
            var core = win.ActiveWebView!.CoreWebView2!;
            var id = (uint)core.BrowserProcessId;
            var env = core.Environment;
            if (environments.TryAdd(id, env))
                env.BrowserProcessExited += (_, _) => environments.Remove(id);
            Check(Path.GetFullPath(env.UserDataFolder).StartsWith(directory + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase));
            return core;
        }
        static string Finish(Task<string> task)
        {
            Wait(() => task.IsCompleted, 10_000);
            return task.GetAwaiter().GetResult();
        }
        static void Verify(CoreWebView2 page, string script) =>
            Check(Finish(page.ExecuteScriptAsync(script)) == "true");
        static void Home()
        {
            if (win.ActiveWebView != null) Click("工作台首页");
            Wait(() => win.ActiveWebView == null && Find<Button>("新增应用") != null);
        }
        static void SavePasswordPreference(bool enabled)
        {
            Home();
            Click("浏览器设置");
            var box = Find<CheckBox>("允许保存网站密码")!;
            Check(box.IsChecked == store.PasswordAutosaveEnabled);
            box.IsChecked = enabled;
            Click("保存设置");
            Check(store.PasswordAutosaveEnabled == enabled);
        }
        static void VerifyPreference(CoreWebView2 core, bool enabled)
        {
            Check(core.Settings.IsPasswordAutosaveEnabled == enabled && core.Profile.IsPasswordAutosaveEnabled == enabled);
            Check(!core.Settings.IsGeneralAutofillEnabled && !core.Settings.IsWebMessageEnabled && !core.Settings.AreHostObjectsAllowed);
        }

        try
        {
            Click("打开 费用报销");
            var draft = Page("费用报销");
            VerifyPreference(draft, false);
            var originalTab = win.ActiveWebView;
            Verify(draft, """
                document.cookie = 'demo=office; Path=/; SameSite=Lax';
                localStorage.setItem('team', 'office');
                document.querySelector('#memo').value = '上海项目现场验收，往返交通及住宿';
                history.pushState(null, '', '/report/2026-038');
                document.cookie.includes('demo=office')
                """);
            const string hasDraft = """
                location.pathname === '/report/2026-038' &&
                document.querySelector('#memo').value === '上海项目现场验收，往返交通及住宿'
                """;
            SavePasswordPreference(true);
            VerifyPreference(draft, true);
            Verify(draft, hasDraft);
            Click("打开 审批中心");
            var inbox = Page("审批中心");
            VerifyPreference(inbox, true);
            Verify(inbox, "document.cookie.includes('demo=office') && localStorage.team === 'office'");
            inbox.Navigate(site.Origin + "/permission");
            Page("申请权限");
            Check(Find<Button>("重试") == null);
            Click("后退");
            Page("审批中心");
            inbox.Navigate(site.Origin + "/offline");
            Wait(() => Find<Button>("重试") != null, 15_000);
            site.Online = true;
            Click("重试");
            Check(Page("重新连接") == inbox);
            Verify(inbox, "location.pathname === '/offline' && document.cookie.includes('demo=office')");
            Click("后退");
            Page("审批中心");
            Check(win.WebTabCount(office.Id) == 2);
            Click("切换标签 费用报销");
            Check(win.ActiveWebView == originalTab);
            Verify(draft, hasDraft);
            Wait(() => !((FrameworkElement)win.FindName("Notice")).IsVisible, 5500);
            Snap("web-tabs");
            Home();
            Click("打开 费用报销");
            Wait(() => win.ActiveWebView == originalTab);
            Check(win.WebTabCount(office.Id) == 2);
            Verify(draft, hasDraft);

            // Simulate one user-initiated target=_blank link inside the test page only.
            Finish(draft.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                """{"expression":"document.querySelector('#invoice').click()","userGesture":true}"""));
            var popup = Page("票据明细");
            VerifyPreference(popup, true);
            Check(win.WebTabCount(office.Id) == 3);
            Verify(popup, "document.cookie.includes('demo=office')");
            Wait(() => Find<Button>("关闭标签 票据明细") != null);
            Click("关闭标签 票据明细");
            Wait(() => win.WebTabCount(office.Id) == 2);

            Home();
            Click(sandbox.Name);
            Click("打开 审批测试");
            var other = Page("审批中心");
            VerifyPreference(other, true);
            Check(other.Profile.ProfileName != draft.Profile.ProfileName);
            Verify(other, "document.cookie === '' && localStorage.getItem('team') === null");
            Verify(other, "document.cookie='demo=sandbox; Path=/; SameSite=Lax'; document.cookie.includes('demo=sandbox')");
            Check(win.WebTabCount(sandbox.Id) == 1);
            SavePasswordPreference(false);
            VerifyPreference(other, false);
            VerifyPreference(draft, false);
            VerifyPreference(inbox, false);
            SavePasswordPreference(true);
            VerifyPreference(other, true);
            VerifyPreference(draft, true);
            Check(win.WebTabCount(sandbox.Id) == 1 && win.WebTabCount(office.Id) == 2);
            Click("隐藏到系统托盘");
            Check(!win.IsVisible);
            keys.Fire(report.Id);
            Wait(() => win.IsVisible && win.ActiveWebView == originalTab && store.LastBoardId == office.Id);
            Verify(draft, hasDraft);
            Verify(draft, "document.cookie.includes('demo=office')");
            Check(external.Count == 0 && win.WebTabCount(office.Id) == 2);

            Finish(draft.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                """{"expression":"document.querySelector('#invoice').click()","userGesture":true}"""));
            Page("票据明细");
            Home();
            Click("编辑 费用报销");
            Find<ComboBox>("所属工作台")!.SelectedValue = sandbox.Id;
            Flush();
            Check(AutomationProperties.GetItemStatus(Find<Button>("沿用原登录")!) == "已选择");
            Check(All<TextBlock>().Any(t => t.Text.Contains("将关闭此应用的 2 个内置标签页")));
            Snap("login-move");
            Click("取消");
            Check(win.WebTabCount(office.Id) == 3 && store.FindApp(report.Id) == report);
            Verify(draft, hasDraft);
            Click("编辑 费用报销");
            Find<ComboBox>("所属工作台")!.SelectedValue = sandbox.Id;
            Flush();
            Click("保存并移动");
            Check(store.FindApp(report.Id)!.BoardId == sandbox.Id && store.LastBoardId == sandbox.Id);
            Check(store.FindApp(report.Id)!.LoginBoardId == office.Id);
            Check(win.WebTabCount(office.Id) == 1 && win.WebTabCount(sandbox.Id) == 1);
            Home();
            Click(office.Name);
            keys.Fire(report.Id);
            Wait(() => store.LastBoardId == sandbox.Id);
            var moved = Page("费用报销");
            VerifyPreference(moved, true);
            Check(moved.Profile.ProfileName == inbox.Profile.ProfileName && moved.Profile.ProfileName != other.Profile.ProfileName);
            Check(win.ActiveWebView != originalTab && win.WebTabCount(sandbox.Id) == 2);
            Verify(moved, "document.querySelector('#memo').value === '' && document.cookie.includes('demo=office') && localStorage.team==='office'");
            Verify(other, "document.cookie.includes('demo=sandbox') && localStorage.getItem('team') === null");
            Wait(() => !((FrameworkElement)win.FindName("Notice")).IsVisible, 5500);
            Snap("login-source");
            Home();
            // The real WebView2 clear call is scoped to the selected profile only.
            // The temporary site's cookies, local storage and open tabs must survive it.
            Click("浏览器设置"); Click("清除已保存的密码");
            var selected = Find<ComboBox>("密码所属工作台")!;
            Check(Equals(selected.SelectedValue, sandbox.Id));
            selected.SelectedValue = office.Id;
            Flush();
            Check(All<TextBlock>().Any(t => t.Text.Contains("1 个应用沿用")));
            Click("确认清除");
            Wait(() => All<TextBlock>().Any(t => t.Text.Contains("已清除「日常办公」")), 20_000);
            Click("取消");
            VerifyPreference(moved, true);
            Verify(moved, "document.cookie.includes('demo=office') && localStorage.team==='office'");
            Verify(other, "document.cookie.includes('demo=sandbox') && localStorage.getItem('team') === null");
            Check(win.WebTabCount(sandbox.Id) == 2 && win.WebTabCount(office.Id) == 1);
            Click("编辑 费用报销");
            Find<ComboBox>("所属工作台")!.SelectedValue = office.Id;
            Flush();
            Click("保存并移动");
            Check(store.FindApp(report.Id)!.ProfileBoardId == null);
            Click("编辑 费用报销");
            Find<ComboBox>("所属工作台")!.SelectedValue = sandbox.Id;
            Flush();
            Click("使用目标工作台");
            Click("保存并移动");
            Check(store.FindApp(report.Id)!.LoginBoardId == sandbox.Id);
            Click("打开 费用报销");
            Verify(Page("费用报销"), "document.cookie.includes('demo=sandbox') && localStorage.getItem('team') === null");
            Home();
            Click("编辑 费用报销"); Click("删除"); Click("确认删除");
            Check(store.FindApp(report.Id) == null && !keys.Keys.ContainsKey(report.Id));
            Check(win.WebTabCount(office.Id) == 1 && win.WebTabCount(sandbox.Id) == 2);

            Click("切换标签 审批测试");
            Click("在外部浏览器打开"); Snap("external-open"); Click("仅本次打开");
            Wait(() => external.Count == 1);
            Check(external[0].Url == test.Url && store.FindApp(test.Id)!.OpenMode == OpenMode.Inherit);
            Click("在外部浏览器打开"); Click("以后始终使用外部浏览器打开此应用");
            Wait(() => external.Count == 2);
            Check(store.FindApp(test.Id)!.OpenMode == OpenMode.External && store.DefaultOpenMode == OpenMode.Internal);
            Home();
            Click("打开 审批测试");
            Wait(() => external.Count == 3);
            Check(external[2] == (test.Id, test.Url));
            Click("删除工作台");
            Check(All<TextBlock>().Any(t => t.Text.Contains("将关闭 2 个拾页内的标签页")));
            Snap("delete-web-board");
            Click("取消");
            Check(win.WebTabCount(sandbox.Id) == 2 && store.LastBoardId == sandbox.Id);
            Click("删除工作台"); Click("确认删除");
            Wait(() => win.WebTabCount(sandbox.Id) == 0 && store.LastBoardId == office.Id);
            Wait(() => store.PendingProfileDeletions().Count == 0, 10_000);
            Check(win.WebTabCount(office.Id) == 1);
            Click("切换标签 审批中心");
            Verify(inbox, "document.cookie.includes('demo=office') && localStorage.team === 'office'");
            Home();
            Click("新建工作台"); Set("工作台名称", "项目协作"); Click("创建");
            var project = store.LastBoardId!;
            Click(office.Name);
            Click("编辑 审批中心");
            Find<ComboBox>("所属工作台")!.SelectedValue = project;
            Flush();
            Click("保存并移动");
            Check(win.WebTabCount(office.Id) == 0 && win.WebTabCount(project) == 0);
            // A session-only cookie must survive moving the last open tab as well.
            for (int tick = 0; tick < 45; tick++) { Thread.Sleep(40); Flush(); }
            Click("打开 审批中心");
            Check(store.FindApp(approval.Id)!.LoginBoardId == office.Id);
            var last = Page("审批中心");
            Verify(last, "localStorage.team === 'office'");
            Verify(last, "document.cookie.includes('demo=office')");
            Home();
            Click(office.Name);
            Click("删除工作台");
            Check(All<TextBlock>().Any(t => t.Text.Contains("1 个标签页位于其他工作台") && t.Text.Contains("1 个应用沿用")));
            Click("取消");
            Check(win.WebTabCount(project) == 1 && store.FindApp(approval.Id)!.LoginBoardId == office.Id);
            Click("删除工作台"); Click("确认删除");
            Wait(() => win.WebTabCount(project) == 0 && store.PendingProfileDeletions().Count == 0, 10_000);
            Check(store.FindApp(approval.Id)!.LoginBoardId == project);
            Click("打开 审批中心");
            Verify(Page("审批中心"), "document.cookie === '' && localStorage.getItem('team') === null");
            Click("关闭标签 审批中心");
            Wait(() => win.WebTabCount(project) == 0 && win.ActiveWebView == null);
        }
        finally
        {
            // Keep pumping the STA until the test browser releases its temporary data files.
            tray.Dispose();
            win.Close(); Flush();
            Wait(() => environments.Count == 0, 15_000);
        }
    }

    // A loopback-only site with one origin for both workspaces. A random port avoids URL ACLs.
    sealed class ExpenseSite : IDisposable
    {
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        readonly CancellationTokenSource stop = new();
        readonly Task server;
        internal volatile bool Online;
        internal string Origin => $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";

        internal ExpenseSite()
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
                string? path = (await reader.ReadLineAsync(token))?.Split(' ').ElementAtOrDefault(1);
                while (await reader.ReadLineAsync(token) is { Length: > 0 }) { }
                if (path == "/offline" && !Online) return;
                var status = path == "/permission" ? "403 Forbidden" : "200 OK";
                var body = Encoding.UTF8.GetBytes(path switch
                {
                    "/permission" => "<html><title>申请权限</title><body>请联系管理员</body></html>",
                    "/offline" => "<html><title>重新连接</title><body>已重新连接</body></html>",
                    _ => Html
                });
                var headers = $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(headers), token);
                await stream.WriteAsync(body, token);
            }
            catch (IOException) { } // Chromium may drop speculative connections.
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        }

        public void Dispose()
        {
            stop.Cancel();
            try { server.GetAwaiter().GetResult(); }
            finally { listener.Stop(); stop.Dispose(); }
        }

        const string Html = """
            <!doctype html><html lang="zh-CN"><meta charset="utf-8"><link rel="icon" href="data:,">
            <style>
            *{box-sizing:border-box}body{margin:0;background:#f4f7f9;color:#183544;font:14px "Microsoft YaHei UI",sans-serif}
            header,section,.row,footer{display:flex;align-items:center;justify-content:space-between}
            header{background:#103646;color:white;padding:17px 5%}header b{font-size:17px}header span{color:#c2dee2}
            main{margin:24px auto;width:90%;max-width:820px}h1{font-size:24px;margin:0 0 6px}
            small{color:#677c89;font-size:13px}em{font-style:normal;color:#0c765d;background:#d9f3ea;padding:5px 12px;border-radius:20px}
            article{background:white;border:1px solid #e0e7ea;border-radius:12px;padding:22px 26px;margin:20px 0}
            .row{gap:22px;margin-bottom:18px}label{display:block;flex:1;color:#536a76}
            input,.field{margin-top:8px;width:100%;font:inherit;color:#153645;border:1px solid #dce5e9;padding:11px;border-radius:6px}
            footer{margin-top:22px;border-top:1px solid #ecf1f3;padding-top:20px}strong{font-size:20px}
            a{color:#047967;text-decoration:none}button{color:white;background:#0c7c69;padding:10px 24px;font:inherit;border:none;border-radius:7px}
            </style>
            <header><b>远舟　/　财务中心</b><span>费用管理　　　小林</span></header>
            <main><section><div><h1>差旅报销单</h1><small>单号　BX-2026-038</small></div><em>草稿</em></section>
            <article><div class="row"><label>报销人<div class="field">小林</div></label>
            <label>所属部门<div class="field">产品研发部</div></label></div>
            <div class="row"><label>出差城市<div class="field">上海</div></label>
            <label>费用类型<div class="field">交通与住宿</div></label></div>
            <label>报销事由<input id="memo" placeholder="填写报销事由"></label>
            <footer><strong>¥ 1,860.00</strong><a id="invoice" href="/invoice" target="_blank">查看票据明细 ↗</a>
            <button type="button">提交审批</button></footer></article></main>
            <script>document.title = ({'/approval':'审批中心','/invoice':'票据明细'})[location.pathname] || '费用报销';</script></html>
            """;
    }
}
