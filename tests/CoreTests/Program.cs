using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Shiye.Core;

var checks = 0;
var temp = Directory.CreateTempSubdirectory("ShiyeCoreTests-");
try
{
    AccountTests(Path.Combine(temp.FullName, "账号测试"));
    BoardTests(Path.Combine(temp.FullName, "工作台测试"));
    BoardOrderTests(Path.Combine(temp.FullName, "工作台排序"));
    AppOrderTests(Path.Combine(temp.FullName, "应用排序和布局"));
    MoveTests(Path.Combine(temp.FullName, "应用移动和本地图标"));
    MoveLoginTests(Path.Combine(temp.FullName, "移动时选择网页登录"));
    OpenModeTests(Path.Combine(temp.FullName, "打开方式与工作台清理"));
    WallpaperTests(Path.Combine(temp.FullName, "背景设置"));
    HotkeyTests(Path.Combine(temp.FullName, "快捷键"));
    TagChecks.Run(Path.Combine(temp.FullName, "标签"), Require);
    TransferChecks.Run(Path.Combine(temp.FullName, "迁移"), Require);
    CredentialTests(Path.Combine(temp.FullName, "凭据测试"));
    Console.WriteLine($"PASS: {checks} Shiye.Core checks.");
}
finally
{
    var basePath = Path.GetFullPath(Path.GetTempPath());
    if (temp.FullName.StartsWith(Path.Combine(basePath, "ShiyeCoreTests-"), StringComparison.OrdinalIgnoreCase)
        && temp.Parent?.FullName == Path.TrimEndingDirectorySeparator(basePath))
        temp.Delete(recursive: true);
}

void AccountTests(string directory)
{
    const string username = "张三";
    const string password = " Work&123! ";
    using (var store = new LocalStore(directory))
    {
        Require(!store.HasAccount && store.Username == null && !store.TryResume(), "新库为空");
        Throws<InvalidOperationException>(() => store.GetBoards());
        Throws<InvalidOperationException>(() => store.CountApps("unknown"));
        Require(!store.Login(username, password, true), "尚未注册时不能登录");
        foreach (var user in new[] { "", " \t", "abc\0def", new string('A', 33) })
            Throws<ArgumentException>(() => store.Register(user, password, true));
        foreach (var invalid in new[] { "", "1234567", new string(' ', 12), new string('X', 129) })
            Throws<ArgumentException>(() => store.Register(username, invalid, false));
        Require(!store.HasAccount, "非法注册不写入数据");

        Task.Run(() => store.Register(" 张三 ", password, true)).GetAwaiter().GetResult();
        Require(store.HasAccount && store.Username == username, "唯一账号已保存");
        Throws<InvalidOperationException>(() => store.Register("李四", password, true));
        Require(store.GetBoards().Count == 0 && store.LastBoardId == null, "首次登录时没有工作台");
        Require(store.Browser == "chrome", "默认浏览器");
        Require(store.DefaultOpenMode == OpenMode.Internal, "新账号默认以内置浏览器打开");
    }
    using (var store = new LocalStore(directory))
    {
        Require(store.TryResume(), "跨进程生命周期记住登录");
        store.Logout();
        Require(!store.TryResume(), "退出后不可自动登录");
        Throws<InvalidOperationException>(() => store.AddBoard("不可访问"));
        Throws<InvalidOperationException>(() => store.Browser = "edge");
    }
    using (var store = new LocalStore(directory))
    {
        Require(store.HasAccount && !store.TryResume(), "重启后保留账号，清除登录状态");
        Require(!store.Login("李四", password, true), "不能使用其他用户名登录");
        Require(!store.Login(username, password.Trim(), true), "密码前后空格必须保留");
        Require(!store.TryResume(), "错误密码不得续用登录状态");
        Require(Task.Run(() => store.Login(username, password, true)).GetAwaiter().GetResult(), "后台登录成功");
    }
    using (var store = new LocalStore(directory))
    {
        Require(store.TryResume(), "再次记住登录");
        Require(store.Login(username, password, false), "成功登录，可取消记住");
    }
    using (var store = new LocalStore(directory))
        Require(!store.TryResume(), "未勾选记住时不会恢复旧会话");
}

