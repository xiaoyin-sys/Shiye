using Microsoft.Data.Sqlite;

namespace Shiye.Core;

public record AppShortcutTarget(string AppId, string AppName, string BoardName);

public sealed partial class LocalStore
{
    public string? LauncherHotkey
    {
        get
        {
            // The launcher can show the login window before a user signs in.
            lock (_gate)
            {
                using var cmd = Command("SELECT shortcut FROM hotkeys WHERE app_id IS NULL");
                return cmd.ExecuteScalar() as string;
            }
        }
        set => SaveHotkey(null, value);
    }

    public IReadOnlyList<AppShortcutTarget> GetShortcutTargets() =>
        ReadRows("""
            SELECT a.id, a.name, b.name
            FROM apps a JOIN boards b ON b.id = a.board_id JOIN board_order o ON o.board_id = b.id
            ORDER BY o.position IS NULL, o.position, o.icon_id, a.position, a.rowid
            """, row => new AppShortcutTarget(row.GetString(0), row.GetString(1), row.GetString(2)));

    public IReadOnlyDictionary<string, string> GetAppHotkeys() =>
        ReadRows("SELECT app_id, shortcut FROM hotkeys WHERE app_id IS NOT NULL",
            row => (AppId: row.GetString(0), Shortcut: row.GetString(1)))
            .ToDictionary(pair => pair.AppId, pair => pair.Shortcut);

    public void SetAppHotkey(string appId, string? shortcut)
    {
        if (string.IsNullOrWhiteSpace(appId))
            throw new ArgumentException("请选择要设置快捷键的应用。");
        SaveHotkey(appId, shortcut);
    }

    private void SaveHotkey(string? appId, string? shortcut)
    {
        lock (_gate)
        {
            RequireLogin();
            if (shortcut != null)
                shortcut = Clean(shortcut, "快捷键", 48);

            // A conflicting binding must leave both previous shortcuts untouched.
            using var transaction = _db.BeginTransaction();
            using var clear = Command("DELETE FROM hotkeys WHERE app_id IS $app", ("$app", appId));
            clear.ExecuteNonQuery();
            if (shortcut != null)
            {
                using var insert = Command("INSERT INTO hotkeys(app_id, shortcut) VALUES ($app, $shortcut)",
                    ("$app", appId), ("$shortcut", shortcut));
                try
                {
                    insert.ExecuteNonQuery();
                }
                catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == SQLitePCL.raw.SQLITE_CONSTRAINT_FOREIGNKEY)
                {
                    throw new InvalidOperationException("应用已不存在，请刷新后再试。", ex);
                }
                catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == SQLitePCL.raw.SQLITE_CONSTRAINT_UNIQUE)
                {
                    throw new InvalidOperationException("这个快捷键已分配，请换一个组合。", ex);
                }
            }
            transaction.Commit();
        }
    }
}
