using System.Buffers.Binary;
using System.Buffers.Text;

namespace Shiye.Core;

public static class AppIcon
{
    public const string PngPrefix = "data:image/png;base64,";
    public const int MaxPngBytes = 327680;
    public const int MaxEdge = 192;

    // Only accept bounded PNG thumbnails. The image decoder checks the pixel data when rendering.
    public static bool TryDecode(string? value, out byte[] bytes)
    {
        bytes = [];
        if (value == null || !value.StartsWith(PngPrefix, StringComparison.Ordinal))
            return false;
        var encoded = value.AsSpan(PngPrefix.Length);
        if (encoded.Length > (MaxPngBytes + 2) / 3 * 4 || encoded.ContainsAny(" \r\n\t")
            || !Base64.IsValid(encoded, out var size) || size is < 58 or > MaxPngBytes)
            return false;

        var png = new byte[size];
        if (!Convert.TryFromBase64Chars(encoded, png, out _) || !IsThumbnail(png))
            return false;
        bytes = png;
        return true;
    }

    private static bool IsThumbnail(ReadOnlySpan<byte> png)
    {
        ReadOnlySpan<byte> header = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82];
        ReadOnlySpan<byte> end = [0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130];
        if (!png.StartsWith(header) || !png.EndsWith(end)
            || BinaryPrimitives.ReadUInt32BigEndian(png[16..]) is 0 or > MaxEdge
            || BinaryPrimitives.ReadUInt32BigEndian(png[20..]) is 0 or > MaxEdge)
            return false;

        // Walk complete chunks between IHDR and IEND, including ancillary metadata.
        var chunks = png[33..^end.Length];
        var hasPixels = false;
        while (chunks.Length >= 12)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(chunks);
            if (length > chunks.Length - 12)
                return false;
            if (length > 0 && chunks[4..8].SequenceEqual("IDAT"u8))
                hasPixels = true;
            chunks = chunks[(12 + (int)length)..];
        }
        return hasPixels && chunks.IsEmpty;
    }
}
