using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shiye.Core;

namespace Shiye;

internal static class WallpaperImages
{
    const int MaxEdge = 3840;

    internal static byte[] Load(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length > 20 * 1024 * 1024)
                throw new ArgumentException("请选择不超过 20 MB 的背景图片。");

            // Check the header before decoding pixels. Use only the first frame of a GIF.
            var decoder = BitmapDecoder.Create(file, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            if (decoder is not (PngBitmapDecoder or JpegBitmapDecoder or BmpBitmapDecoder or GifBitmapDecoder))
                throw new ArgumentException("请选择 JPG、PNG、BMP 或 GIF 图片。");
            var frame = decoder.Frames[0];
            int w = frame.PixelWidth, h = frame.PixelHeight;
            if (w is < 1 or > 16000 || h is < 1 or > 16000 || (long)w * h > 50_000_000)
                throw new ArgumentException("请选择不超过 5000 万像素、最长边不超过 16000 像素的图片。");

            var scale = Math.Min(1, (double)MaxEdge / Math.Max(w, h));
            BitmapSource image = frame;
            if (scale < 1)
            {
                var x = Math.Max(1, Math.Round(w * scale)) / w;
                var y = Math.Max(1, Math.Round(h * scale)) / h;
                image = new TransformedBitmap(image, new ScaleTransform(x, y));
            }
            if (decoder is JpegBitmapDecoder && Orientation(frame) is { } transform)
                image = new TransformedBitmap(image, transform);

            // Recreate the image from pixels so no EXIF, GPS, embedded thumbnails or path survive.
            var pixels = new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
            int stride = pixels.PixelWidth * 4;
            var buffer = new byte[stride * pixels.PixelHeight];
            pixels.CopyPixels(buffer, stride, 0);
            for (int i = 0; i < buffer.Length; i += 4)
            {
                // Composite premultiplied transparency over white before converting to JPEG.
                int white = 255 - buffer[i + 3];
                if (white == 0) continue;
                for (int c = i; c < i + 3; c++) buffer[c] = (byte)Math.Min(255, buffer[c] + white);
            }
            var snapshot = BitmapSource.Create(pixels.PixelWidth, pixels.PixelHeight, 96, 96,
                PixelFormats.Bgr32, null, buffer, stride);
            var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
            encoder.Frames.Add(BitmapFrame.Create(snapshot));
            using var encoded = new MemoryStream();
            encoder.Save(encoded);
            if (encoded.Length > Wallpaper.MaxImageBytes)
                throw new ArgumentException("处理后的图片超过 8 MB，请换一张较小的图片。");
            return encoded.ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ArgumentException("无法读取背景图片，请确认文件存在且有权限打开。", ex);
        }
        catch (Exception ex) when (ImageError(ex))
        {
            throw new ArgumentException("图片损坏或格式不支持，请换一张 JPG、PNG、BMP 或 GIF 图片。", ex);
        }
    }

    // Some cameras store the orientation of the sensor and leave rotation to the viewer.
    static Transform? Orientation(BitmapFrame frame)
    {
        try
        {
            var metadata = frame.Metadata as BitmapMetadata;
            return metadata?.GetQuery("/app1/ifd/{ushort=274}") is ushort value ? value switch
            {
                2 => new ScaleTransform(-1, 1),
                3 => new RotateTransform(180),
                4 => new ScaleTransform(1, -1),
                5 => new MatrixTransform(0, 1, 1, 0, 0, 0),
                6 => new RotateTransform(90),
                7 => new MatrixTransform(0, -1, -1, 0, 0, 0),
                8 => new RotateTransform(270),
                _ => null
            } : null;
        }
        catch (Exception ex) when (ImageError(ex) || ex is ArgumentException or IOException) { return null; }
    }

    internal static BitmapSource? Decode(byte[] bytes, int maxWidth = 0)
    {
        if (bytes is not { Length: >= 16 and <= Wallpaper.MaxImageBytes } || maxWidth < 0) return null;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            if (decoder is not (JpegBitmapDecoder or PngBitmapDecoder)) return null;
            var frame = decoder.Frames[0];
            if (frame.PixelWidth is < 1 or > MaxEdge || frame.PixelHeight is < 1 or > MaxEdge) return null;
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (maxWidth > 0 && maxWidth < frame.PixelWidth) image.DecodePixelWidth = maxWidth;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ImageError(ex) || ex is ArgumentException or IOException) { return null; }
    }

    static bool ImageError(Exception ex) => ex is FormatException or NotSupportedException
        or InvalidOperationException or OverflowException or COMException;
}
