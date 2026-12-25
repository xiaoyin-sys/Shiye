using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Shiye;
using Shiye.Browser;
using Shiye.Core;

static partial class Program
{
    static void CheckOpenModes()
    {
        win.Close(); Flush();
        var directory = Path.Combine(folder, "open-modes");
        Board office, project;
        using (var seed = new LocalStore(directory))
        {
            seed.Register("小林", "TestOnly-123", true);
            office = seed.AddBoard("日常办公");
            project = seed.AddBoard("项目协作");
            seed.LastBoardId = office.Id;
            seed.SetOpenSettings(OpenMode.External, "edge");
        }
        var browser = new BrowserService();
        TestHotkeys bindings = null!;
        List<(string Browser, string Id, string Url)> launches = [];
        bool simulateError = false;
        store = new LocalStore(directory);
        win = new MainWindow(store, browser, preview: true)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false,
            Left = -5000, Top = -4000, Width = 1120, Height = 735,
            PreviewHotkeys = fire => bindings = new TestHotkeys(fire),
            OpenUrl = (key, id, url, _) =>
            {
                launches.Add((key, id, url));
                return simulateError
                    ? Task.FromException<string>(new InvalidOperationException("请检查扩展连接"))
                    : Task.FromResult("focused");
            }
        };
        win.Show(); Flush();
        static bool Selected(string name) => Find<Button>(name) is { } button
            && AutomationProperties.GetItemStatus(button) == "已选择";
        static bool HasText(string text) => All<TextBlock>().Any(t => t.Text.Contains(text));

        Click("浏览器设置");
        Check(Selected("外部浏览器") && Selected("Edge") && Find<Button>("跟随全局") == null);
        Check(HasText("edge://extensions/") && HasText("加载解压缩的扩展"));
        Click("Chrome");
        Check(HasText("chrome://extensions/") && HasText("加载未打包的扩展程序"));
        Click("拾页内打开");
        Check(Selected("拾页内打开") && HasText("无需扩展") && Find<Button>("复制目录") == null);
        Click("取消");
        Check(store.DefaultOpenMode == OpenMode.External && store.Browser == "edge");
        Click("浏览器设置"); Click("拾页内打开");
        Snap("open-mode-settings");
        Click("保存设置");
        Check(store.DefaultOpenMode == OpenMode.Internal && store.Browser == "edge");
        Click("浏览器设置"); Click("配置外部浏览器");
        Check(Selected("Edge") && Selected("拾页内打开") && Find<Button>("复制目录") != null);
        Click("Chrome"); Click("收起"); Click("保存设置");
        Check(store.DefaultOpenMode == OpenMode.Internal && store.Browser == "chrome");

        // Saving an external default checks the actual installation but never opens the browser.
        Click("浏览器设置"); Click("外部浏览器");
        bool installed = browser.IsInstalled("edge") || browser.IsConnected("edge");
        Click("Edge"); Click("保存设置");
        if (installed)
        {
            Check(store.DefaultOpenMode == OpenMode.External && store.Browser == "edge");
            Click("浏览器设置");
        }
        else
        {
            Check(HasText("未找到所选浏览器") && store.DefaultOpenMode == OpenMode.Internal && store.Browser == "chrome");
        }
        Click("拾页内打开"); Click("保存设置");
        Check(store.DefaultOpenMode == OpenMode.Internal && store.Browser == "edge");

        AppEntry Add(string name, string host, string icon, string label, OpenMode mode)
        {
            Click("新增应用");
            Check(Selected("跟随全局") && HasText("当前默认在拾页内打开"));
            Set("应用名称", name);
            Set("应用链接", $"https://{host}.example.com");
            Click("通用图标"); Click(icon + "图标"); Click(label);
            Check(Selected(label));
            Click("添加应用");
            var app = store.GetApps(office.Id).Single(a => a.Name == name);
            Check(app.OpenMode == mode);
            return app;
        }
        var portal = Add("办公门户", "oa", "办公", "跟随全局", OpenMode.Inherit);
        Add("团队知识库", "wiki", "文档", "拾页内打开", OpenMode.Internal);
        Add("数据看板", "data", "报表", "外部浏览器", OpenMode.External);
        Click("编辑 办公门户"); Click("外部浏览器"); Click("取消");
        Check(store.FindApp(portal.Id) == portal);
        Click("编辑 办公门户"); Click("拾页内打开"); Click("保存修改");
        Check(store.FindApp(portal.Id)?.OpenMode == OpenMode.Internal);
        Click("编辑 办公门户");
        Check(Selected("拾页内打开"));
        Click("跟随全局"); Click("保存修改");
        Check(store.FindApp(portal.Id) == portal);
        store.SetAppHotkey(portal.Id, "Ctrl+Alt+3");
        Click("编辑 办公门户"); Click("外部浏览器");
        Find<ComboBox>("所属工作台")!.SelectedValue = project.Id;
        Snap("open-mode-app");
        Click("保存并移动");
        var moved = portal with { BoardId = project.Id, ProfileBoardId = office.Id, OpenMode = OpenMode.External };
        Check(store.GetApps(project.Id).Single() == moved && store.GetApps(office.Id).Count == 2);
        Check(bindings.Keys[portal.Id] == "Ctrl+Alt+3");
        Click(office.Name);
        bindings.Fire(portal.Id); Flush();
        Check(launches.Single() == ("edge", portal.Id, portal.Url) && store.LastBoardId == office.Id);
        simulateError = true;
        bindings.Fire(portal.Id); Flush();
        Check(Selected("拾页内打开") && Selected("Edge") && HasText("请检查扩展连接") && HasText("edge://extensions/"));
        Click("取消");
        Check(store.DefaultOpenMode == OpenMode.Internal && store.FindApp(portal.Id) == moved);
    }
}
