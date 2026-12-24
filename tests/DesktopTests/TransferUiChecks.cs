using System.IO;
using System.Windows;
using System.Windows.Controls;
using Shiye;
using Shiye.Browser;
using Shiye.Core;

static partial class Program
{
    static void CheckTransfers()
    {
        win.Close(); Flush();
        var source = Path.Combine(folder, "transfer-source");
        var destination = Path.Combine(folder, "transfer-destination");
        var file = Path.Combine(folder, "常用工作台.shiye");
        var image = LocalIcons.Load(Path.Combine(AppContext.BaseDirectory, "extension", "icons", "128.png"));
        const string shortcut = "Ctrl+Alt+7";
        AppEntry original;
        using (var seed = new LocalStore(source))
        {
            seed.Register("小林", "TestOnly-123", true);
            seed.Browser = "edge";
            seed.LauncherHotkey = "Ctrl+Alt+S";
            var office = seed.AddBoard("日常办公", "生产", "green");
            var finance = seed.AddBoard("财务管理", "内部", "blue");
            var dev = seed.AddBoard("研发协作", "测试", "orange");
            seed.LastBoardId = office.Id;
            seed.AddApp(office.Id, "办公门户", image, "https://oa.example.com");
            seed.AddApp(office.Id, "团队知识库", "doc", "https://wiki.example.com");
            seed.AddApp(office.Id, "会议日历", "calendar", "https://calendar.example.com");
            seed.AddApp(office.Id, "企业邮箱", "mail", "https://mail.example.com");
            var excluded = seed.AddApp(finance.Id, "费用报销", "money", "https://finance.example.com");
            seed.SetAppHotkey(excluded.Id, "Ctrl+Alt+8");
            original = seed.AddApp(dev.Id, "代码仓库", "code", "https://git.example.com");
            seed.SetAppHotkey(original.Id, shortcut);
            seed.AddApp(dev.Id, "项目进度", "check", "https://projects.example.com");
        }
        static CheckBox Option(string name) => Find<CheckBox>(name) ??
            All<CheckBox>().Single(c => c.Content as string == name);
        static void SelectOption(string name, bool value)
        {
            var option = Option(name);
            option.IsChecked = value;
            option.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Flush();
        }
        static bool DialogClosed() => !((FrameworkElement)win.FindName("Shade")).IsVisible;
        Show(source);
        Click("导入与导出");
        Check(Option("导出 日常办公").IsChecked == true && Option("导出 财务管理").IsChecked == false
            && Option("导出 研发协作").IsChecked == false);
        SelectOption("导出 日常办公", false);
        Check(Find<Button>("导出所选") == null);
        SelectOption("全选", true);
        Check(store.GetBoards().All(b => Option("导出 " + b.Name).IsChecked == true));
        SelectOption("导出 财务管理", false);
        Snap("export");
        // Simulate cancelling the picker, then approving replacement of an existing file.
        File.WriteAllText(file, "原文件");
        win.PickExportPath = () => null;
        Click("导出所选");
        Wait(() => Find<Button>("导出所选") != null);
        Check(File.ReadAllText(file) == "原文件");
        win.PickExportPath = () => file;
        Click("导出所选");
        Wait(DialogClosed);
        Check(new FileInfo(file).Length > 32 && store.GetBoards().Count == 3);
        win.Close(); Flush();

        using (var seed = new LocalStore(destination))
        {
            seed.Register("小周", "TestOnly-456", true);
            seed.Browser = "chrome";
            seed.LauncherHotkey = "Ctrl+Alt+L";
        }
        TestHotkeys bindings = null!;
        (string Browser, string Id, string Url)? opened = null;
        store = new LocalStore(destination);
        win = new MainWindow(store, new BrowserService(), preview: true)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false,
            Left = -5000, Top = -4000, Width = 1120, Height = 735,
            PreviewHotkeys = fire => bindings = new TestHotkeys(fire),
            OpenUrl = (browser, id, url, _) => { opened = (browser, id, url); return Task.FromResult("opened"); },
            PickImportPath = () => file
        };
        win.Show(); Flush();
        void Preview(string action)
        {
            Click(action);
            Wait(() => Find<Button>("确认导入") != null);
            Check(Option("导入应用快捷键").IsChecked == false);
        }
        var broken = Path.Combine(folder, "不完整.shiye");
        File.WriteAllText(broken, "{");
        win.PickImportPath = () => broken;
        Click("导入工作台");
        Wait(() => Find<Button>("重新选择") != null);
        Check(store.GetBoards().Count == 0);
        win.PickImportPath = () => file;
        Preview("重新选择");
        Click("取消");
        Preview("导入工作台");
        Snap("import");
        Click("取消");
        Check(store.GetBoards().Count == 0 && store.GetAppHotkeys().Count == 0);
        Preview("导入工作台");
        Click("确认导入");
        Wait(DialogClosed);
        var first = store.GetBoards();
        Check(first.Select(b => (b.Name, b.TagText, b.TagColor)).SequenceEqual(
            [("日常办公", "生产", "green"), ("研发协作", "测试", "orange")]));
        Check(store.LastBoardId == first[0].Id && Find<Button>("打开 办公门户") != null);
        Check(store.GetApps(first[0].Id).First().Icon == image && HasCustomIcon());
        Check(store.GetApps(first[1].Id).Count == 2 && store.GetAppHotkeys().Count == 0);
        Check(bindings.Keys.Count == 1 && bindings.Keys["launcher"] == "Ctrl+Alt+L");