void BoardTests(string directory)
{
    string username = new('A', 32);
    string password = new('密', 128);
    Board first, second;
    AppEntry one, other;
    const string url = "https://erp.example.com/items?q=你好%20世界&v=2#tab";
    using (var store = new LocalStore(directory))
    {
        store.Register(username, password, false);
        Throws<ArgumentException>(() => store.Browser = "default");
        store.Browser = "edge";
        Throws<ArgumentException>(() => store.AddBoard("  "));
        Throws<ArgumentException>(() => store.AddBoard(new string('台', 25)));
        first = store.AddBoard(" 项目 A ");
        second = store.AddBoard(new string('台', 24));
        Require(first.Name == "项目 A" && first.Id != second.Id, "工作台唯一标识");
        store.LastBoardId = first.Id;
        Throws<InvalidOperationException>(() => store.LastBoardId = "不存在");
        Require(store.LastBoardId == first.Id, "无效选择不会修改已选工作台");
        store.LastBoardId = null;
        Require(store.LastBoardId == null, "可以清除上次选择");
        store.LastBoardId = first.Id;
        store.RenameBoard(first.Id, "财务组 O'Reilly");
        first = first with { Name = "财务组 O'Reilly" };
        Throws<ArgumentException>(() => store.RenameBoard(first.Id, " "));
        Require(store.GetBoards().SequenceEqual([first, second]), "重命名保持标识与顺序");

        foreach (var invalid in new[]
        {
            "", "example.com", "//example.com", @"C:\Users\abc", "file:///C:/temp", "javascript:alert(1)",
            "ftp://intranet", "https://", "http://user@internal", "http://user:pass@internal/",
            "http://@internal/", "http://domain:99999/", "http://site/path\nx", "http://site/a b",
            @"https://host\path", "https://site/\"param"
        })
            Throws<ArgumentException>(() => store.AddApp(first.Id, "测试", "test", invalid));

        Throws<InvalidOperationException>(() => store.AddApp("deleted", "无效", "test", url));
        Throws<ArgumentException>(() => store.AddApp(first.Id, " ", "test", url));
        Throws<ArgumentException>(() => store.AddApp(first.Id, new string('名', 41), "test", url));
        Throws<ArgumentException>(() => store.AddApp(first.Id, "测试", " ", url));
        Throws<ArgumentException>(() => store.AddApp(first.Id, "测试", new string('X', 33), url));
        Require(store.GetApps(first.Id).Count == 0, "非法应用不会写入");

        one = store.AddApp(first.Id, "旧名称", "box", "http://intranet:8080/report?user=a@b");
        var removed = store.AddApp(first.Id, "待删", "web", "https://[::1]:8080/");
        other = store.AddApp(second.Id, new string('名', 40), new string('X', 32), url);
        Require(store.GetApps(first.Id).SequenceEqual([one, removed]), "应用按工作台独立排列");
        Require(store.CountApps(first.Id) == 2 && store.CountApps(second.Id) == 1, "删除确认仅统计目标工作台的应用");
        store.UpdateApp(one.Id, " 报表 ", "disk", " " + url + " ");
        one = one with { Name = "报表", Icon = "disk", Url = url };
        Throws<ArgumentException>(() => store.UpdateApp(one.Id, "报表", "disk", "data:text/html,test"));
        store.DeleteApp(removed.Id);
        Require(store.GetApps(first.Id).SequenceEqual([one]), "应用修改和删除");
        Require(store.GetApps(second.Id).SequenceEqual([other]), "另一个工作台不受影响");
    }
    using (var store = new LocalStore(directory))
    {
        Require(!store.TryResume() && store.Login(username, password, false), "非记住登录重启后需输入密码");
        Require(store.Browser == "edge" && store.LastBoardId == first.Id, "浏览器与选中状态持久化");
        Require(store.GetBoards().SequenceEqual([first, second]), "工作台持久化");
        Require(store.GetApps(first.Id).Single() == one, "中文链接、参数和片段持久化");
        store.DeleteBoard(first.Id);
        Require(store.LastBoardId == null && store.GetApps(first.Id).Count == 0, "删除工作台清除选中状态并级联删除应用");
        Require(store.CountApps(first.Id) == 0 && store.CountApps(second.Id) == 1, "删除后保留其他工作台的应用数量");
        Require(store.GetApps(second.Id).Single() == other, "另一工作台未受级联删除影响");
        Throws<InvalidOperationException>(() => store.DeleteApp(one.Id));
        Throws<InvalidOperationException>(() => store.RenameBoard(first.Id, "已删"));
        store.DeleteBoard(second.Id);
        Require(store.GetBoards().Count == 0 && store.HasAccount, "最后一个工作台可删除，账号保留");
    }
}

static void ExecuteFixtureSql(string directory, string sql)
{
    Directory.CreateDirectory(directory);
    var connection = new SqliteConnectionStringBuilder
    {
        DataSource = Path.Combine(directory, "shiye.db"),
        Pooling = false
    }.ToString();
    using var db = new SqliteConnection(connection);
    db.Open();
    using var cmd = db.CreateCommand();
    cmd.CommandText = sql;
    cmd.ExecuteNonQuery();
}

void BoardOrderTests(string directory)
{
    // Simulate v1.1 with non-contiguous rowids and a saved app.
    ExecuteFixtureSql(directory, """
        CREATE TABLE boards (id TEXT NOT NULL PRIMARY KEY, name TEXT NOT NULL);
        INSERT INTO boards(rowid, id, name) VALUES (2, 'a', '一'), (5, 'b', '二'), (7, 'c', '三'), (8, 'd', '四');
        CREATE TABLE apps (
            id TEXT NOT NULL PRIMARY KEY,
            board_id TEXT NOT NULL REFERENCES boards(id) ON DELETE CASCADE,
            name TEXT NOT NULL, icon TEXT NOT NULL, url TEXT NOT NULL
        );
        INSERT INTO apps VALUES ('app', 'b', '报表', 'box', 'https://example.org/');
        """);
    var a = new Board("a", "一");
    var b = new Board("b", "二") { IconIndex = 1 };
    var c = new Board("c", "三") { IconIndex = 2 };
    var d = new Board("d", "四") { IconIndex = 3 };
    var app = new AppEntry("app", "b", "报表", "box", "https://example.org/");
    Board last;
    using (var store = new LocalStore(directory))
    {
        Throws<InvalidOperationException>(() => store.MoveBoard(a.Id, 2));
        store.Register("工作台", "Work&123", true);
        store.Browser = "edge";
        store.LastBoardId = b.Id;
        Require(store.GetBoards().SequenceEqual([a, b, c, d]) && store.GetApps(b.Id).Single() == app,
            "旧库升级按创建顺序保留原有图标和应用");
        Require(store.LauncherHotkey == null && store.GetAppHotkeys().Count == 0
            && store.GetShortcutTargets().Single() == new AppShortcutTarget(app.Id, app.Name, b.Name),
            "旧库升级时快捷键默认为空，可以选择已有应用");
        store.MoveBoard(b.Id, 1);
        Throws<ArgumentOutOfRangeException>(() => store.MoveBoard(a.Id, -1));
        Throws<ArgumentOutOfRangeException>(() => store.MoveBoard(a.Id, 4));
        Throws<InvalidOperationException>(() => store.MoveBoard("missing", 0));
        Require(store.GetBoards().SequenceEqual([a, b, c, d]), "原地移动或非法输入不改变顺序");
        store.MoveBoard(b.Id, 3);
        Require(store.GetBoards().SequenceEqual([a, c, d, b]), "向下移至末尾，图标跟随工作台");
        store.MoveBoard(d.Id, 0);
        Require(store.GetBoards().SequenceEqual([d, a, c, b]), "向上移至首位");
        store.MoveBoard(b.Id, 1);
        store.RenameBoard(b.Id, "财务");
        b = b with { Name = "财务" };
        store.DeleteBoard(a.Id);
        Throws<InvalidOperationException>(() => store.MoveBoard(a.Id, 0));
        last = store.AddBoard("新建");
        Require(store.GetBoards().SequenceEqual([d, b, c, last]) && last.IconIndex == 4,
            "中间插入、重命名、删除后顺序稳定，新增工作台位于末尾");
        Require(store.LastBoardId == b.Id && store.GetApps(b.Id).Single() == app, "保留当前选中工作台及应用");
    }
    ExecuteFixtureSql(directory, """
        CREATE TRIGGER fail_move BEFORE UPDATE ON board_order WHEN NEW.board_id = 'b'
        BEGIN SELECT RAISE(ABORT, '模拟移动失败'); END;
        """);
    using (var store = new LocalStore(directory))
    {
        Require(store.TryResume() && store.Browser == "edge" && store.LastBoardId == b.Id,
            "持久化后保留登录、浏览器和选中工作台");
        Require(store.GetBoards().SequenceEqual([d, b, c, last]) && store.GetApps(b.Id).Single() == app,
            "重启仍保留工作台顺序、图标和应用");
        Throws<SqliteException>(() => store.MoveBoard(last.Id, 0));
        Require(store.GetBoards().SequenceEqual([d, b, c, last]), "排序写入中断时原子回滚");
    }
}

