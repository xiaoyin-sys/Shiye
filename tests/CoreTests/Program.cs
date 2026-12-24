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
    MoveTests(Path.Combine(temp.FullName, "应用移动和本地图标"));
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

void BoardOrderTests(string directory)
{
    // Simulate v1.1 with non-contiguous rowids and a saved app.
    Directory.CreateDirectory(directory);
    var connection = new SqliteConnectionStringBuilder
    {
        DataSource = Path.Combine(directory, "shiye.db"),
        Pooling = false
    }.ToString();
    void Execute(string sql)
    {
        using var db = new SqliteConnection(connection);
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
    Execute("""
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
    Execute("""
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
        task = task with { BoardId = target.Id, Name = "我的任务", Icon = icon, Url = url + "/1" };
        Require(store.GetApps(source.Id).Count == 0 && store.GetApps(target.Id).SequenceEqual([task, report]),
            "移动保留应用标识，并同时保存其他修改");
        store.DeleteBoard(source.Id);
    }
    using (var store = new LocalStore(directory))
    {
        Require(store.Login("测试", "Work&123", false) && store.GetApps(target.Id).SequenceEqual([task, report]),
            "删除原工作台、重启后，目标工作台保留应用和图片");
        store.UpdateApp(report.Id, report.Name, "disk", report.Url);
        Require(store.GetApps(target.Id).Last() == report with { Icon = "disk" }, "恢复内置图标保留其余字段");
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
        first = first with { BoardId = target.Id, Name = "月度报表", Icon = "web", Url = url + "report" };
        Require(store.GetShortcutTargets().SequenceEqual([
            new AppShortcutTarget(first.Id, first.Name, "财务"),
            new AppShortcutTarget(second.Id, second.Name, "财务"),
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
