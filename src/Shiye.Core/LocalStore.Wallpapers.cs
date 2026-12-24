namespace Shiye.Core;

public sealed record Wallpaper(string Key, byte[]? Image = null, int Fade = 12)
{
    public const int MaxImageBytes = 8 * 1024 * 1024;

    // The desktop image loader normalizes the pixels and validates the decoded size.
    internal bool IsValid => Fade is >= 0 and <= 80 && Key switch
    {
        "plain" or "mist" or "meadow" or "dusk" or "iris" or "dawn" => Image == null,
        "custom" => Image is { Length: <= MaxImageBytes } and [0xff, 0xd8, 0xff, .., 0xff, 0xd9],
        _ => false
    };
}

public sealed partial class LocalStore
{
    public Wallpaper GetWallpaper()
    {
        var saved = ReadRows("""
            SELECT preset, fade, image FROM wallpaper WHERE account_id = 1
            """, row => new Wallpaper(row.GetString(0), row.IsDBNull(2) ? null : (byte[])row[2], row.GetInt32(1)))
            .SingleOrDefault();
        return saved is { IsValid: true } ? saved : new Wallpaper("plain");
    }

    public void SetWallpaper(Wallpaper wallpaper)
    {
        if (wallpaper is not { IsValid: true })
            throw new ArgumentException("背景或透明度设置无效，请重新选择。");

        Change("""
            INSERT OR REPLACE INTO wallpaper(account_id, preset, fade, image) VALUES (1, $key, $fade, $image)
            """, ("$key", wallpaper.Key), ("$fade", wallpaper.Fade), ("$image", wallpaper.Image));
    }
}