void AppOrderTests(string directory)
{
    ExecuteFixtureSql(directory, """
        CREATE TABLE boards (id TEXT NOT NULL PRIMARY KEY, name TEXT NOT NULL);
        INSERT INTO boards VALUES ('a', '一'), ('b', '二');
        CREATE TABLE apps (
            id TEXT NOT NULL PRIMARY KEY,
            board_id TEXT NOT NULL REFERENCES boards(id) ON DELETE CASCADE,
            name TEXT NOT NULL, icon TEXT NOT NULL, url TEXT NOT NULL,
            open_mode TEXT NOT NULL DEFAULT 'inherit'
        );
        INSERT INTO apps(rowid, id, board_id, name, icon, url) VALUES
            (2, 'x', 'a', 'X', 'box', 'https://example.org/'),
            (5, 'y', 'a', 'Y', 'box', 'https://example.org/'),
            (9, 'z', 'a', 'Z', 'box', 'https://example.org/'),
            (19, 'q', 'b', 'Q', 'box', 'https://example.org/');
        """);
    string added;
    using (var store = new LocalStore(directory))
    {
        Throws<InvalidOperationException>(() => store.GetAppLayout("a"));
        Throws<InvalidOperationException>(() => store.SetAppLayout("a", AppLayout.List));
        Throws<InvalidOperationException>(() => store.MoveApp("a", "x", 1));
        store.Register("测试", "Work&123", true);
        Require(store.GetApps("a").Select(a => a.Id).SequenceEqual(["x", "y", "z"])
            && store.GetAppLayout("a") == AppLayout.Cards, "旧应用按原顺序以卡片展示");
        store.SetAppLayout("a", AppLayout.Compact);
        store.SetAppLayout("b", AppLayout.List);
        Throws<InvalidOperationException>(() => store.GetAppLayout("missing"));
        Throws<InvalidOperationException>(() => store.SetAppLayout("missing", AppLayout.Cards));
        Throws<ArgumentException>(() => store.SetAppLayout("a", (AppLayout)123));
        store.SetAppHotkey("z", "Ctrl+Alt+Z");
        store.MoveApp("a", "x", 2);
        Require(store.GetApps("a").Select(a => a.Id).SequenceEqual(["y", "z", "x"]), "应用向后移动到末尾");
        store.MoveApp("a", "z", 0);
        store.MoveApp("a", "z", 0);
        Throws<ArgumentOutOfRangeException>(() => store.MoveApp("a", "z", -1));
        Throws<ArgumentOutOfRangeException>(() => store.MoveApp("a", "z", 3));
        Throws<InvalidOperationException>(() => store.MoveApp("a", "q", 0));
        Throws<InvalidOperationException>(() => store.MoveApp("a", "missing", 0));
        store.UpdateApp("z", "a", "Z2", "box", "https://example.org/z");
        Require(store.GetApps("a").Select(a => a.Id).SequenceEqual(["z", "y", "x"])
            && store.GetAppHotkeys()["z"] == "Ctrl+Alt+Z", "应用前移后，原地拖动、非法输入和编辑均保留顺序与快捷键");
        store.UpdateApp("x", "b", "X", "box", "https://example.org/");
        Require(store.GetApps("b").Select(a => a.Id).SequenceEqual(["q", "x"])
            && store.GetApp("x")!.LoginBoardId == "a", "较早创建的应用移入目标工作台末尾，同时保留原登录");
        added = store.AddApp("a", "新建", "box", "https://example.org/").Id;
        Require(store.GetShortcutTargets().Select(t => t.AppId).SequenceEqual(["z", "y", added, "q", "x"]),
            "快捷键选择列表沿用应用顺序，新应用追加至所属工作台末尾");
        string file = Path.Combine(directory, "排序.shiye");
        store.ExportBoards(file, ["a"]);
        var imported = store.ImportBoards(store.ReadTransfer(file), false).Boards.Single();
        Require(store.GetApps(imported.Id).Select(a => a.Name).SequenceEqual(["Z2", "Y", "新建"])
            && store.GetAppLayout(imported.Id) == AppLayout.Cards, "导入保留应用顺序，使用默认布局");
    }
    ExecuteFixtureSql(directory, """
        CREATE TRIGGER fail_move BEFORE UPDATE OF position ON apps WHEN NEW.id = 'z'
        BEGIN SELECT RAISE(ABORT, '模拟移动失败'); END;
        """);
    using (var store = new LocalStore(directory))
    {
        Require(store.TryResume() && store.GetAppLayout("a") == AppLayout.Compact
            && store.GetAppLayout("b") == AppLayout.List, "重启后各工作台独立保留展示方式");
        Require(store.GetApps("a").Select(a => a.Id).SequenceEqual(["z", "y", added])
            && store.GetApps("b").Select(a => a.Id).SequenceEqual(["q", "x"]), "重启后应用顺序稳定");
        Throws<SqliteException>(() => store.MoveApp("a", "z", 1));
        Require(store.GetApps("a").Select(a => a.Id).SequenceEqual(["z", "y", added]), "应用排序写入中断时原子回滚");
    }
}