        // A second import must leave the local copy intact and bind to the newly created app.
        Click("编辑 办公门户");
        Set("应用名称", "本机办公门户");
        Click("保存修改");
        var localApps = store.GetApps(first[0].Id);
        Click("导入与导出");
        Preview("导入文件");
        SelectOption("导入应用快捷键", true);
        Click("确认导入");
        Wait(DialogClosed);
        var all = store.GetBoards();
        var added = all.Where(b => !first.Any(old => old.Id == b.Id)).ToList();
        Check(all.Count == 4 && added.Count == 2 && store.LastBoardId == added[0].Id);
        Check(added.Select(b => b.Name).SequenceEqual(["日常办公（2）", "研发协作（2）"]));
        Check(store.GetApps(first[0].Id).SequenceEqual(localApps) && localApps.First().Name == "本机办公门户");
        Check(store.GetApps(added[0].Id).First().Name == "办公门户");
        var copied = store.GetApps(added[1].Id).First();
        Check(copied.Id != original.Id && copied.Name == original.Name && copied.Url == original.Url);
        Check(store.GetAppHotkeys().Count == 1 && store.GetAppHotkeys()[copied.Id] == shortcut);
        Check(bindings.Keys.Count == 2 && bindings.Keys[copied.Id] == shortcut);
        Check(store.Username == "小周" && store.Browser == "chrome" && store.LauncherHotkey == "Ctrl+Alt+L");
        Check(copied.OpenMode == OpenMode.Inherit && store.DefaultOpenMode == OpenMode.Internal);
        store.DefaultOpenMode = OpenMode.External;
        bindings.Fire(copied.Id);
        Wait(() => opened != null);
        Check(opened == ("chrome", copied.Id, original.Url));
        for (int index = 0; index < 6; index++)
            store.AddBoard($"项目协作与进度看板 {index}", "内部应用访问权限管理系统", "purple");
        win.Width = win.MinWidth; win.Height = win.MinHeight; Flush();
        Click("导入与导出");
        SelectOption("全选", true);
        Check(All<CheckBox>().Count(c => c.IsChecked == true) == 11);
        var submit = Find<Button>("导出所选")!;
        Check(submit.TranslatePoint(new Point(0, submit.ActualHeight), win).Y <= win.ActualHeight);
        Snap("compact-export");
        Click("取消");
    }
}
