using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Shiye;
using Shiye.Browser;
using Shiye.Core;

static partial class Program
{
    static readonly string folder = Path.Combine(Path.GetTempPath(), "Shiye-UI-" + Guid.NewGuid().ToString("N"));
    static readonly string output = Path.Combine(Environment.CurrentDirectory, "artifacts", "screens");
    static MainWindow win = null!;
    static LocalStore store = null!;
    static string? pickedImage;
    static int checks;

    [STAThread]
    static int Main(string[] args)
    {
        // Load the real theme without invoking App.OnStartup, which would start a second
        // client with the user's profile and claim the native messaging registration.
        var app = new Application
        {
            Resources = new ResourceDictionary { Source = new Uri("pack://application:,,,/Shiye;component/Theme.xaml") },
            ShutdownMode = ShutdownMode.OnExplicitShutdown
        };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        Directory.CreateDirectory(output);
        try
        {
            Show();
            if (args is ["--network"])
            {
                CheckNetworkFailureMessages();
                CheckProxySettings();
                Console.WriteLine($"Network checks passed with {checks} assertions");
                return 0;
            }
            if (args is ["--passwords"])
            {
                CheckWebsitePasswordSettings();
                CheckWebViews();
                Console.WriteLine($"Website password tests passed with {checks} assertions");
                return 0;
            }
            if (args is ["--apps"])
            {
                CheckBrandIcons();
                CheckAppLayouts();
                CheckOpenModes();
                CheckWebViews();
                Console.WriteLine($"App tests passed with {checks} assertions");
                return 0;
            }
            if (args is ["--wallpaper"])
            {
                CheckWallpaperImages();
                CheckWallpaperUi();
                Console.WriteLine($"Wallpaper checks passed with {checks} assertions");
                return 0;
            }
            if (args is ["--web"])
            {
                CheckBoardDeletion();
                CheckOpenModes();
                CheckWebViews();
                Console.WriteLine($"WebView tests passed with {checks} assertions");
                return 0;
            }
            Snap("account");
            Set("用户名", "小林");
            Set("密码", "TestOnly-123");
            Set("确认密码", "TestOnly-123");
            All<CheckBox>().Single().IsChecked = true;
            Click("创建账号并进入");
            Wait(() => Find<TextBox>("工作台名称") != null);
            Snap("first-board");
            Set("工作台名称", "日常办公");
            Click("创建工作台");
            Check(store.GetBoards().Count == 1);
            Snap("empty");
            Click("新增应用");
            var singleBoard = All<ComboBox>(win, includeDisabled: true).Single();
            Check(!singleBoard.IsEnabled && All<TextBlock>(singleBoard, includeDisabled: true).Any(t => t.Text == "日常办公"));
            Set("应用名称", "报销系统");
            Set("应用链接", "https://finance.example.com");
            Click("通用图标"); Click("财务图标");
            Snap("add");
            Click("添加应用");
            var board = store.GetBoards().Single();
            Check(store.GetApps(board.Id).Single().Icon == "money");
            Click("编辑 报销系统");
            Set("应用名称", "费用报销");
            Click("保存修改");
            Check(store.GetApps(board.Id).Single().Name == "费用报销");
            Click("新建工作台");
            Set("工作台名称", "研发协作");
            Click("创建");
            Check(store.GetBoards().Count == 2);
            Check(Find<Button>("打开 费用报销") == null);
            Click("日常办公");
            CheckBoardAndIconEdits(board);
            Click("浏览器设置");
            Click("外部浏览器");
            Click("Edge");
            Snap("settings");
            Click("保存设置");
            if (Find<Button>("保存设置") != null) Click("取消");
            var sample = new (string name, string icon, string host)[]{
                ("办公门户","briefcase","oa"), ("数据看板","chart","data"), ("团队知识库","doc","wiki"),
                ("会议日历","calendar","calendar"), ("代码仓库","code","git"), ("客户管理","users","crm"),
                ("企业邮箱","mail","mail"), ("项目进度","check","projects"), ("云端文件","cloud","drive")
            };
            foreach (var a in sample) store.AddApp(board.Id, a.name, a.icon, "https://" + a.host + ".example.com");
            store.AddBoard("数据分析");
            store.AddBoard("个人工具");
            Click("日常办公");
            Wait(() => !((FrameworkElement)win.FindName("Notice")).IsVisible, 5500);
            Snap("home");
            CheckBoardSorting(board);
            Set("搜索应用", "报销");
            Check(Find<Button>("打开 办公门户") == null);
            Click("清空搜索");
            Check(Find<Button>("打开 办公门户") != null);
            win.Width = win.MinWidth; win.Height = win.MinHeight; Flush();
            Snap("compact");
            Click("编辑 办公门户");
            Snap("compact-edit");
            var save = Find<Button>("保存修改")!;
            Check(save.TranslatePoint(new Point(0, save.ActualHeight), win).Y <= win.ActualHeight);
            Click("删除"); Click("确认删除");
            Check(store.GetApps(board.Id).Count == 9);
            win.Close(); Flush();
            Show();
            Check(Find<Button>("打开 费用报销") != null);
            Click("退出登录");
            Click("退出登录");
            Check(Find<PasswordBox>("密码") != null);
            win.Close(); Flush();
            Show();
            Check(Find<PasswordBox>("密码") != null);
            Snap("login");
            Set("密码", "TestOnly-123");
            Click("登 录");
            Wait(() => Find<Button>("打开 费用报销") != null);
            CheckScrollingSort();
            CheckBoardDeletion();
            CheckTrayAndShortcuts();
            CheckTags();
            CheckBrandIcons();
            CheckAppLayouts();
            CheckWallpaperImages();
            CheckWallpaperUi();
            CheckTransfers();
            CheckOpenModes();
            CheckWebsitePasswordSettings();
            CheckNetworkFailureMessages();
            CheckProxySettings();
            CheckWebViews();
            Console.WriteLine($"Desktop smoke test passed with {checks} assertions");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.ToString());
            if (win != null && win.IsLoaded) Snap("error");
            return 1;
        }
        finally
        {
            if (win != null && win.IsLoaded) win.Close();
            store?.Dispose();
            if (Directory.Exists(folder) && Path.GetFileName(folder).StartsWith("Shiye-UI-") &&
                Path.GetDirectoryName(folder) == Path.TrimEndingDirectorySeparator(Path.GetTempPath()))
                Directory.Delete(folder, true);
            app.Shutdown();
        }
    }
    static void Show(string? directory = null)
    {
        store = new LocalStore(directory ?? folder);
        win = new MainWindow(store, new BrowserService(), preview: true, chooseIcon: () => pickedImage)
        { WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, Left = -5000, Top = -4000 };
        win.Show(); win.Width = 1120; win.Height = 735; Flush();
    }

    sealed class TestHotkeys(Action<string> triggered) : IGlobalHotkeys
    {
        internal readonly Dictionary<string, string> Keys = new();
        internal bool Disposed;
        public void Set(string id, string? value)
        {
            if (value == null) { Keys.Remove(id); return; }
            if (value == "Ctrl+Alt+Q" || Keys.Any(x => x.Key != id && x.Value == value))
                throw new InvalidOperationException("快捷键已被占用。");
            Keys[id] = value;
        }
        public void ClearApps()
        {
            foreach (string id in Keys.Keys.Where(k => k != "launcher").ToArray()) Keys.Remove(id);
        }
        public void Dispose() { Disposed = true; Keys.Clear(); }
        internal void Fire(string id) => triggered(id);
    }

    static void CheckTrayAndShortcuts()
    {
        win.Close(); Flush();
        var directory = Path.Combine(folder, "tray");
        AppEntry entry;
        Board board;
        using (var seed = new LocalStore(directory))
        {
            seed.Register("小林", "TestOnly-123", true);
            var current = seed.AddBoard("日常办公");
            seed.DefaultOpenMode = OpenMode.External;
            board = seed.AddBoard("项目协作");
            seed.LastBoardId = current.Id;
            seed.AddApp(current.Id, "办公门户", "briefcase", "https://oa.example.com");
            seed.AddApp(current.Id, "数据看板", "chart", "https://data.example.com");
            entry = seed.AddApp(board.Id, "团队知识库", "doc", "https://wiki.example.com");
        }

        TestHotkeys bindings = null!;
        List<(string Browser, string Id, string Url)> launches = [];
        void Start()
        {
            store = new LocalStore(directory);
            win = new MainWindow(store, new BrowserService(), preview: true)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false,
                Left = -5000, Top = -4000, Width = 1120, Height = 735,
                PreviewHotkeys = fire => bindings = new TestHotkeys(fire),
                OpenUrl = (browser, id, url, _) => { launches.Add((browser, id, url)); return Task.FromResult("focused"); }
            };
            win.Show(); Flush();
        }
        void Choose(Key key)
        {
            Find<ComboBox>("主键")!.SelectedValue = key;
            Flush();
        }
        Start();
        NativeHotkeyChecks.Run(win, Check);
        using (var tray = new TrayService(win, showIcon: false))
        {
            Check(bindings.Keys.Count == 0);
            Click("快捷键设置");
            Click("设置快捷键 显示拾页");
            Click("保存快捷键");
            Check(store.LauncherHotkey == null && Find<ComboBox>("主键") != null);
            Choose(Key.S);
            Snap("shortcut-edit");
            Click("保存快捷键");
            Check(store.LauncherHotkey == "Ctrl+Alt+S" && bindings.Keys["launcher"] == "Ctrl+Alt+S");
            Click("设置快捷键 显示拾页");
            Choose(Key.Q); Click("保存快捷键");
            Check(All<TextBlock>().Any(x => x.Text.Contains("被占用")));
            Check(store.LauncherHotkey == "Ctrl+Alt+S" && bindings.Keys["launcher"] == "Ctrl+Alt+S");
            Click("取消");
            Set("筛选快捷键", "项目协作");
            Check(Find<Button>("设置快捷键 办公门户") == null);
            Click("设置快捷键 团队知识库");
            Choose(Key.S); Click("保存快捷键");
            Check(store.GetAppHotkeys().Count == 0);
            Choose(Key.D1); Click("保存快捷键");
            Check(bindings.Keys[entry.Id] == "Ctrl+Alt+1" && store.GetAppHotkeys()[entry.Id] == "Ctrl+Alt+1");
            Set("筛选快捷键", "");
            Snap("shortcuts");
            Click("完成");
            Set("搜索应用", "办公");
            Click("隐藏到系统托盘");
            Check(!win.IsVisible && !bindings.Disposed);
            bindings.Fire(entry.Id); Flush();
            Check(!win.IsVisible && launches.Single() == ("chrome", entry.Id, entry.Url));
            bindings.Fire("launcher"); Flush();
            Check(win.IsVisible && Find<TextBox>("搜索应用")?.Text == "办公");
            Click("新增应用"); Set("应用名称", "未保存的输入");
            win.Close(); Flush(); tray.Restore(); Flush();
            Check(Find<TextBox>("应用名称")?.Text == "未保存的输入");
            Click("取消");
            win.WindowState = WindowState.Minimized;
            tray.Restore(); Flush();
            Check(win.WindowState == WindowState.Normal);
            win.Close(); Flush();
            tray.ExitProgram(); Flush();
            Check(bindings.Disposed && !win.IsLoaded);
        }
        Start();
        Check(bindings.Keys.Count == 2 && bindings.Keys[entry.Id] == "Ctrl+Alt+1");
        Click("退出登录"); Click("退出登录");
        Check(bindings.Keys.Count == 1 && bindings.Keys.ContainsKey("launcher"));
        bindings.Fire(entry.Id);
        Check(launches.Count == 1 && Find<PasswordBox>("密码") != null);
        Set("密码", "TestOnly-123"); Click("登 录");
        Wait(() => Find<Button>("快捷键设置") != null);
        Check(bindings.Keys[entry.Id] == "Ctrl+Alt+1");
        Click(board.Name);
        Click("编辑 团队知识库");
        Set("应用链接", "https://example.com/new"); Click("保存修改");
        bindings.Fire(entry.Id); Flush();
        Check(launches.Count == 2 && launches[^1].Url == "https://example.com/new");
        Click("删除工作台"); Click("确认删除");
        Check(!bindings.Keys.ContainsKey(entry.Id));
        Click("快捷键设置"); Click("设置快捷键 显示拾页"); Click("清除快捷键");
        Check(store.LauncherHotkey == null && bindings.Keys.Count == 0);
        Click("完成");
    }

    static Point Center(Button row, BoardList list) =>
        row.TranslatePoint(new Point(row.ActualWidth / 2, row.ActualHeight / 2), list);

    static void CheckBoardSorting(Board active)
    {
        var initial = store.GetBoards();
        var list = All<BoardList>().Single();
        var first = Find<Button>(initial[0].Name)!;
        var last = Find<Button>(initial[^1].Name)!;
        var origin = Center(last, list);
        var top = Center(first, list);
        list.Press(last, origin);
        list.Track(origin + new Vector(0, 1));
        list.Release(origin);
        Check(store.GetBoards().SequenceEqual(initial));
        list.Press(last, origin);
        list.Track(top);
        Check(store.GetBoards().SequenceEqual(initial));
        Flush();
        Snap("sorting");
        list.Cancel(); Flush();
        Check(Center(first, list) == top && Center(last, list) == origin);
        list.Press(last, origin);
        list.Track(top);
        list.Release(new Point(list.ActualWidth + 40, top.Y));
        Check(store.GetBoards().SequenceEqual(initial));

        Set("搜索应用", "报销");
        list.Press(last, origin);
        list.Track(top);
        list.Release(top);
        Flush();
        Check(Center(last, list) == top);
        Check(store.GetBoards().SequenceEqual(initial.TakeLast(1).Concat(initial.SkipLast(1))));
        Check(store.LastBoardId == active.Id && Find<TextBox>("搜索应用")?.Text == "报销");
        Check(Find<Button>("打开 费用报销") != null && Find<Button>("打开 办公门户") == null);
        Click("清空搜索");
        Snap("sorted");
        Click("编辑 费用报销");
        var choices = Find<ComboBox>("所属工作台")!;
        Check(choices.Items.Cast<Board>().SequenceEqual(store.GetBoards()) && Equals(choices.SelectedValue, active.Id));
        Click("取消");
        win.Close(); Flush(); Show();
        Check(store.LastBoardId == active.Id && store.GetBoards()[0] == initial[^1]);
        list = All<BoardList>().Single();
        last = Find<Button>(initial[^1].Name)!;
        Check(Center(last, list) == top);
        list.Press(last, top);
        list.Track(origin);
        list.Release(origin);
        Flush();
        Check(store.GetBoards().SequenceEqual(initial) && Center(last, list) == origin);
        void Choose(string caption)
        {
            var item = last.ContextMenu.Items.OfType<MenuItem>().Single(i => i.Header as string == caption);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Flush();
        }
        Choose("移到最上方");
        Check(store.GetBoards().First() == initial[^1] && Center(last, list) == top);
        Choose("下移");
        Check(store.GetBoards()[1] == initial[^1]);
        Choose("上移");
        Check(store.GetBoards()[0] == initial[^1]);
        Click(initial[^1].Name);
        Check(store.LastBoardId == initial[^1].Id);
        Click(active.Name);
    }

    static void CheckScrollingSort()
    {
        win.Height = win.MinHeight;
        for (int i = 0; i < 12; i++) store.AddBoard("更多工作台" + i);
        Click("新建工作台");
        Set("工作台名称", "最近添加");
        Click("创建");
        var last = store.GetBoards()[^1];
        Check(last.Name == "最近添加" && last.Id == store.LastBoardId);
        var list = All<BoardList>().Single();
        var scroll = All<ScrollViewer>(list).Single();
        var row = Find<Button>(last.Name)!;
        Wait(() => scroll.VerticalOffset > 0 && Center(row, list).Y < list.ActualHeight);
        var destination = new Point(55, 10);
        var previousOffset = scroll.VerticalOffset;
        list.Press(row, Center(row, list));
        list.Track(destination);
        Wait(() => scroll.VerticalOffset < previousOffset);
        list.Cancel();
        Wait(() => scroll.VerticalOffset == previousOffset);
        Check(store.GetBoards()[^1] == last);
        list.Press(row, Center(row, list));
        list.Track(destination);
        Wait(() => scroll.VerticalOffset == 0, 6000);
        list.Release(destination);
        Flush();
        Check(store.GetBoards()[0].Id == last.Id && store.LastBoardId == last.Id);
        Check(Center(row, list).Y < row.ActualHeight);
    }

    static void CheckBoardDeletion()
    {
        win.Close(); Flush();
        var directory = Path.Combine(folder, "board-deletion");
        Board active, other, last;
        AppEntry report, calendar;
        using (var seed = new LocalStore(directory))
        {
            seed.Register("小林", "TestOnly-123", true);
            last = seed.AddBoard("日常办公");
            active = seed.AddBoard("数据分析");
            other = seed.AddBoard("研发协作");
            seed.LastBoardId = active.Id;
            calendar = seed.AddApp(last.Id, "会议日历", "calendar", "https://calendar.example.com");
            report = seed.AddApp(active.Id, "数据看板", "chart", "https://data.example.com");
            seed.AddApp(active.Id, "项目进度", "check", "https://projects.example.com");
            seed.AddApp(other.Id, "代码仓库", "code", "https://git.example.com");
        }
        Show(directory);
        var boards = store.GetBoards();
        var apps = store.GetApps(active.Id);
        void CheckPrompt(Board target, int count)
        {
            var text = string.Join(" ", All<TextBlock>().Select(t => t.Text));
            Check(text.Contains(target.Name) && text.Contains($"{count} 个应用入口"));
            Check(Find<Button>("确认删除") != null && Find<Button>("取消") != null);
        }

        Click("删除工作台");
        CheckPrompt(active, 2);
        Snap("delete-board");
        Click("取消");
        Check(store.GetBoards().SequenceEqual(boards) && store.GetApps(active.Id).SequenceEqual(apps));
        Check(store.LastBoardId == active.Id && Find<Button>("打开 " + report.Name) != null);

        Set("搜索应用", "看板");
        var remove = Find<Button>(other.Name)!.ContextMenu.Items.OfType<MenuItem>()
            .Single(i => i.Header as string == "删除工作台");
        remove.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Flush();
        CheckPrompt(other, 1);
        Click("确认删除");
        Check(Find<Button>(other.Name) == null && store.GetApps(other.Id).Count == 0);
        Check(store.GetBoards().SequenceEqual(boards.Where(b => b.Id != other.Id)));
        Check(Find<TextBox>("搜索应用")?.Text == "看板" && Find<Button>("打开 项目进度") == null);
        Check(store.LastBoardId == active.Id && Find<Button>("打开 " + report.Name) != null);
        Check(store.GetApps(active.Id).SequenceEqual(apps) && store.GetApps(last.Id).Single() == calendar);

        Click("重命名"); Click("删除");
        CheckPrompt(active, 2);
        Click("取消");
        Click("删除工作台"); Click("确认删除");
        Check(store.GetBoards().Single().Id == last.Id && store.GetApps(active.Id).Count == 0);
        Check(store.LastBoardId == last.Id && Find<Button>("打开 " + calendar.Name) != null);

        Click("删除工作台");
        CheckPrompt(last, 1);
        Click("确认删除");
        Check(store.GetBoards().Count == 0 && store.LastBoardId == null && store.GetApps(last.Id).Count == 0);
        Check(Find<TextBox>("工作台名称") != null && Find<Button>("删除工作台") == null);
        Set("工作台名称", "新的工作台");
        Click("创建工作台");
        var created = store.GetBoards().Single();
        Check(created.Name == "新的工作台" && store.LastBoardId == created.Id && Find<Button>("新增应用") != null);
        Click("删除工作台");
        Check(All<TextBlock>().Any(t => t.Text.Contains("没有应用")));
        Click("取消");
        Check(store.GetBoards().Single() == created);
    }

    static void CheckBoardAndIconEdits(Board board)
    {
        var original = store.GetApps(board.Id).Single();
        var other = store.GetBoards().Single(b => b.Id != board.Id);
        Click("重命名");
        Set("工作台名称", "  ");
        Click("保存");
        Check(store.GetBoards().Contains(board));
        Set("工作台名称", "日常事务");
        Snap("rename");
        Click("保存");
        Check(Find<Button>("日常事务") != null && store.GetApps(board.Id).Single() == original);
        var rename = (MenuItem)Find<Button>("日常事务")!.ContextMenu.Items[0];
        rename.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Flush();
        Set("工作台名称", board.Name);
        Click("保存");
        Check(store.GetBoards().Contains(board));

        Click("编辑 费用报销");
        var destination = Find<ComboBox>("所属工作台")!;
        Check(Equals(destination.SelectedValue, board.Id) && All<TextBlock>(destination).Any(t => t.Text == board.Name));
        var dropdown = All<ToggleButton>(destination).Single();
        dropdown.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        Flush();
        Check(destination.IsDropDownOpen && destination.ItemContainerGenerator.ContainerFromItem(other) is ComboBoxItem item
            && All<TextBlock>(item).Any(t => t.Text == other.Name));
        destination.IsDropDownOpen = false;
        destination.SelectedValue = other.Id;
        Click("取消");
        Check(store.GetApps(board.Id).Single() == original && store.GetApps(other.Id).Count == 0);
        Click("编辑 费用报销");
        destination = Find<ComboBox>("所属工作台")!;
        destination.SelectedValue = other.Id;
        Flush();
        Check(All<TextBlock>(destination).Any(t => t.Text == other.Name));
        pickedImage = Path.Combine(folder, "图标.png");
        File.WriteAllText(pickedImage, "not an image");
        Click("上传图片");
        Check(Find<Button>("上传图片") != null && All<TextBlock>().Any(t => t.Text.Contains("图片损坏")));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "extension", "icons", "128.png"), pickedImage, true);
        var dropped = new DataObject();
        dropped.SetData(DataFormats.FileDrop, new[] { pickedImage, pickedImage });
        try { LocalIcons.DroppedFile(dropped); Check(false); }
        catch (ArgumentException ex) { Check(ex.Message.Contains("一张")); }
        dropped.SetData(DataFormats.FileDrop, new[] { pickedImage });
        Check(Find<Button>("上传图片")!.AllowDrop && LocalIcons.DroppedFile(dropped) == pickedImage);
        Click("上传图片");
        Check(Find<Button>("更换图片") != null && HasCustomIcon());
        File.Delete(pickedImage);
        pickedImage = null;
        Click("更换图片");
        Check(HasCustomIcon());
        Click("AI 大模型");
        Check(Find<Button>("更换图片") != null && HasCustomIcon());
        Snap("move");
        Set("应用链接", "invalid");
        Click("保存并移动");
        Check(store.GetApps(board.Id).Single() == original && store.GetApps(other.Id).Count == 0);
        Set("应用链接", original.Url);
        Click("保存并移动");
        var moved = store.GetApps(other.Id).Single();
        Check(store.GetApps(board.Id).Count == 0 && store.LastBoardId == other.Id);
        Check(moved == (original with { BoardId = other.Id, ProfileBoardId = board.Id, Icon = moved.Icon }));
        Check(AppIcon.TryDecode(moved.Icon, out _) && HasCustomIcon());
        win.Close(); Flush(); Show();
        Check(store.LastBoardId == other.Id && store.GetApps(other.Id).Single() == moved && HasCustomIcon());
        Click("编辑 费用报销");
        Check(HasCustomIcon());
        Find<ComboBox>("所属工作台")!.SelectedValue = board.Id;
        Click("保存并移动");
        Check(store.GetApps(board.Id).Single().Icon == moved.Icon && store.GetApps(other.Id).Count == 0);
        Click("编辑 费用报销");
        Click("通用图标"); Click("财务图标");
        Click("保存修改");
        Check(store.GetApps(board.Id).Single() == original && !HasCustomIcon());
        CheckImageFormats(other);
        Click(board.Name);
    }

    static bool HasCustomIcon() => All<Border>().Any(b => b.Background is ImageBrush);

    static void CheckImageFormats(Board other)
    {
        Click("新增应用");
        Set("应用名称", "本地图标测试");
        Set("应用链接", "https://test.example.com");
        Find<ComboBox>("所属工作台")!.SelectedValue = other.Id;
        pickedImage = Path.GetFullPath(Path.Combine("src", "Shiye", "Assets", "Shiye.ico"));
        Click("上传图片");
        Check(HasCustomIcon());
        var pixels = BitmapSource.Create(512, 256, 96, 96, PixelFormats.Bgr24, null, new byte[512 * 256 * 3], 512 * 3);
        foreach (var encoder in new BitmapEncoder[] { new BmpBitmapEncoder(), new GifBitmapEncoder(),
            new JpegBitmapEncoder(), new PngBitmapEncoder() })
        {
            pickedImage = Path.Combine(folder, "test." + encoder.CodecInfo.FileExtensions.Split(',')[0].TrimStart('.'));
            encoder.Frames.Add(BitmapFrame.Create(pixels));
            using (var stream = File.Create(pickedImage)) encoder.Save(stream);
            Click("更换图片");
            var icon = All<Border>().Select(b => b.Background).OfType<ImageBrush>().Single();
            Check(icon.ImageSource is BitmapSource { PixelWidth: 192, PixelHeight: 96 });
            File.Delete(pickedImage);
        }
        using (var large = File.Create(pickedImage)) large.SetLength(10 * 1024 * 1024 + 1);
        Click("更换图片");
        Check(All<TextBlock>().Any(t => t.Text.Contains("不超过 10 MB")) && HasCustomIcon());
        pickedImage = null;
        Click("添加应用");
        Check(store.GetApps(other.Id).Single().Icon.StartsWith(AppIcon.PngPrefix) && HasCustomIcon());
        Click("编辑 本地图标测试");
        Click("删除"); Click("确认删除");
    }
    static void Check(bool condition)
    {
        checks++;
        if (!condition) throw new Exception("Check " + checks + " failed");
    }
    static void Flush()
    {
        win.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }
    static void Wait(Func<bool> condition, int ms = 4000)
    {
        var now = Stopwatch.StartNew();
        while (!condition() && now.ElapsedMilliseconds < ms) { Thread.Sleep(30); Flush(); }
        Check(condition());
    }
    static IEnumerable<T> All<T>(DependencyObject? root = null, bool includeDisabled = false) where T : FrameworkElement
    {
        root ??= win;
        if (root is T item && item.IsVisible && (includeDisabled || item.IsEnabled)) yield return item;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var v in All<T>(VisualTreeHelper.GetChild(root, i), includeDisabled)) yield return v;
    }
    static T? Find<T>(string name) where T : FrameworkElement => All<T>().FirstOrDefault(
        e => AutomationProperties.GetName(e) == name || (e is Button b && b.Content as string == name));
    static void Click(string name)
    {
        var b = Find<Button>(name) ?? throw new Exception("Missing button: " + name);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Flush();
    }
    static void Set(string name, string value)
    {
        if (Find<TextBox>(name) is { } text) text.Text = value;
        else if (Find<PasswordBox>(name) is { } pass) pass.Password = value;
        else throw new Exception("Missing field: " + name);
        Flush();
    }
    static void Snap(string name)
    {
        Flush();
        var root = (FrameworkElement)win.FindName("Shell");
        var image = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(root);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(Path.Combine(output, name + ".png")); enc.Save(file);
    }
}

