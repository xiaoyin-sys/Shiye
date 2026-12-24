using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shiye;

static partial class Program
{
    static void CheckWallpaperImages()
    {
        string root = Directory.CreateDirectory(Path.Combine(folder, "wallpaper-images")).FullName;
        string path = Path.Combine(root, "background");
        void Encode(BitmapEncoder encoder, int width, int height, BitmapMetadata? metadata = null)
        {
            // Opaque red on the left, transparent on the right.
            var data = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width / 2; x++)
                {
                    int i = 4 * (y * width + x);
                    data[i + 2] = data[i + 3] = 255;
                }
            var bitmap = BitmapSource.Create(width, height, 144, 144, PixelFormats.Bgra32, null, data, width * 4);
            encoder.Frames.Add(BitmapFrame.Create(bitmap, null, metadata, null));
            using var file = File.Create(path);
            encoder.Save(file);
        }
        static Color Pixel(BitmapSource bitmap, int x, int y)
        {
            var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
            var pixel = new byte[4];
            converted.CopyPixels(new System.Windows.Int32Rect(x, y, 1, 1), pixel, 4, 0);
            return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
        }
        void Reject()
        {
            try { WallpaperImages.Load(path); }
            catch (ArgumentException) { Check(true); return; }
            throw new Exception("Invalid wallpaper accepted.");
        }

        Encode(new PngBitmapEncoder(), 5120, 128);
        Check(WallpaperImages.Decode(File.ReadAllBytes(path)) == null);
        var encoded = WallpaperImages.Load(path);
        File.Delete(path);
        var image = WallpaperImages.Decode(encoded)!;
        Check(image is { IsFrozen: true, PixelWidth: 3840, PixelHeight: 96 });
        Check(Pixel(image, 3800, 40) is { R: > 240, G: > 240, B: > 240 });
        Check(WallpaperImages.Decode(encoded, 320) is { IsFrozen: true, PixelWidth: 320, PixelHeight: 8 });

        var metadata = new BitmapMetadata("jpg");
        metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
        metadata.SetQuery("/app1/ifd/{ushort=270}", "Private test description");
        Encode(new JpegBitmapEncoder(), 80, 40, metadata);
        var rotated = WallpaperImages.Load(path);
        using (var stream = new MemoryStream(rotated))
        {
            var snapshot = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Check(snapshot is { PixelWidth: 40, PixelHeight: 80 });
            Check(Pixel(snapshot, 20, 12) is { R: > 210, G: < 45, B: < 45 });
            var tags = snapshot.Metadata as BitmapMetadata;
            Check(tags?.GetQuery("/app1/ifd/{ushort=270}") == null && tags?.GetQuery("/app1/ifd/{ushort=274}") == null);
        }

        foreach (BitmapEncoder encoder in new BitmapEncoder[] { new BmpBitmapEncoder(), new GifBitmapEncoder() })
        {
            Encode(encoder, 120, 60);
            Check(WallpaperImages.Decode(WallpaperImages.Load(path), 500) is { PixelWidth: 120, PixelHeight: 60 });
        }
        Encode(new PngBitmapEncoder(), 16001, 2);
        Reject();
        File.WriteAllBytes(path, [0, 1, 2, 3]);
        Reject();
        using (var file = File.Create(path)) file.SetLength(20 * 1024 * 1024 + 1);
        Reject();
        File.Delete(path);
        Reject();
        Check(WallpaperImages.Decode([]) == null && WallpaperImages.Decode([0xff, 0xd8, 0]) == null);
        Check(WallpaperImages.Decode(new byte[8 * 1024 * 1024 + 1]) == null);
    }
}
