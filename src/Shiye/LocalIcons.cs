using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shiye.Core;

namespace Shiye;

internal static class LocalIcons
{
    internal static string DroppedFile(IDataObject drop)
    {
        if (drop.GetData(DataFormats.FileDrop, false) is not string[] { Length: 1 } paths ||
            !Path.IsPathFullyQualified(paths[0]) || !File.Exists(paths[0]))
            throw new ArgumentException("请一次拖入一张本地图片。");
        return paths[0];
    }

    internal static string Load(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length > 10 * 1024 * 1024)
                throw new ArgumentException("请选择不超过 10 MB 的图片。");

            // Inspect the frame dimensions before decoding its pixels.
            var decoder = BitmapDecoder.Create(file, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            BitmapFrame frame = decoder switch
            {
                IconBitmapDecoder => decoder.Frames.MaxBy(f => (long)f.PixelWidth * f.PixelHeight)!,
                PngBitmapDecoder or JpegBitmapDecoder or BmpBitmapDecoder or GifBitmapDecoder => decoder.Frames[0],
                _ => throw new ArgumentException("请选择 PNG、JPG、BMP、GIF 或 ICO 图片。")
            };
            int width = frame.PixelWidth, height = frame.PixelHeight;
            if (width <= 0 || height <= 0 || width > 12000 || height > 12000 || (long)width * height > 24_000_000)
                throw new ArgumentException("图片尺寸过大，请选择不超过 2400 万像素、最长边不超过 12000 像素的图片。");

            double scale = Math.Min(1, (double)AppIcon.MaxEdge / Math.Max(width, height));
            int w = Math.Max(1, (int)Math.Round(width * scale));
            int h = Math.Max(1, (int)Math.Round(height * scale));
            BitmapSource image = frame;
            if (scale < 1)
                image = new TransformedBitmap(frame, new ScaleTransform((double)w / width, (double)h / height));

            // Only save a snapshot of the pixels, without the source path or photo metadata.
            var pixels = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            int stride = pixels.PixelWidth * 4;
            var buffer = new byte[stride * pixels.PixelHeight];
            pixels.CopyPixels(buffer, stride, 0);
            var snapshot = BitmapSource.Create(pixels.PixelWidth, pixels.PixelHeight, 96, 96,
                PixelFormats.Bgra32, null, buffer, stride);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(snapshot));
            using var png = new MemoryStream();
            encoder.Save(png);
            if (png.Length > AppIcon.MaxPngBytes)
                throw new ArgumentException("图标过大，请换一张较小的图片。");
            return AppIcon.PngPrefix + Convert.ToBase64String(png.GetBuffer(), 0, (int)png.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ArgumentException("无法读取图片，请确认文件存在且有权限打开。", ex);
        }
        catch (Exception ex) when (IsImageError(ex))
        {
            throw new ArgumentException("图片损坏或格式不支持，请换一张 PNG、JPG、BMP、GIF 或 ICO 图片。", ex);
        }
    }

    internal static Border? TryTile(string key, double size)
    {
        if (!AppIcon.TryDecode(key, out var bytes)) return null;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            var brush = new ImageBrush(decoder.Frames[0]) { Stretch = Stretch.Uniform };
            brush.Freeze();
            var tile = new Border { Background = brush, Width = size, Height = size, CornerRadius = new(size * .272) };
            RenderOptions.SetBitmapScalingMode(tile, BitmapScalingMode.HighQuality);
            return tile;
        }
        catch (Exception ex) when (IsImageError(ex) || ex is ArgumentException or IOException)
        {
            return null;
        }
    }

    static bool IsImageError(Exception ex) => ex is FormatException or NotSupportedException
        or InvalidOperationException or OverflowException or COMException;
}