void MoveTests(string directory)
{
    const string icon = AppIcon.PngPrefix +
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
    const string url = "https://example.org/tasks";
    Board source, target;
    AppEntry task, report;
    using (var store = new LocalStore(directory))
    {
        store.Register("测试", "Work&123", false);
        source = store.AddBoard("工作台一");
        target = store.AddBoard("工作台二");
        task = store.AddApp(source.Id, "任务", "box", url);
        report = store.AddApp(target.Id, "报表", icon, url);
        store.RenameBoard(source.Id, "  产品组  ");
        Require(store.GetBoards().First() == source with { Name = "产品组" }
            && store.GetApps(source.Id).Single() == task, "工作台改名保留原有应用和内置图标");

        Require(AppIcon.TryDecode(icon, out var png), "识别本地图标缩略图");
        var oversized = (byte[])png.Clone();
        oversized[19] = AppIcon.MaxEdge + 1;
        foreach (var invalid in new[]
        {
            "data:image/png;base64,!", "data:text/plain;base64,YQ==", icon[..^4], icon + "AAAA",
            AppIcon.PngPrefix + Convert.ToBase64String(oversized),
            AppIcon.PngPrefix + Convert.ToBase64String(new byte[png.Length]),
            AppIcon.PngPrefix + Convert.ToBase64String(new byte[AppIcon.MaxPngBytes + 1])
        })
        {
            Require(!AppIcon.TryDecode(invalid, out _), "拒绝损坏或超限的本地图标");
            Throws<ArgumentException>(() => store.UpdateApp(task.Id, target.Id, "无效", invalid, url));
        }
        var deleted = store.AddBoard("临时");
        store.DeleteBoard(deleted.Id);
        Throws<InvalidOperationException>(() => store.UpdateApp(task.Id, deleted.Id, "无效", icon, url + "/1"));
        Throws<ArgumentException>(() => store.UpdateApp(task.Id, " ", "无效", icon, url));
        Throws<ArgumentException>(() => store.UpdateApp(task.Id, target.Id, "无效", icon, "bad url"));
        Throws<InvalidOperationException>(() => store.UpdateApp("missing", target.Id, "无效", icon, url));
        Require(store.GetApps(source.Id).Single() == task && store.GetApps(target.Id).Single() == report,
            "移动失败时应用的所属工作台、名称、图标和地址均保持原状");

        store.UpdateApp(task.Id, target.Id, " 我的任务 ", icon, url + "/1");
        task = task with { BoardId = target.Id, ProfileBoardId = source.Id, Name = "我的任务", Icon = icon, Url = url + "/1" };
        Require(store.GetApps(source.Id).Count == 0 && store.GetApps(target.Id).SequenceEqual([report, task]),
            "移动至目标末尾，保留应用标识，并同时保存其他修改");
        store.DeleteBoard(source.Id);
        task = task with { ProfileBoardId = null };
    }
    using (var store = new LocalStore(directory))
    {
        Require(store.Login("测试", "Work&123", false) && store.GetApps(target.Id).SequenceEqual([report, task]),
            "删除原工作台、重启后，目标工作台保留应用和图片");
        store.UpdateApp(report.Id, report.Name, "disk", report.Url);
        Require(store.GetApps(target.Id).First() == report with { Icon = "disk" }, "恢复内置图标保留其余字段");
    }
}

