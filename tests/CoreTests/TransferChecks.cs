using System.Text.Json;
using Microsoft.Data.Sqlite;
using Shiye.Core;

internal static class TransferChecks
{
    internal static void Run(string directory, Action<bool, string> check)
    {
        void Reject<T>(Action run) where T : Exception
        {
            try { run(); }
            catch (T) { check(true, "已拒绝非法操作"); return; }
            throw new Exception($"预期抛出 {typeof(T).Name}");
        }

        const string image = AppIcon.PngPrefix +
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
        const string url = "https://example.org/path?name=测试#tab";
        var source = Path.Combine(directory, "原电脑");
        var destination = Path.Combine(directory, "新电脑");
        var path = Path.Combine(directory, "工作台.shiye");
        var longName = new string('台', 20) + "📝工作";
        Board work;
        AppEntry report;
        using (var store = new LocalStore(source))
        {
            Reject<InvalidOperationException>(() => store.ExportBoards(path, ["missing"]));
            store.Register("private-user", "PrivatePassword", true);
            store.LauncherHotkey = "Ctrl+Alt+S";
            store.Browser = "edge";
            work = store.AddBoard("work", "常用", "purple");
            var excluded = store.AddBoard("excluded");
            store.AddApp(excluded.Id, "secret", "globe", "https://excluded.example.org");
            var empty = store.AddBoard(longName);
            store.MoveBoard(empty.Id, 0);
            report = store.AddApp(work.Id, "月报", image, url, OpenMode.External);
            var review = store.AddApp(work.Id, "审批", "box", url);
            var card = store.AddApp(work.Id, "签到", "briefcase", url);
            store.SetAppHotkey(report.Id, "Ctrl+Alt+B");
            store.SetAppHotkey(review.Id, "Ctrl+Shift+F11");
            store.SetAppHotkey(card.Id, "Alt+Shift+1");

            Reject<ArgumentException>(() => store.ExportBoards(Path.Combine(source, "shiye.db"), [work.Id]));
            Reject<ArgumentException>(() => store.ExportBoards(path, []));
            store.ExportBoards(path, [work.Id]);
            store.ExportBoards(path, [work.Id, empty.Id]);
            var original = File.ReadAllText(path);
            Reject<InvalidOperationException>(() => store.ExportBoards(path, [work.Id, "missing"]));
            check(original == File.ReadAllText(path), "导出失败不覆盖已有文件");
            using var document = JsonDocument.Parse(original);
            var root = document.RootElement;
            var exported = root.GetProperty("boards");
            check(root.GetProperty("format").GetString() == "shiye" && root.GetProperty("version").GetInt32() == 1
                && exported.GetArrayLength() == 2 && exported[0].GetProperty("name").GetString() == longName,
                "仅导出所选工作台并沿用原顺序");
            check(root.EnumerateObject().Count() == 3 && exported[1].EnumerateObject().Count() == 4
                && exported[1].GetProperty("apps")[0].EnumerateObject().Count() == 4
                && !new[] { "private-user", "PrivatePassword", "edge", work.Id, report.Id, "excluded", "launcher",
                    "secret", "shiye.db", "shortcutKey", "session", "Ctrl+Alt+S" }.Any(original.Contains),
                "文件不包含账号、凭据、本地标识、浏览器或未选工作台");
        }

        using var target = new LocalStore(destination);
        Reject<InvalidOperationException>(() => target.ReadTransfer(path));
        target.Register("本机", "Work&123", false);
        target.DefaultOpenMode = OpenMode.External;
        target.LauncherHotkey = "Alt+Shift+1";
        var local = target.AddBoard("WORK");
        target.LastBoardId = local.Id;
        target.AddBoard("work（2）");
        target.AddBoard(longName);
        var existing = target.AddApp(local.Id, "本机", "grid", url);
        target.SetAppHotkey(existing.Id, "Ctrl+Alt+B");
        var preview = target.ReadTransfer(path);
        var boards = preview.Boards;
        check(boards is ICollection<TransferBoard> { IsReadOnly: true }
            && boards[1].Apps is ICollection<TransferApp> { IsReadOnly: true }
            && boards[0].Apps.Count == 0 && boards[1].Apps[0] == new TransferApp("月报", image, url, "Ctrl+Alt+B")
            && boards[1].TagText == "常用" && boards[1].TagColor == "purple", "只读预览保留空工作台、标签、图片、地址和快捷键");
        target.Logout();
        Reject<InvalidOperationException>(() => target.ImportBoards(preview, true));
        check(target.Login("本机", "Work&123", false), "本机账号仍可登录");

        foreach (var bad in new[]
        {
            "{", "null", "{}", """{"format":"shiye","version":1,"boards":null}""",
            """{"format":"shiye","version":1,"version":1,"boards":[]}""",
            """{"format":"shiye","version":1,"boards":[null]}""",
            """{"format":"shiye","version":1,"boards":[{"name":"a","apps":null}]}""",
            """{"format":"other","version":1,"boards":[{"name":"a","apps":[]}]}""",
            """{"format":"shiye","version":2,"boards":[{"name":"a","apps":[]}]}""",
            """{"format":"shiye","version":1,"boards":[{"name":"a","tagText":"b","tagColor":"black","apps":[]}]}"""
        })
        {
            File.WriteAllText(path, bad);
            Reject<InvalidDataException>(() => target.ReadTransfer(path));
        }
        foreach (var bad in new[]
        {
            new TransferApp("应用", "box", "file:///C:/private"),
            new TransferApp("应用", "box", "https://user:pass@example.org/"),
            new TransferApp("应用", @"C:\secret.png", url),
            new TransferApp("应用", "data:image/png;base64,aA==", url),
            new TransferApp("应用", "grid", url, "Ctrl+K"),
            new TransferApp("应用", "grid", url, "Alt+F4"),
            new TransferApp("应用", "grid", url, "Win+X"),
            new TransferApp("应用", "grid", url, "Ctrl+Shift+F12")
        })
        {
            var data = new { format = "shiye", version = 1, boards = new[] { new TransferBoard("a", [bad]) } };
            File.WriteAllText(path, JsonSerializer.Serialize(data, JsonSerializerOptions.Web));
            Reject<InvalidDataException>(() => target.ReadTransfer(path));
        }
        using (var file = File.Create(path)) file.SetLength(64L * 1024 * 1024 + 1);
        Reject<InvalidDataException>(() => target.ReadTransfer(path));
        check(target.GetBoards().Count == 3, "预览失败不写入任何工作台");

        // Import the immutable preview, even if the selected file has been replaced.
        var result = target.ImportBoards(preview, true);
        var imported = result.Boards[1];
        check(result.Boards[0].Name == new string('台', 20) + "（2）" && imported.Name == "work（3）"
            && imported.TagText == "常用" && imported.TagColor == "purple" && imported.Id != work.Id
            && target.GetBoards().Skip(3).SequenceEqual(result.Boards), "新建工作台按序追加，重名自动编号且不拆分表情");
        var apps = target.GetApps(imported.Id);
        check(apps.All(a => a.OpenMode == OpenMode.Inherit) && target.DefaultOpenMode == OpenMode.External,
            "版本 1 文件不携带打开方式，导入后应用跟随本机全局设置");
        check(apps.Select(a => a.Name).SequenceEqual(["月报", "审批", "签到"])
            && apps[0].Id != report.Id && apps[0].Icon == image && apps[0].Url == url, "重建应用标识并保留顺序与图标");
        var keys = target.GetAppHotkeys();
        check(result.SkippedShortcuts == 2 && keys.Count == 2 && keys[existing.Id] == "Ctrl+Alt+B"
            && keys[apps[1].Id] == "Ctrl+Shift+F11" && target.LauncherHotkey == "Alt+Shift+1",
            "跳过本机应用和呼出快捷键冲突，绑定可用组合");
        check(target.Username == "本机" && target.Browser == "chrome" && target.LastBoardId == local.Id
            && target.FindApp(existing.Id) == existing, "保留本机账号、浏览器、当前工作台和本机应用");
        target.SetAppHotkey(apps[1].Id, null);
        var noKeys = target.ImportBoards(preview, false);
        check(noKeys.SkippedShortcuts == 0 && target.GetAppHotkeys().Count == 1, "取消勾选时不导入任何快捷键");

        var before = target.GetBoards();
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(destination, "shiye.db"),
            Pooling = false
        }.ToString()))
        {
            db.Open();
            using var fail = db.CreateCommand();
            fail.CommandText = """
                CREATE TRIGGER fail_import BEFORE INSERT ON apps WHEN NEW.name = '签到'
                BEGIN SELECT RAISE(ABORT, '模拟导入失败'); END;
                """;
            fail.ExecuteNonQuery();
        }
        Reject<InvalidOperationException>(() => target.ImportBoards(preview, true));
        check(target.GetBoards().SequenceEqual(before) && target.GetAppHotkeys().Count == 1,
            "写入中断回滚全部工作台、应用和快捷键");
    }
}
