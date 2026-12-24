using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shiye;
using Shiye.Browser;
using Shiye.Core;

static partial class Program
{
    static void CheckWallpaperUi()
    {
        win.Close(); Flush();
        string directory = Path.Combine(folder, "wallpaper-ui");
        string? path = null;
        Board office, project;
        using (var seed = new LocalStore(directory))
        {
            seed.Register("小林", "TestOnly-123", true);
            office = seed.AddBoard("日常办公");
            project = seed.AddBoard("研发协作");
            seed.LastBoardId = office.Id;
            foreach (var (name, icon, host) in new[]
            {
                ("办公门户", "briefcase", "oa"), ("团队知识库", "doc", "wiki"), ("会议日历", "calendar", "calendar"),
                ("数据看板", "chart", "data"), ("费用报销", "money", "finance"), ("企业邮箱", "mail", "mail")
            }) seed.AddApp(office.Id, name, icon, $"https://{host}.example.com");
            seed.AddApp(project.Id, "代码仓库", "code", "https://git.example.com");
        }

        void Start()
        {
            store = new LocalStore(directory);
            win = new MainWindow(store, new BrowserService(), preview: true)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false,
                Left = -5000, Top = -4000, Width = 1120, Height = 735, PickWallpaper = () => path
            };
            win.Show(); Flush();
        }
        static bool Selected(string name) => Find<Button>(name) is { } button &&
            AutomationProperties.GetItemStatus(button) == "已选择";
        static void InWindow(string name)
        {
            var button = Find<Button>(name) ?? throw new Exception("Missing wallpaper control: " + name);
            var p = button.TranslatePoint(new Point(), win);
            Check(button.ActualWidth > 0 && button.ActualHeight > 0 && p.X >= 0 && p.Y >= 0 &&
                p.X + button.ActualWidth <= win.ActualWidth && p.Y + button.ActualHeight <= win.ActualHeight);
        }
        static void WaitForSave() => Wait(() => Find<Button>("保存背景") != null, 10_000);
        static void WaitForNotice() => Wait(() => !((FrameworkElement)win.FindName("Notice")).IsVisible, 5500);
        static byte[] BackgroundPatch()
        {
            // Check an uncovered piece of the home screen below the last card.
            Flush();
            var surface = (FrameworkElement)win.FindName("Shell");
            var bitmap = new RenderTargetBitmap((int)surface.ActualWidth, (int)surface.ActualHeight,
                96, 96, PixelFormats.Pbgra32);
            bitmap.Render(surface);
            var pixels = new byte[32 * 16 * 4];
            bitmap.CopyPixels(new Int32Rect(bitmap.PixelWidth - 144, bitmap.PixelHeight - 90, 32, 16), pixels, 128, 0);
            return pixels;
        }

        Start();
        var plain = BackgroundPatch();
        Check(store.GetWallpaper().Key == "plain");
        InWindow("背景设置");
        Click("背景设置");
        Check(Selected("默认纯色"));
        foreach (var name in new[] { "雾山行舟", "落日灯塔", "鸢尾流光", "晨曦微光", "夏日草地" })
        {
            Click(name);
            Check(Selected(name) && store.GetWallpaper().Key == "plain");
        }
        var fade = Find<Slider>("背景淡化")!;
        Check(fade.Minimum == 0 && fade.Maximum == 80);
        fade.Value = 16; Flush();
        InWindow("选择本地图片"); InWindow("保存背景");
        Snap("background-settings");
        win.Width = win.MinWidth; win.Height = win.MinHeight; Flush();
        InWindow("保存背景"); InWindow("取消");
        Snap("background-compact");
        Click("取消");
        InWindow("背景设置");
        win.Width = 1120; win.Height = 735; Flush();
        Check(store.GetWallpaper().Key == "plain" && BackgroundPatch().SequenceEqual(plain));

        Set("搜索应用", "费用");
        Click("背景设置"); Click("夏日草地");
        Find<Slider>("背景淡化")!.Value = 16;
        Click("保存背景");
        Check(store.GetWallpaper() is { Key: "meadow", Fade: 16, Image: null });
        Check(Find<TextBox>("搜索应用")?.Text == "费用" && Find<Button>("打开 办公门户") == null);
        Click("清空搜索"); WaitForNotice();
        var meadow = BackgroundPatch();
        Check(!meadow.SequenceEqual(plain));
        Snap("background-home");
        Click(project.Name);
        Check(store.LastBoardId == project.Id && BackgroundPatch().SequenceEqual(meadow));
        Click("背景设置");
        Check(Selected("夏日草地") && Find<Slider>("背景淡化")!.Value == 16);
        Click("落日灯塔"); Click("保存背景");
        Click(office.Name); WaitForNotice();
        Check(store.GetWallpaper().Key == "dusk" && !BackgroundPatch().SequenceEqual(meadow));
        Snap("background-dusk");

        Click("背景设置");
        const string pick = "选择本地图片";
        Click(pick); // Cancel the system picker.
        Check(Selected("落日灯塔"));
        path = Path.Combine(directory, "local.png");
        File.WriteAllText(path, "invalid");
        Click(pick); WaitForSave();
        Check(Selected("落日灯塔") && All<TextBlock>().Any(t => t.Text.Contains("图片损坏")));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "extension", "icons", "128.png"), path, true);
        Click(pick); WaitForSave();
        Check(Selected(pick) && store.GetWallpaper().Key == "dusk");
        Click("取消");
        Check(store.GetWallpaper().Key == "dusk");
        Click("背景设置"); Click(pick); WaitForSave();
        File.Delete(path);
        Click("保存背景");
        var saved = store.GetWallpaper();
        Check(saved.Key == "custom" && WallpaperImages.Decode(saved.Image!) is { PixelWidth: 128 });
        var custom = BackgroundPatch();
        win.Close(); Flush(); Start();
        Check(store.GetWallpaper().Image!.SequenceEqual(saved.Image!) && BackgroundPatch().SequenceEqual(custom));
        Click("背景设置");
        Check(Selected(pick));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "extension", "icons", "48.png"), path);
        Click(pick); WaitForSave();
        File.Delete(path);
        Click("保存背景");
        Check(WallpaperImages.Decode(store.GetWallpaper().Image!) is { PixelWidth: 48 });
        Click("背景设置"); Click("默认纯色"); Click("保存背景");
        Check(store.GetWallpaper() is { Key: "plain", Image: null } && BackgroundPatch().SequenceEqual(plain));
    }
}