void MoveLoginTests(string directory)
{
    const string url = "https://work.example.com/report";
    const string same = "HTTPS://WORK.EXAMPLE.COM:443/detail#recent";
    Require(LocalStore.SameOrigin(url, same) && LocalStore.SameOrigin("http://[::1]", "http://[::1]:80/"),
        "同源判断忽略路径、域名大小写及默认端口");
    foreach (string other in new[] { "http://work.example.com", "https://work.example.com:444",
        "https://other.example.com", "https://work.example.com.example.org", "https://@work.example.com", "bad" })
        Require(!LocalStore.SameOrigin(url, other) && !LocalStore.SameOrigin(other, url), "不同源或非法地址不能沿用登录");

    Board a, b, c;
    AppEntry app;
    using (var store = new LocalStore(directory))
    {
        Throws<InvalidOperationException>(() => store.CountProfileUsers("none"));
        store.Register("测试", "Work&123", true);
        a = store.AddBoard("一");
        b = store.AddBoard("二");
        c = store.AddBoard("三");
        app = store.AddApp(a.Id, "开发", "gitlab", url, OpenMode.Internal);
        var own = store.AddApp(b.Id, "测试", "github", url);
        Require(app.LoginBoardId == a.Id && store.CountProfileUsers(a.Id) == 0, "新增应用使用本工作台登录");
        store.UpdateApp(app.Id, b.Id, app.Name, app.Icon, same, app.OpenMode, keepLogin: true);
        Require(store.GetApp(app.Id) is { } moved && moved.BoardId == b.Id && moved.LoginBoardId == a.Id &&
            store.CountProfileUsers(a.Id) == 1 && store.GetApp(own.Id) == own, "沿用原登录不改动目标工作台其他入口");
        store.UpdateApp(app.Id, c.Id, app.Name, app.Icon, url);
        store.SaveApp(app.Id, null, app.Name, app.Icon, url, OpenMode.External);
        store.SetAppOpenMode(app.Id, OpenMode.Internal);
        Require(store.FindApp(app.Id) == app with { BoardId = c.Id, ProfileBoardId = a.Id } &&
            store.CountProfileUsers(a.Id) == 1 && store.CountProfileUsers(b.Id) == 0, "再次移动并切换打开方式保留最初的资料");
        Throws<InvalidOperationException>(() =>
            store.UpdateApp(app.Id, "missing", app.Name, "grid", url, app.OpenMode, keepLogin: false));
        Require(store.GetApp(app.Id) == app with { BoardId = c.Id, ProfileBoardId = a.Id }, "移动失败保留原关联和图标");
        store.UpdateApp(app.Id, a.Id, app.Name, app.Icon, url);
        Require(store.GetApp(app.Id) == app && store.CountProfileUsers(a.Id) == 0, "移回原工作台清除多余关联");

        store.UpdateApp(app.Id, b.Id, app.Name, app.Icon, url, app.OpenMode, keepLogin: false);
        Require(store.GetApp(app.Id) == app with { BoardId = b.Id }, "选择目标登录不沿用旧资料");
        store.UpdateApp(app.Id, c.Id, app.Name, app.Icon, url);
        Require(store.GetApp(app.Id)?.LoginBoardId == b.Id, "再次移动沿用上一次选中的登录");
        store.UpdateApp(app.Id, c.Id, app.Name, app.Icon, url, app.OpenMode, keepLogin: false);
        Require(store.GetApp(app.Id) == app with { BoardId = c.Id }, "原地编辑可改用本工作台登录");

        store.UpdateApp(app.Id, a.Id, app.Name, app.Icon, "https://other.example.com/report");
        Require(store.GetApp(app.Id)?.ProfileBoardId == null, "同时换站和移动时清除关联");
        store.UpdateApp(app.Id, c.Id, app.Name, app.Icon, "https://other.example.com/list");
        store.UpdateApp(app.Id, app.Name, app.Icon, url);
        Require(store.GetApp(app.Id) == app with { BoardId = c.Id }, "原地换站时清除关联");
        store.UpdateApp(app.Id, a.Id, app.Name, app.Icon, url);

        var file = Path.Combine(directory, "login.shiye");
        store.ExportBoards(file, [a.Id]);
        var json = File.ReadAllText(file);
        Require(!json.Contains(c.Id) && !json.Contains("profileBoard", StringComparison.OrdinalIgnoreCase),
            "导出不携带登录资料关联");
        var imported = store.ImportBoards(store.ReadTransfer(file), false).Boards.Single();
        Require(store.GetApps(imported.Id).Single().LoginBoardId == imported.Id, "导入应用使用新工作台登录");
    }
    using (var store = new LocalStore(directory))
    {
        Throws<InvalidOperationException>(() => store.UpdateApp(app.Id, b.Id, app.Name, app.Icon, url, app.OpenMode, false));
        Require(store.TryResume() && store.GetApp(app.Id) == app with { ProfileBoardId = c.Id },
            "重启后保留应用的本地登录关联");
        store.DeleteBoard(c.Id);
        Require(store.GetApp(app.Id) == app && store.CountProfileUsers(c.Id) == 0 &&
            store.PendingProfileDeletions().Contains(c.Id), "删除来源工作台后保留入口并回退到所属工作台登录");
        store.UpdateApp(app.Id, b.Id, app.Name, app.Icon, url);
        store.DeleteBoard(b.Id);
        Require(store.GetApp(app.Id) == null && store.CountProfileUsers(a.Id) == 0 &&
            !store.PendingProfileDeletions().Contains(a.Id), "删除目标工作台不清理沿用的原登录资料");
    }
}

