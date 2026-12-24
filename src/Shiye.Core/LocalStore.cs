using Microsoft.Data.Sqlite;

namespace Shiye.Core;

public record Board(string Id, string Name)
{
    public long IconIndex { get; init; }
    public string TagText { get; init; } = "";
    public string TagColor { get; init; } = "red";
}
public enum OpenMode { Inherit, Internal, External }

public record AppEntry(string Id, string BoardId, string Name, string Icon, string Url)
{
    public OpenMode OpenMode { get; init; } = OpenMode.Inherit;
}

public sealed partial class LocalStore : IDisposable
{
    private readonly SqliteConnection _db;
    private readonly Lock _gate = new();
    private bool _authenticated;

    public string DataDirectory { get; }

    static LocalStore() => SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());

    public LocalStore(string directory)
    {
        DataDirectory = Path.TrimEndingDirectorySeparator(Directory.CreateDirectory(directory).FullName);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(DataDirectory, "shiye.db"),
            ForeignKeys = true,
            Pooling = false
        }.ToString());

        try
        {
            _db.Open();
            using var transaction = _db.BeginTransaction();
            using var schema = Command($"""
                PRAGMA secure_delete = ON;
                CREATE TABLE IF NOT EXISTS boards (
                    id TEXT NOT NULL PRIMARY KEY,
                    name TEXT NOT NULL,
                    tag_text TEXT NOT NULL DEFAULT '',
                    tag_color TEXT NOT NULL DEFAULT 'red'
                );
                CREATE TABLE IF NOT EXISTS board_order (
                    icon_id INTEGER PRIMARY KEY,
                    board_id TEXT NOT NULL UNIQUE REFERENCES boards(id) ON DELETE CASCADE,
                    position INTEGER
                );
                CREATE TRIGGER IF NOT EXISTS append_board AFTER INSERT ON boards
                BEGIN
                    INSERT INTO board_order(board_id) VALUES (NEW.id);
                END;
                -- Enqueue the ID in the same statement that deletes the board. Never store a path.
                CREATE TABLE IF NOT EXISTS pending_profile_deletions (
                    board_id TEXT NOT NULL PRIMARY KEY COLLATE NOCASE
                        CHECK (length(board_id) = 32 AND instr(board_id, char(0)) = 0
                            AND board_id NOT GLOB '*[^0-9a-fA-F]*')
                );
                CREATE TRIGGER IF NOT EXISTS queue_deleted_profile AFTER DELETE ON boards
                BEGIN
                    INSERT OR IGNORE INTO pending_profile_deletions(board_id) VALUES (OLD.id);
                END;
                -- Preserve the original sidebar icon sequence even when deleted boards left rowid gaps.
                INSERT INTO board_order(board_id)
                    SELECT id FROM boards WHERE NOT EXISTS (
                        SELECT 1 FROM board_order WHERE board_id = boards.id
                    ) ORDER BY rowid;
                CREATE TABLE IF NOT EXISTS apps (
                    id TEXT NOT NULL PRIMARY KEY,
                    board_id TEXT NOT NULL REFERENCES boards(id) ON DELETE CASCADE,
                    name TEXT NOT NULL,
                    icon TEXT NOT NULL,
                    url TEXT NOT NULL,
                    open_mode {AppModeColumn}
                );
                CREATE INDEX IF NOT EXISTS apps_by_board ON apps(board_id);
                CREATE TABLE IF NOT EXISTS hotkeys (
                    app_id TEXT REFERENCES apps(id) ON DELETE CASCADE,
                    shortcut TEXT NOT NULL COLLATE NOCASE UNIQUE CHECK (length(trim(shortcut)) BETWEEN 1 AND 48)
                );
                -- NULL represents the launcher. Give it one slot like every other target.
                CREATE UNIQUE INDEX IF NOT EXISTS hotkey_targets ON hotkeys(COALESCE(app_id, ''));
                CREATE TABLE IF NOT EXISTS account (
                    id INTEGER PRIMARY KEY CHECK (id = 1),
                    username TEXT NOT NULL,
                    salt BLOB NOT NULL,
                    rounds INTEGER NOT NULL,
                    password_hash BLOB NOT NULL,
                    session_blob BLOB,
                    session_hash BLOB,
                    browser TEXT NOT NULL DEFAULT 'chrome' CHECK (browser IN ('chrome', 'edge')),
                    last_board_id TEXT REFERENCES boards(id) ON DELETE SET NULL,
                    default_open_mode {DefaultModeColumn}
                );
                -- Keep the shared, local-only wallpaper out of routine account and transfer queries.
                CREATE TABLE IF NOT EXISTS wallpaper (
                    account_id INTEGER PRIMARY KEY CHECK (account_id = 1) REFERENCES account(id) ON DELETE CASCADE,
                    preset TEXT NOT NULL,
                    fade INTEGER NOT NULL CHECK (fade BETWEEN 0 AND 80),
                    image BLOB CHECK (length(image) <= {Wallpaper.MaxImageBytes}),
                    CHECK ((preset = 'custom') = (image IS NOT NULL))
                );
                """);
            schema.ExecuteNonQuery();
            EnsureColumn("boards", "tag_text", "TEXT NOT NULL DEFAULT ''");
            EnsureColumn("boards", "tag_color", "TEXT NOT NULL DEFAULT 'red'");
            EnsureColumn("apps", "open_mode", AppModeColumn);
            EnsureColumn("account", "default_open_mode", DefaultModeColumn);
            transaction.Commit();
        }
        catch
        {
            _db.Dispose();
            throw;
        }
    }

    private const string AppModeColumn =
        "TEXT NOT NULL DEFAULT 'inherit' CHECK (open_mode IN ('inherit', 'internal', 'external'))";
    private const string DefaultModeColumn =
        "TEXT NOT NULL DEFAULT 'internal' CHECK (default_open_mode IN ('internal', 'external'))";

    // Called only with schema constants. Keep all upgrades in the opening transaction.
    private void EnsureColumn(string table, string column, string definition)
    {
        using (var info = Command($"PRAGMA table_info({table})"))
        using (var rows = info.ExecuteReader())
            while (rows.Read())
                if (rows.GetString(1).Equals(column, StringComparison.OrdinalIgnoreCase)) return;

        using var add = Command($"ALTER TABLE {table} ADD COLUMN {column} {definition}");
        add.ExecuteNonQuery();
    }

    private static string CheckBrowser(string browser) =>
        browser is "chrome" or "edge" ? browser : throw new ArgumentException("请选择 Chrome 或 Edge 浏览器。");

    public string Browser
    {
        get => ReadSetting("SELECT browser FROM account") ?? "chrome";
        set => Change("UPDATE account SET browser = $browser", ("$browser", CheckBrowser(value)));
    }

    public OpenMode DefaultOpenMode
    {
        get => ReadMode(ReadSetting("SELECT default_open_mode FROM account"));
        set => Change("UPDATE account SET default_open_mode = $mode", ("$mode", ModeValue(value, allowInherit: false)));
    }

    public void SetOpenSettings(OpenMode mode, string browser) =>
        Change("UPDATE account SET default_open_mode = $mode, browser = $browser",
            ("$mode", ModeValue(mode, allowInherit: false)), ("$browser", CheckBrowser(browser)));

    private static string ModeValue(OpenMode mode, bool allowInherit = true) => mode switch
    {
        OpenMode.Inherit when allowInherit => "inherit",
        OpenMode.Internal => "internal",
        OpenMode.External => "external",
        _ => throw new ArgumentException("请选择有效的打开方式。")
    };

    private static OpenMode ReadMode(string? mode) => mode switch
    {
        "inherit" => OpenMode.Inherit,
        "internal" => OpenMode.Internal,
        "external" => OpenMode.External,
        _ => throw new InvalidDataException("打开方式数据无效，请重新设置。")
    };

    public string? LastBoardId
    {
        get => ReadSetting("SELECT last_board_id FROM account");
        set => Change("UPDATE account SET last_board_id = $id", ("$id", value));
    }

    public IReadOnlyList<Board> GetBoards() =>
        ReadRows("""
            SELECT id, name, icon_id - 1, tag_text, tag_color FROM boards JOIN board_order ON board_id = id
            ORDER BY position IS NULL, position, icon_id
            """, row => new Board(row.GetString(0), row.GetString(1))
            {
                IconIndex = row.GetInt64(2), TagText = row.GetString(3), TagColor = row.GetString(4)
            });

    internal static (string Text, string Color) CheckBoardTag(string? text, string? color)
    {
        if (string.IsNullOrWhiteSpace(text)) return ("", "red");
        if (color is not ("red" or "orange" or "green" or "blue" or "purple" or "pink"))
            throw new ArgumentException("请选择有效的工作台标签颜色。");
        return (Clean(text, "工作台标签", 12), color);
    }

    public Board AddBoard(string name, string tagText = "", string tagColor = "red")
    {
        var tag = CheckBoardTag(tagText, tagColor);
        var board = new Board(Guid.NewGuid().ToString("N"), Clean(name, "工作台名称", 24))
        {
            TagText = tag.Text, TagColor = tag.Color
        };
        return ReadRows("""
            INSERT INTO boards(id, name, tag_text, tag_color) VALUES ($id, $name, $text, $color);
            SELECT icon_id - 1 FROM board_order WHERE board_id = $id
            """, row => board with { IconIndex = row.GetInt64(0) },
            ("$id", board.Id), ("$name", board.Name), ("$text", tag.Text), ("$color", tag.Color)).Single();
    }

    public void MoveBoard(string id, int newIndex)
    {
        lock (_gate)
        {
            RequireLogin();
            using var transaction = _db.BeginTransaction();
            var boards = GetBoards().ToList();
            var oldIndex = boards.FindIndex(b => b.Id == id);
            if (oldIndex < 0)
                throw new InvalidOperationException("工作台已不存在，请刷新后再试。");
            if (newIndex < 0 || newIndex >= boards.Count)
                throw new ArgumentOutOfRangeException(nameof(newIndex), "目标位置超出工作台范围。");
            if (oldIndex == newIndex)
                return;

            var moved = boards[oldIndex];
            boards.RemoveAt(oldIndex);
            boards.Insert(newIndex, moved);
            using var update = Command("UPDATE board_order SET position = $position WHERE board_id = $id");
            var position = update.Parameters.Add("$position", SqliteType.Integer);
            var boardId = update.Parameters.Add("$id", SqliteType.Text);
            for (var i = 0; i < boards.Count; i++)
            {
                position.Value = i;
                boardId.Value = boards[i].Id;
                update.ExecuteNonQuery();
            }
            transaction.Commit();
        }
    }

    public void RenameBoard(string id, string name) =>
        Change("UPDATE boards SET name = $name WHERE id = $id",
            ("$name", Clean(name, "工作台名称", 24)), ("$id", id));

    public void UpdateBoard(string id, string name, string tagText, string tagColor)
    {
        var tag = CheckBoardTag(tagText, tagColor);
        Change("UPDATE boards SET name = $name, tag_text = $text, tag_color = $color WHERE id = $id",
            ("$name", Clean(name, "工作台名称", 24)), ("$text", tag.Text), ("$color", tag.Color), ("$id", id));
    }

    public void DeleteBoard(string id) =>
        Change("DELETE FROM boards WHERE id = $id", ("$id", id));

    // Startup cleanup may run before login. Only hand out fixed-format IDs of deleted boards.
    public IReadOnlyList<string> PendingProfileDeletions()
    {
        lock (_gate)
        {
            using var cmd = Command("""
                SELECT board_id FROM pending_profile_deletions
                WHERE NOT EXISTS (SELECT 1 FROM boards WHERE board_id = boards.id COLLATE NOCASE)
                ORDER BY rowid
                """);
            using var rows = cmd.ExecuteReader();
            var result = new List<string>();
            while (rows.Read())
                if (rows[0] is string id && IsProfileId(id)) result.Add(id);
            return result;
        }
    }

    public void MarkProfileDeleted(string boardId)
    {
        if (!IsProfileId(boardId))
            throw new ArgumentException("工作台标识无效。");
        lock (_gate)
        {
            using var cmd = Command("DELETE FROM pending_profile_deletions WHERE board_id = $id", ("$id", boardId));
            cmd.ExecuteNonQuery();
        }
    }

    private static bool IsProfileId(string? id) => id is { Length: 32 } && id.All(char.IsAsciiHexDigit);

    public int CountApps(string boardId)
    {
        lock (_gate)
        {
            RequireLogin();
            using var cmd = Command("SELECT COUNT(*) FROM apps WHERE board_id = $id", ("$id", boardId));
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
    }

    public IReadOnlyList<AppEntry> GetApps(string boardId) =>
        ReadRows("SELECT id, board_id, name, icon, url, open_mode FROM apps WHERE board_id = $board ORDER BY rowid",
            ReadApp, ("$board", boardId));

    public AppEntry? FindApp(string appId) => GetApp(appId);

    public AppEntry? GetApp(string id) =>
        ReadRows("SELECT id, board_id, name, icon, url, open_mode FROM apps WHERE id = $id",
            ReadApp, ("$id", id)).SingleOrDefault();

    private static AppEntry ReadApp(SqliteDataReader row) =>
        new(row.GetString(0), row.GetString(1), row.GetString(2), row.GetString(3), row.GetString(4))
        {
            OpenMode = ReadMode(row.GetString(5))
        };

    public AppEntry AddApp(string boardId, string name, string icon, string url) =>
        AddApp(boardId, name, icon, url, OpenMode.Inherit);

    public AppEntry AddApp(string boardId, string name, string icon, string url, OpenMode mode)
    {
        var app = new AppEntry(Guid.NewGuid().ToString("N"), boardId, Clean(name, "应用名称", 40),
            CheckIcon(icon), CheckUrl(url)) { OpenMode = mode };
        Change("""
            INSERT INTO apps(id, board_id, name, icon, url, open_mode)
            VALUES ($id, $board, $name, $icon, $url, $mode)
            """, ("$id", app.Id), ("$board", app.BoardId), ("$name", app.Name), ("$icon", app.Icon),
            ("$url", app.Url), ("$mode", ModeValue(mode)));
        return app;
    }

    public void SetAppOpenMode(string appId, OpenMode mode) =>
        Change("UPDATE apps SET open_mode = $mode WHERE id = $id", ("$mode", ModeValue(mode)), ("$id", appId));

    public void UpdateApp(string id, string name, string icon, string url) =>
        SaveApp(id, null, name, icon, url);

    public void UpdateApp(string id, string name, string icon, string url, OpenMode mode) =>
        SaveApp(id, null, name, icon, url, mode);

    public void UpdateApp(string id, string boardId, string name, string icon, string url) =>
        SaveApp(id, CheckBoardId(boardId), name, icon, url);

    public void UpdateApp(string id, string boardId, string name, string icon, string url, OpenMode mode) =>
        SaveApp(id, CheckBoardId(boardId), name, icon, url, mode);

    private static string CheckBoardId(string boardId) =>
        string.IsNullOrWhiteSpace(boardId) ? throw new ArgumentException("请选择应用所属的工作台。") : boardId;

    public void SaveApp(string id, string? boardId, string name, string icon, string url) =>
        WriteApp(id, boardId, name, icon, url, null);

    public void SaveApp(string id, string? boardId, string name, string icon, string url, OpenMode mode) =>
        WriteApp(id, boardId, name, icon, url, ModeValue(mode));

    // A single update preserves the app ID and lets SQLite reject a deleted destination atomically.
    private void WriteApp(string id, string? boardId, string name, string icon, string url, string? mode) =>
        Change("""
            UPDATE apps SET board_id = COALESCE($board, board_id), name = $name, icon = $icon, url = $url,
                            open_mode = COALESCE($mode, open_mode)
            WHERE id = $id
            """, ("$board", boardId), ("$name", Clean(name, "应用名称", 40)), ("$icon", CheckIcon(icon)),
            ("$url", CheckUrl(url)), ("$mode", mode), ("$id", id));

    public void DeleteApp(string id) =>
        Change("DELETE FROM apps WHERE id = $id", ("$id", id));

    private static string Clean(string? value, string field, int limit)
    {
        value = value?.Trim();
        if (string.IsNullOrEmpty(value) || value.Length > limit || value.Any(char.IsControl))
            throw new ArgumentException($"{field}请填写 1 至 {limit} 个字符，不能包含控制字符。");
        return value;
    }

    private static string CheckIcon(string? value)
    {
        value = value?.Trim();
        if (value == null || !value.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return Clean(value, "图标", 32);
        if (!AppIcon.TryDecode(value, out _))
            throw new ArgumentException("本地图标无效，请重新选择图片。");
        return value;
    }

    private static string CheckUrl(string? value)
    {
        value = value?.Trim();
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("https" or "http") || uri.Host.Length == 0
            || value.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '\\' or '"')
            || !value.StartsWith(uri.Scheme + "://", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("请输入完整的 http:// 或 https:// 链接，不能含有空格。");

        // Uri.UserInfo 不能区分空的用户信息（http://@host）与无用户信息。
        var authority = value.AsSpan(uri.Scheme.Length + 3);
        var end = authority.IndexOfAny('/', '?', '#');
        if (authority[..(end < 0 ? authority.Length : end)].Contains('@'))
            throw new ArgumentException("链接中不能包含账号或密码。");
        return value;
    }

    private SqliteCommand Command(string sql, params (string Name, object? Value)[] parameters)
    {
        var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    private void RequireLogin()
    {
        if (!_authenticated)
            throw new InvalidOperationException("请先登录工作台。");
    }

    private string? ReadSetting(string sql)
    {
        lock (_gate)
        {
            RequireLogin();
            using var cmd = Command(sql);
            return cmd.ExecuteScalar() as string;
        }
    }

    private IReadOnlyList<T> ReadRows<T>(string sql, Func<SqliteDataReader, T> map,
        params (string Name, object? Value)[] parameters)
    {
        lock (_gate)
        {
            RequireLogin();
            using var cmd = Command(sql, parameters);
            using var rows = cmd.ExecuteReader();
            var result = new List<T>();
            while (rows.Read())
                result.Add(map(rows));
            return result;
        }
    }

    private void Change(string sql, params (string Name, object? Value)[] parameters)
    {
        lock (_gate)
        {
            RequireLogin();
            using var cmd = Command(sql, parameters);
            try
            {
                if (cmd.ExecuteNonQuery() == 0)
                    throw new InvalidOperationException("工作台或应用已不存在，请刷新后再试。");
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                throw new InvalidOperationException("无法保存，请确认所选工作台仍然存在。", ex);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _authenticated = false;
            _db.Dispose();
        }
    }
}
