using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Shiye.Core;

public sealed record TransferApp(string Name, string Icon, string Url, string? Shortcut = null);
public sealed record TransferBoard(string Name, IReadOnlyList<TransferApp> Apps, string TagText = "", string TagColor = "red");
public sealed record ImportResult(IReadOnlyList<Board> Boards, int SkippedShortcuts);

public sealed class BoardTransfer
{
    internal BoardTransfer(IReadOnlyList<TransferBoard> boards) => Boards = boards;
    public IReadOnlyList<TransferBoard> Boards { get; }
}

public sealed partial class LocalStore
{
    private sealed record TransferFile(string Format, int Version, IReadOnlyList<TransferBoard> Boards);
    private const int TransferSize = 64 * 1024 * 1024;
    private const int TransferBoardLimit = 500, TransferAppLimit = 5000;
    private static readonly JsonSerializerOptions TransferJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        MaxDepth = 8
    };

    public void ExportBoards(string path, IReadOnlyCollection<string> boardIds)
    {
        BoardTransfer snapshot;
        lock (_gate)
        {
            RequireLogin();
            path = TransferPath(path);
            if (boardIds == null || boardIds.Count is 0 or > TransferBoardLimit)
                throw new ArgumentException($"请选择 1 至 {TransferBoardLimit} 个工作台。");
            var wanted = boardIds.ToHashSet(StringComparer.Ordinal);
            using var transaction = _db.BeginTransaction(deferred: true);
            var boards = new List<TransferBoard>();
            int count = 0;
            long minimumSize = 0;
            foreach (var board in GetBoards().Where(b => wanted.Contains(b.Id)))
            {
                var apps = ReadRows("""
                    SELECT a.name, a.icon, a.url, h.shortcut FROM apps a
                    LEFT JOIN hotkeys h ON h.app_id = a.id
                    WHERE a.board_id = $board ORDER BY a.position, a.rowid
                    """, row =>
                    {
                        if (++count > TransferAppLimit)
                            throw new InvalidDataException($"一次最多导出 {TransferAppLimit} 个应用。");
                        var app = new TransferApp(row.GetString(0), row.GetString(1), row.GetString(2),
                            row.IsDBNull(3) ? null : row.GetString(3));
                        minimumSize += app.Icon.Length + app.Url.Length;
                        CheckTransferSize(minimumSize);
                        return app;
                    }, ("$board", board.Id));
                boards.Add(new TransferBoard(board.Name, apps, board.TagText, board.TagColor));
            }
            if (boards.Count != wanted.Count)
                throw new InvalidOperationException("选中的工作台已不存在，请刷新后重试。");
            transaction.Commit();
            snapshot = ValidateTransfer(boards);
        }

        // Never truncate a previous export if serialization or writing fails.
        var temp = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName() + ".shiye.tmp");
        var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            {
                JsonSerializer.Serialize(stream, new TransferFile("shiye", 1, snapshot.Boards), TransferJson);
                CheckTransferSize(stream.Length);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    public BoardTransfer ReadTransfer(string path)
    {
        lock (_gate) RequireLogin();
        using var file = File.OpenRead(TransferPath(path));
        CheckTransferSize(file.Length);
        var bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        try
        {
            // Bound collection allocations before deserializing untrusted arrays of small values.
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { MaxDepth = TransferJson.MaxDepth });
            int tokens = 0;
            while (reader.Read())
                if (++tokens > 100_000)
                    throw new InvalidDataException("工作台文件内容过多，请分批导入。");
            var data = JsonSerializer.Deserialize<TransferFile>(bytes, TransferJson);
            if (data is not { Format: "shiye", Version: 1 })
                throw new InvalidDataException("无法识别工作台文件格式或版本，请使用兼容的拾页导出文件。");
            return ValidateTransfer(data.Boards);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("工作台文件内容不完整或格式不正确，请重新导出。", ex);
        }
    }

    public ImportResult ImportBoards(BoardTransfer transfer, bool includeShortcuts)
    {
        lock (_gate)
        {
            RequireLogin();
            ArgumentNullException.ThrowIfNull(transfer);
            var snapshot = ValidateTransfer(transfer.Boards);
            using var transaction = _db.BeginTransaction();
            var names = GetBoards().Select(b => b.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var added = new List<Board>();
            int skipped = 0;
            foreach (var source in snapshot.Boards)
            {
                var board = AddBoard(FreeName(source.Name, names), source.TagText, source.TagColor);
                added.Add(board);
                foreach (var app in source.Apps)
                {
                    var entry = AddApp(board.Id, app.Name, app.Icon, app.Url);
                    if (!includeShortcuts || app.Shortcut == null) continue;
                    using var bind = Command("""
                        INSERT INTO hotkeys(app_id, shortcut)
                        SELECT $id, $key WHERE NOT EXISTS (SELECT 1 FROM hotkeys WHERE shortcut = $key)
                        """, ("$id", entry.Id), ("$key", app.Shortcut));
                    if (bind.ExecuteNonQuery() == 0) skipped++;
                }
            }
            transaction.Commit();
            return new ImportResult(added.AsReadOnly(), skipped);
        }
    }

    private static string FreeName(string name, HashSet<string> used)
    {
        if (used.Add(name)) return name;
        for (int i = 2; ; i++)
        {
            var suffix = $"（{i}）";
            int length = Math.Min(24 - suffix.Length, name.Length);
            if (char.IsHighSurrogate(name[length - 1])) length--;
            var candidate = name[..length].TrimEnd() + suffix;
            if (used.Add(candidate)) return candidate;
        }
    }

    private static string TransferPath(string path)
    {
        var full = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(full), ".shiye", StringComparison.OrdinalIgnoreCase)
            || full.AsSpan(Path.GetPathRoot(full)!.Length).Contains(':'))
            throw new ArgumentException("请选择扩展名为 .shiye 的工作台文件。");
        return full;
    }

    private static void CheckTransferSize(long bytes)
    {
        if (bytes > TransferSize)
            throw new InvalidDataException("工作台文件不能超过 64 MiB，请分批导出。");
    }

    private static BoardTransfer ValidateTransfer(IReadOnlyList<TransferBoard> input)
    {
        if (input.Count is 0 or > TransferBoardLimit)
            throw new InvalidDataException($"文件应包含 1 至 {TransferBoardLimit} 个工作台。");
        var boards = new List<TransferBoard>();
        int count = 0;
        try
        {
            foreach (var board in input)
            {
                if (board == null || (count += board.Apps.Count) > TransferAppLimit)
                    throw new InvalidDataException($"工作台数据无效或应用数量超过 {TransferAppLimit} 个。");
                var name = Clean(board.Name, "工作台名称", 24);
                var tag = CheckBoardTag(board.TagText, board.TagColor);
                var apps = new List<TransferApp>();
                foreach (var app in board.Apps)
                {
                    if (app == null) throw new InvalidDataException("应用数据不完整。");
                    var icon = CheckIcon(app.Icon);
                    if (!icon.StartsWith(AppIcon.PngPrefix, StringComparison.Ordinal)
                        && icon.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
                        throw new InvalidDataException("请使用内置图标或嵌入的 PNG 图标。");
                    // Match GlobalHotkeys.FromKey, including reserved combinations.
                    if (app.Shortcut is { } key && (key.Length > 48 || key is "Ctrl+N" or "Ctrl+K" or "Ctrl+F" or "Alt+F4"
                        || !Regex.IsMatch(key, @"\A(?:Ctrl\+(?:Alt\+)?|Alt\+)(?:Shift\+)?(?:[A-Z0-9]|F(?:[1-9]|10|11))\z")))
                        throw new InvalidDataException("文件包含无效或保留的快捷键。");
                    apps.Add(new TransferApp(Clean(app.Name, "应用名称", 40), icon, CheckUrl(app.Url), app.Shortcut));
                }
                boards.Add(new TransferBoard(name, apps.AsReadOnly(), tag.Text, tag.Color));
            }
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException(ex.Message, ex);
        }
        return new BoardTransfer(boards.AsReadOnly());
    }
}