void OpenModeTests(string directory)
{
    // Open a pre-1.5 database with a real fixture account and an existing app.
    Directory.CreateDirectory(directory);
    var database = new SqliteConnectionStringBuilder
    {
        DataSource = Path.Combine(directory, "shiye.db"), Pooling = false
    }.ToString();
    const string original = "11111111111111111111111111111111", url = "https://example.org/";
    using (var db = new SqliteConnection(database))
    {
        db.Open();
        using var seed = db.CreateCommand();
        seed.CommandText = """
            CREATE TABLE boards(id TEXT NOT NULL PRIMARY KEY, name TEXT NOT NULL,
                tag_text TEXT NOT NULL DEFAULT '', tag_color TEXT NOT NULL DEFAULT 'red');
            CREATE TABLE apps(id TEXT NOT NULL PRIMARY KEY, board_id TEXT NOT NULL REFERENCES boards(id) ON DELETE CASCADE,
                name TEXT NOT NULL, icon TEXT NOT NULL, url TEXT NOT NULL);
            CREATE TABLE account(id INTEGER PRIMARY KEY, username TEXT NOT NULL, salt BLOB NOT NULL,
                rounds INTEGER NOT NULL, password_hash BLOB NOT NULL, session_blob BLOB, session_hash BLOB,
                browser TEXT NOT NULL DEFAULT 'chrome', last_board_id TEXT REFERENCES boards(id) ON DELETE SET NULL);
            INSERT INTO boards VALUES ($board, '原工作台', '重要', 'purple');
            INSERT INTO apps VALUES ('app', $board, '报表', 'chart', $url);
            INSERT INTO account VALUES (1, '测试', $salt, 600000, $hash, NULL, NULL, 'edge', $board);
            """;
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        seed.Parameters.AddWithValue("$board", original);
        seed.Parameters.AddWithValue("$url", url);
        seed.Parameters.AddWithValue("$salt", salt);
        seed.Parameters.AddWithValue("$hash", Rfc2898DeriveBytes.Pbkdf2("Work&123", salt, 600_000, HashAlgorithmName.SHA256, 32));
        seed.ExecuteNonQuery();
    }

    Board other;
    AppEntry app;
    using (var store = new LocalStore(Path.GetRelativePath(Environment.CurrentDirectory, directory)))
    {
        Require(Path.IsPathFullyQualified(store.DataDirectory) && store.DataDirectory == Path.GetFullPath(directory),
            "WebView 数据目录使用数据库所在的绝对路径");
        Throws<InvalidOperationException>(() => _ = store.DefaultOpenMode);
        Throws<InvalidOperationException>(() => store.SetOpenSettings(OpenMode.External, "chrome"));
        Throws<InvalidOperationException>(() => store.SetAppOpenMode("app", OpenMode.Internal));
        Throws<InvalidOperationException>(() => store.GetApp("app"));
        Require(store.Login("测试", "Work&123", true) && store.DefaultOpenMode == OpenMode.Internal
            && store.Browser == "edge" && store.LastBoardId == original && store.GetBoards().Single().TagText == "重要",
            "旧账号升级默认内置，保留浏览器、选中工作台和标签");
        app = new AppEntry("app", original, "报表", "chart", url);
        Require(store.GetApp("app") == app && app.OpenMode == OpenMode.Inherit, "旧应用默认跟随全局");
        Require(store.GetWallpaper() == new Wallpaper("plain"), "旧版升级保留纯色背景");

        const OpenMode invalid = (OpenMode)99;
        Throws<ArgumentException>(() => store.DefaultOpenMode = OpenMode.Inherit);
        Throws<ArgumentException>(() => store.DefaultOpenMode = invalid);
        Throws<ArgumentException>(() => store.SetOpenSettings(OpenMode.External, "invalid"));
        Throws<ArgumentException>(() => store.SetOpenSettings(OpenMode.Inherit, "chrome"));
        Throws<ArgumentException>(() => store.AddApp(original, "错误", "box", url, invalid));
        Throws<ArgumentException>(() => store.SetAppOpenMode(app.Id, invalid));
        Throws<ArgumentException>(() => store.UpdateApp(app.Id, "修改", "box", url, invalid));
        Throws<InvalidOperationException>(() => store.SetAppOpenMode("missing", OpenMode.Internal));
        Require(store.DefaultOpenMode == OpenMode.Internal && store.Browser == "edge"
            && store.GetApps(original).Single() == app, "非法设置不会部分写入");
        store.SetOpenSettings(OpenMode.External, "chrome");
        other = store.AddBoard("新工作台");
        var added = store.AddApp(original, "采购", "grid", url, OpenMode.Internal);
        Require(added.OpenMode == OpenMode.Internal && store.FindApp(added.Id) == added
            && store.AddApp(original, "库存", "grid", url).OpenMode == OpenMode.Inherit,
            "创建应用可以独立指定打开方式或跟随全局");

        store.SetAppOpenMode(app.Id, OpenMode.Internal);
        store.UpdateApp(app.Id, "新报表", "grid", url);
        store.UpdateApp(app.Id, other.Id, "新报表", "grid", url);
        store.SaveApp(app.Id, null, "新报表", "grid", url + "a");
        app = app with { BoardId = other.Id, ProfileBoardId = original, Name = "新报表", Icon = "grid", Url = url + "a", OpenMode = OpenMode.Internal };
        Require(store.GetApp(app.Id) == app, "旧版编辑和跨工作台移动保留打开方式");
        store.UpdateApp(app.Id, app.Name, app.Icon, app.Url, OpenMode.External);
        Require(store.GetApp(app.Id)?.OpenMode == OpenMode.External, "编辑应用时可切换为外部浏览器");
        store.SaveApp(app.Id, null, app.Name, app.Icon, app.Url, OpenMode.Inherit);
        Require(store.GetApp(app.Id)?.OpenMode == OpenMode.Inherit, "应用可恢复跟随全局");
        store.UpdateApp(app.Id, other.Id, app.Name, app.Icon, app.Url, OpenMode.Internal);
        Throws<InvalidOperationException>(() => store.UpdateApp(app.Id, "missing", "无效", "box", url, OpenMode.External));
        Require(store.GetApps(other.Id).Single() == app, "修改失败时不改动打开方式和其他字段");
        store.DeleteBoard(original);
        app = app with { ProfileBoardId = null };
        Require(store.GetApp(added.Id) == null && store.PendingProfileDeletions().SequenceEqual([original]),
            "删除工作台同步记录待清理标识");
    }
    using (var store = new LocalStore(directory))
    {
        Require(store.PendingProfileDeletions().SequenceEqual([original]), "重启后登录前可继续清理已删除的工作台");
        Throws<ArgumentException>(() => store.MarkProfileDeleted(@"..\private"));
        store.MarkProfileDeleted(original);
        store.MarkProfileDeleted(original);
        Require(store.PendingProfileDeletions().Count == 0, "成功清理后重复确认无副作用");
        Require(store.TryResume() && store.DefaultOpenMode == OpenMode.External && store.Browser == "chrome"
            && store.GetApp(app.Id) == app, "重启保留全局设置和应用独立配置");
        using var db = new SqliteConnection(database);
        db.Open();
        using var seed = db.CreateCommand();
        seed.CommandText = """
            INSERT INTO boards(id, name) VALUES ('..\private', '非法旧标识');
            INSERT INTO pending_profile_deletions(board_id) VALUES ($live);
            """;
        seed.Parameters.AddWithValue("$live", other.Id);
        seed.ExecuteNonQuery();
        store.DeleteBoard(@"..\private");
        Require(store.PendingProfileDeletions().Count == 0, "非法目录和仍存在的工作台不会交给清理程序");
        store.MarkProfileDeleted(other.Id);
        using var trigger = db.CreateCommand();
        trigger.CommandText = """
            CREATE TRIGGER fail_cleanup BEFORE INSERT ON pending_profile_deletions
            BEGIN SELECT RAISE(ABORT, '模拟队列写入失败'); END;
            """;
        trigger.ExecuteNonQuery();
        Throws<InvalidOperationException>(() => store.DeleteBoard(other.Id));
        Require(store.GetBoards().Single() == other && store.GetApp(app.Id) == app,
            "写入清理任务失败时工作台和应用一起回滚");
    }
}

