using Microsoft.Data.Sqlite;
using Shiye.Core;

internal static class TagChecks
{
    internal static void Run(string directory, Action<bool, string> check)
    {
        void Reject<T>(Action action, string message) where T : Exception
        {
            try { action(); }
            catch (T) { check(true, message); return; }
            check(false, message);
        }

        // Simulate a 1.3 database with a custom sort order and non-consecutive icon IDs.
        Directory.CreateDirectory(directory);
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(LocalStore).TypeHandle);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "shiye.db"), Pooling = false
        }.ToString()))
        {
            db.Open();
            using var seed = db.CreateCommand();
            seed.CommandText = """
                CREATE TABLE boards (id TEXT NOT NULL PRIMARY KEY, name TEXT NOT NULL);
                CREATE TABLE board_order (
                    icon_id INTEGER PRIMARY KEY,
                    board_id TEXT NOT NULL UNIQUE REFERENCES boards(id) ON DELETE CASCADE,
                    position INTEGER
                );
                INSERT INTO boards VALUES ('a', '一'), ('b', '二');
                INSERT INTO board_order VALUES (2, 'a', 1), (7, 'b', 0);
                """;
            seed.ExecuteNonQuery();
        }
        var a = new Board("a", "一") { IconIndex = 1 };
        var b = new Board("b", "二") { IconIndex = 6 };
        Board c;
        using (var store = new LocalStore(directory))
        {
            Reject<InvalidOperationException>(() => store.UpdateBoard(a.Id, "一", "测试", "red"), "登录前不能编辑标签");
            store.Register("测试", "TestOnly-123", false);
            check(store.GetBoards().SequenceEqual([b, a]), "旧版工作台升级为空标签，保留顺序和图标");
            c = store.AddBoard(" 三 ", " 重点 ", "purple");
            check(c.Name == "三" && c.TagText == "重点" && c.TagColor == "purple", "创建工作台时保存标签并去除首尾空格");
            store.RenameBoard(c.Id, "项目");
            c = c with { Name = "项目" };
            store.MoveBoard(c.Id, 0);
            check(store.GetBoards().SequenceEqual([c, b, a]), "单独重命名和排序保留标签");

            string limit = new('标', 12);
            foreach (string color in new[] { "red", "orange", "green", "blue", "purple", "pink" })
            {
                store.UpdateBoard(a.Id, " 办公 ", limit, color);
                a = a with { Name = "办公", TagText = limit, TagColor = color };
                check(store.GetBoards().Last() == a, "十二字标签支持颜色 " + color);
            }
            Reject<ArgumentException>(() => store.AddBoard("非法", "标", "gray"), "新增时拒绝未知颜色");
            Reject<ArgumentException>(() => store.UpdateBoard(a.Id, "非法", "标", "gray"), "编辑时拒绝未知颜色");
            Reject<ArgumentException>(() => store.UpdateBoard(a.Id, "非法", limit + "字", "blue"), "拒绝过长标签");
            Reject<ArgumentException>(() => store.UpdateBoard(a.Id, "非法", "一\n二", "red"), "拒绝标签中的控制字符");
            Reject<ArgumentException>(() => store.UpdateBoard(a.Id, " ", "改动", "blue"), "拒绝无效名称");
            Reject<InvalidOperationException>(() => store.UpdateBoard("missing", "非法", "", "red"), "拒绝修改不存在的工作台");
            check(store.GetBoards().SequenceEqual([c, b, a]), "校验失败时不改动名称和标签");
            store.UpdateBoard(c.Id, c.Name, " \t ", "blue");
            c = c with { TagText = "", TagColor = "red" };
            check(store.GetBoards().First() == c, "空白标签会清空并重置颜色");
        }
        using (var store = new LocalStore(directory))
        {
            check(store.Login("测试", "TestOnly-123", false) && store.GetBoards().SequenceEqual([c, b, a]),
                "重启后保留标签、颜色、清空状态、顺序和图标");
        }
    }
}