void WallpaperTests(string directory)
{
    var plain = new Wallpaper("plain");
    // Marker bytes stand in for a normalized image. Desktop tests handle actual pixel decoding.
    byte[] jpeg = [0xff, 0xd8, 0xff, 0xe0, 0, 2, 0xff, 0xd9];
    var custom = new Wallpaper("custom", jpeg, 80);
    using (var store = new LocalStore(directory))
    {
        Throws<InvalidOperationException>(() => store.GetWallpaper());
        Throws<InvalidOperationException>(() => store.SetWallpaper(plain));
        store.Register("背景", "TestOnly-123", true);
        Require(store.GetWallpaper() == plain, "新账号使用纯色背景");
        foreach (var key in new[] { "mist", "meadow", "dusk", "iris", "dawn", "plain" })
        {
            var preset = new Wallpaper(key, Fade: 0);
            store.SetWallpaper(preset);
            Require(store.GetWallpaper() == preset, $"首次创建工作台前可切换全局背景 {key}");
        }
        var a = store.AddBoard("开发");
        var b = store.AddBoard("办公");
        var archive = Path.Combine(directory, "应用.shiye");
        store.ExportBoards(archive, [a.Id, b.Id]);
        byte[] original = File.ReadAllBytes(archive);
        store.SetWallpaper(custom);
        foreach (var invalid in new Wallpaper[]
        {
            new("not-a-preset"), new("custom"), new("custom", []), new("custom", [1, 2, 3]),
            new("mist", jpeg), new("dusk", Fade: -1), new("meadow", Fade: 81),
            new("custom", new byte[Wallpaper.MaxImageBytes + 1])
        })
            Throws<ArgumentException>(() => store.SetWallpaper(invalid));
        store.ExportBoards(archive, [a.Id, b.Id]);
        Require(File.ReadAllBytes(archive).SequenceEqual(original), "自定义背景不进入导出文件");
        store.DeleteBoard(a.Id);
        store.DeleteBoard(b.Id);
        Require(store.GetWallpaper().Key == "custom", "删除所有工作台不清除全局背景");
        store.ImportBoards(store.ReadTransfer(archive), false);
    }
    using (var store = new LocalStore(directory))
    {
        Require(store.TryResume() && store.GetWallpaper() is { Key: "custom", Fade: 80, Image: { } saved }
                && saved.SequenceEqual(jpeg), "非法设置、工作台导入和重启不影响有效背景");
        store.SetWallpaper(plain);
        Require(store.GetWallpaper() == plain, "恢复默认后移除自定义图片");
        store.Logout();
        Throws<InvalidOperationException>(() => store.GetWallpaper());
        Throws<InvalidOperationException>(() => store.SetWallpaper(custom));
    }
}

void HotkeyTests(string directory)
{
    const string launcher = "Ctrl+Alt+S", firstKey = "Ctrl+Shift+F2", secondKey = "Ctrl+Alt+Z";
    const string url = "https://example.org/";
    Board source, target;
    AppEntry first, second, spare;

    void CheckLocked(LocalStore store, string appId)
    {
        Throws<InvalidOperationException>(() => store.LauncherHotkey = null);
        Throws<InvalidOperationException>(() => store.GetAppHotkeys());
        Throws<InvalidOperationException>(() => store.GetShortcutTargets());
        Throws<InvalidOperationException>(() => store.SetAppHotkey(appId, firstKey));
        Throws<InvalidOperationException>(() => store.SetAppHotkey(appId, null));
        Throws<InvalidOperationException>(() => store.FindApp(appId));
    }

    using (var store = new LocalStore(directory))
    {
        Require(store.LauncherHotkey == null, "首次启动未配置呼出快捷键");
        CheckLocked(store, "missing");
        store.Register("快捷键", "Work&123", false);
        Require(store.GetShortcutTargets().Count == 0 && store.GetAppHotkeys().Count == 0,
            "没有工作台时快捷键列表为空");
        store.LauncherHotkey = " " + launcher + " ";
        source = store.AddBoard("办公");
        target = store.AddBoard("其他");
        first = store.AddApp(source.Id, "报表", "box", url);
        second = store.AddApp(target.Id, "报表", "web", url);
        spare = store.AddApp(source.Id, "其他应用", "disk", url);
        store.SetAppHotkey(first.Id, firstKey);
        store.SetAppHotkey(first.Id, firstKey);
        store.SetAppHotkey(second.Id, secondKey);
        Require(store.GetShortcutTargets().SequenceEqual([
            new AppShortcutTarget(first.Id, first.Name, source.Name),
            new AppShortcutTarget(spare.Id, spare.Name, source.Name),
            new AppShortcutTarget(second.Id, second.Name, target.Name)
        ]), "快捷键可选应用包含未配置项，按工作台和应用顺序分组");

        foreach (var invalid in new[] { " ", "Ctrl+\0B", new string('X', 49) })
        {
            Throws<ArgumentException>(() => store.SetAppHotkey(first.Id, invalid));
            Throws<ArgumentException>(() => store.LauncherHotkey = invalid);
        }
        Throws<ArgumentException>(() => store.SetAppHotkey(null!, null));
        Throws<InvalidOperationException>(() => store.SetAppHotkey("missing", "Ctrl+Alt+H"));
        Throws<InvalidOperationException>(() => store.SetAppHotkey(first.Id, secondKey));
        Throws<InvalidOperationException>(() => store.SetAppHotkey(first.Id, launcher.ToLowerInvariant()));
        Throws<InvalidOperationException>(() => store.LauncherHotkey = firstKey.ToUpperInvariant());
        var keys = store.GetAppHotkeys();
        Require(store.LauncherHotkey == launcher && keys.Count == 2 && keys[first.Id] == firstKey
            && keys[second.Id] == secondKey, "快捷键冲突时保留双方原绑定，同名应用互不影响");

        store.MoveBoard(target.Id, 0);
        store.RenameBoard(target.Id, "财务");
        store.UpdateApp(first.Id, target.Id, "月度报表", "web", url + "report");
        first = first with { BoardId = target.Id, ProfileBoardId = source.Id, Name = "月度报表", Icon = "web", Url = url + "report" };
        Require(store.GetShortcutTargets().SequenceEqual([
            new AppShortcutTarget(second.Id, second.Name, "财务"),
            new AppShortcutTarget(first.Id, first.Name, "财务"),
            new AppShortcutTarget(spare.Id, spare.Name, source.Name)
        ]), "快捷键列表跟随工作台排序、重命名和应用移动");
        store.Logout();
        Require(store.LauncherHotkey == launcher, "退出后仍能呼出登录窗口");
        CheckLocked(store, first.Id);
    }
    using (var store = new LocalStore(directory))
    {
        Require(store.LauncherHotkey == launcher && store.Login("快捷键", "Work&123", false),
            "重启后保留呼出快捷键");
        Require(store.GetAppHotkeys()[first.Id] == firstKey && store.FindApp(first.Id) == first,
            "重启后应用快捷键找到已更新的应用");
        store.DeleteApp(first.Id);
        Require(store.FindApp(first.Id) == null && !store.GetAppHotkeys().ContainsKey(first.Id),
            "删除应用自动移除快捷键");
        store.SetAppHotkey(spare.Id, firstKey);
        store.DeleteBoard(target.Id);
        Require(store.FindApp(second.Id) == null && store.GetAppHotkeys().Single().Key == spare.Id,
            "删除工作台仅清除本工作台的应用快捷键");
        store.LauncherHotkey = secondKey;
        store.SetAppHotkey(spare.Id, launcher);
        Require(store.LauncherHotkey == secondKey && store.GetAppHotkeys()[spare.Id] == launcher,
            "可以改绑并复用已释放的组合");
        store.SetAppHotkey(spare.Id, null);
        store.SetAppHotkey(spare.Id, null);
        store.LauncherHotkey = null;
    }
    using (var store = new LocalStore(directory))
        Require(store.LauncherHotkey == null && store.Login("快捷键", "Work&123", false)
            && store.GetAppHotkeys().Count == 0 && store.FindApp(spare.Id) == spare, "清除快捷键保留应用");
}

void CredentialTests(string directory)
{
    const string password = "AbCd!123";
    using (var store = new LocalStore(directory))
        store.Register("A", password, true);

    var path = Path.Combine(directory, "shiye.db");
    Require(File.ReadAllBytes(path).AsSpan().IndexOf(Encoding.UTF8.GetBytes(password)) < 0, "数据库中无明文密码");
    using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
    {
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT salt, rounds, password_hash, session_blob, session_hash FROM account";
        using var row = cmd.ExecuteReader();
        Require(row.Read(), "账号记录存在");
        var salt = (byte[])row[0];
        int rounds = row.GetInt32(1);
        var hash = (byte[])row[2];
        var token = ProtectedData.Unprotect((byte[])row[3], salt, DataProtectionScope.CurrentUser);
        Require(salt.Length >= 16 && rounds >= 600_000, "密码盐与迭代次数");
        Require(hash.SequenceEqual(Rfc2898DeriveBytes.Pbkdf2(password, salt, rounds, HashAlgorithmName.SHA256, 32)), "密码哈希");
        Require(token.Length == 32 && !token.SequenceEqual(hash) && SHA256.HashData(token).SequenceEqual((byte[])row[4]),
            "DPAPI 保护独立登录令牌");
        row.Close();
        cmd.CommandText = "UPDATE account SET session_blob = randomblob(48)";
        cmd.ExecuteNonQuery();
    }
    using (var store = new LocalStore(directory))
    {
        Require(!store.TryResume(), "受损的自动登录令牌失效");
        Throws<InvalidOperationException>(() => store.GetBoards());
        Require(store.Login("A", password, true), "凭据受损仍能使用原密码登录");
    }
}

void Require(bool match, string description)
{
    if (!match)
        throw new Exception($"检查失败：{description}");
    checks++;
}

void Throws<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T ex) when (ex.Message.Any(c => c >= '\u4e00' && c <= '\u9fff'))
    {
        checks++;
        return;
    }
    throw new Exception($"应以中文提示抛出 {typeof(T).Name}");
}
