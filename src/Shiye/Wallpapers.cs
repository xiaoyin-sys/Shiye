using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Shiye.Core;
using static Shiye.Ui;

namespace Shiye;

public partial class MainWindow
{
    static readonly (string Key, string Name)[] presets =
    [
        ("plain", "默认纯色"), ("mist", "雾山行舟"), ("meadow", "夏日草地"),
        ("dusk", "落日灯塔"), ("iris", "鸢尾流光"), ("dawn", "晨曦微光")
    ];

    internal Func<string?>? PickWallpaper { get; init; }
    Wallpaper? wallpaper;
    Brush? wallpaperBrush;
    Wallpaper CurrentWallpaper => wallpaper ??= store.GetWallpaper();
    bool HasWallpaper => CurrentWallpaper.Key != "plain";

    static Brush? Picture(string key, byte[]? bytes = null, int width = 0)
    {
        static Color Hex(string color) => (Color)ColorConverter.ConvertFromString(color);
        if (key == "plain") return Paint(Paper);
        if (key is "iris" or "dawn")
        {
            string[] colors = key == "iris"
                ? ["#D4EFFF", "#E1E5FF", "#C2B4FB", "#FFDBF0"]
                : ["#FFE9CB", "#FFE0CB", "#FFB6A2", "#FFDAAA"];
            var gradient = new LinearGradientBrush { StartPoint = new(.06, .03), EndPoint = new(.95, .98) };
            for (int i = 0; i < colors.Length; i++)
                gradient.GradientStops.Add(new(Hex(colors[i]), i / (colors.Length - 1d)));
            gradient.Freeze();
            return gradient;
        }

        BitmapSource? image;
        if (key == "custom")
            image = bytes == null ? null : WallpaperImages.Decode(bytes, width);
        else if (key is "mist" or "meadow" or "dusk")
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri($"pack://application:,,,/Shiye;component/Assets/Wallpapers/{key}.jpg");
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = width;
            bitmap.EndInit();
            bitmap.Freeze();
            image = bitmap;
        }
        else return null;
        if (image == null) return null;
        var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        // The panoramas in the picker are wider than the dashboard. Keep their horizon in view.
        if (width > 0 && key != "custom") brush.Viewbox = new Rect(0, .20, 1, .8);
        brush.Freeze();
        return brush;
    }

    FrameworkElement WithWallpaper(FrameworkElement panel)
    {
        if (!HasWallpaper) return panel;
        var current = CurrentWallpaper;
        wallpaperBrush ??= Picture(current.Key, current.Image) ?? Paint(Paper);
        var layer = new Grid { Background = wallpaperBrush };
        RenderOptions.SetBitmapScalingMode(layer, BitmapScalingMode.HighQuality);
        new Border { Background = Brushes.White, Opacity = current.Fade / 100d }.Place(layer);
        // Keep the controls legible over arbitrary photos without dimming the entire picture.
        var shade = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
        shade.GradientStops.Add(new(Color.FromArgb(227, 255, 255, 255), 0));
        shade.GradientStops.Add(new(Color.FromArgb(184, 255, 255, 255), .57));
        shade.GradientStops.Add(new(Colors.Transparent, 1));
        new Border { Background = shade, Height = 205, VerticalAlignment = VerticalAlignment.Top }.Place(layer);
        panel.Place(layer);
        return layer;
    }

    string? ChooseWallpaper()
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择工作台背景", Filter = "图片文件 (*.jpg;*.jpeg;*.png;*.bmp;*.gif)|*.jpg;*.jpeg;*.png;*.bmp;*.gif",
            CheckFileExists = true, RestoreDirectory = true
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    void WallpaperSettings()
    {
        Dialog("背景设置", 608);
        var saved = CurrentWallpaper;
        string key = saved.Key;
        byte[]? custom = saved.Image;
        Brush? customBrush = key == "custom" ? wallpaperBrush ?? Picture(key, custom) : null;
        if (key == "custom" && customBrush == null) key = "plain";
        Text("所有工作台共用一张背景，仅保存在这台电脑上。", 13, Muted).Place(Form, 5);
        var previewBox = new Grid { Height = 157 }.Place(Form, 16);
        RenderOptions.SetBitmapScalingMode(previewBox, BitmapScalingMode.HighQuality);
        var backdrop = Box(null, Paper, 12).Place(previewBox);
        var wash = Box(null, "White", 12).Place(previewBox);
        var caption = Text("", 12, Ink, true);
        var nameTag = Box(caption, "#EBFFFFFF", 7).Gap(12, 0, 0, 12).Place(previewBox);
        nameTag.Padding = new(10, 5, 10, 5);
        nameTag.HorizontalAlignment = HorizontalAlignment.Left;
        nameTag.VerticalAlignment = VerticalAlignment.Bottom;

        var choices = new UniformGrid { Columns = 3, Rows = 2 }.Gap(-5, 12, -5).Place(Form);
        var items = new List<(string Key, Button Button, Border Check, TextBlock Caption)>();
        var thumbnails = new List<Grid>();
        foreach (var preset in presets)
        {
            var tile = new StackPanel();
            var thumb = new Grid { Height = 57 }.Place(tile);
            thumbnails.Add(thumb);
            var art = Box(null, Paper, 6).Place(thumb);
            art.Background = Picture(preset.Key, width: 360);
            var tick = Box(Symbol("\xE73E", 11, "White"), Accent, 12).Gap(0, 5, 5).Place(thumb);
            tick.Width = tick.Height = 20;
            tick.HorizontalAlignment = HorizontalAlignment.Right;
            tick.VerticalAlignment = VerticalAlignment.Top;
            var label = Text(preset.Name, 13).Place(tile, 4);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var pick = new Button { Content = tile }.Label(preset.Name).Gap(5, 4, 5, 4).Place(choices);
            pick.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            pick.Padding = new(3, 3, 3, 5);
            pick.BorderThickness = new(2);
            items.Add((preset.Key, pick, tick, label));
        }

        var local = Columns(0, -1, 0).Place(Form, 10);
        var content = Row();
        Symbol("\xEB9F", 16, Accent).Place(content);
        var pickText = Text("选择本地图片", 13, Accent, true).Gap(7).Place(content);
        var browse = new Button { Content = content }.Label("选择本地图片").Cell(local, 0);
        browse.SetResourceReference(StyleProperty, "Outline");
        Text("JPG、PNG、BMP、GIF · 最大 20 MB", 12, Muted).Gap(12).Cell(local, 1);
        var reuse = new Button { Content = "使用本地图片" }.Cell(local, 2);
        reuse.Foreground = Paint(Accent);
        var tuning = Columns(0, -1, 48).Place(Form, 16);
        Text("背景淡化", 14, Ink, true).Cell(tuning, 0);
        var fade = new Slider
        {
            Minimum = 0, Maximum = 80, Value = saved.Fade, TickFrequency = 1, IsSnapToTickEnabled = true,
            IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center
        }.Label("背景淡化").Gap(15).Cell(tuning, 1);
        fade.SetResourceReference(StyleProperty, "FadeControl");
        var amount = Text("", 13, Accent, true).Cell(tuning, 2);
        amount.TextAlignment = TextAlignment.Right;
        var error = ErrorLine(Form);
        var submit = Actions("保存背景", Save);
        foreach (var item in items)
            item.Button.Click += (_, _) => Select(item.Key);
        reuse.Click += (_, _) => Select("custom");
        browse.Click += (_, _) => Browse();
        fade.ValueChanged += (_, _) => FadePreview();
        void FitPreview(object? sender, SizeChangedEventArgs? args)
        {
            var compact = Shell.ActualHeight < 595;
            foreach (var thumb in thumbnails) thumb.Height = compact ? 40 : 57;
            previewBox.Height = Math.Clamp(Shell.ActualHeight - (compact ? 452 : 486), 80, 157);
        }
        previewBox.Loaded += (_, _) => { Shell.SizeChanged += FitPreview; FitPreview(null, null); };
        previewBox.Unloaded += (_, _) => Shell.SizeChanged -= FitPreview;
        Select(key);
        if (saved.Key == "custom" && customBrush == null)
            Fail(error, "原背景图片无法读取，请重新选择。");

        void FadePreview()
        {
            amount.Text = key == "plain" ? "—" : $"{fade.Value:0}%";
            wash.Opacity = key == "plain" ? 0 : fade.Value / 100;
        }
        void Select(string selected)
        {
            key = selected;
            error.Visibility = Visibility.Collapsed;
            bool isFile = key == "custom";
            caption.Text = isFile ? "本地图片" : presets.First(p => p.Key == key).Name;
            backdrop.Background = isFile ? customBrush : Picture(key, width: 1050);
            foreach (var item in items)
            {
                bool active = item.Key == key;
                item.Button.BorderBrush = active ? Paint(Accent) : Brushes.Transparent;
                item.Button.Background = active ? Paint("#F3F2FF") : Brushes.Transparent;
                item.Check.Visibility = active ? Visibility.Visible : Visibility.Hidden;
                item.Caption.Foreground = Paint(active ? Accent : Ink);
                AutomationProperties.SetItemStatus(item.Button, active ? "已选择" : "");
            }
            browse.BorderBrush = Paint(isFile ? Accent : Line);
            pickText.Text = isFile ? "更换本地图片" : "选择本地图片";
            AutomationProperties.SetItemStatus(browse, isFile ? "已选择" : "");
            reuse.Visibility = !isFile && customBrush != null ? Visibility.Visible : Visibility.Collapsed;
            fade.IsEnabled = key != "plain";
            FadePreview();
        }
        async void Browse()
        {
            try
            {
                var path = PickWallpaper == null ? ChooseWallpaper() : PickWallpaper();
                if (path == null) return;
                browse.IsEnabled = submit.IsEnabled = choices.IsEnabled = reuse.IsEnabled = false;
                pickText.Text = "正在读取…";
                error.Visibility = Visibility.Collapsed;
                var bytes = await Task.Run(() => WallpaperImages.Load(path));
                // The picker can be dismissed while a large photo is being processed.
                if (closing || !Form.Children.Contains(local)) return;
                var brush = Picture("custom", bytes) ?? throw new ArgumentException("图片损坏，请重新选择。");
                custom = bytes;
                customBrush = brush;
                Select("custom");
            }
            catch (Exception ex)
            {
                if (!closing && Form.Children.Contains(local)) Fail(error, Explain(ex));
            }
            finally
            {
                pickText.Text = key == "custom" ? "更换本地图片" : "选择本地图片";
                browse.IsEnabled = submit.IsEnabled = choices.IsEnabled = reuse.IsEnabled = true;
            }
        }
        void Save()
        {
            try
            {
                var next = key == "plain" ? new Wallpaper("plain") :
                    new Wallpaper(key, key == "custom" ? custom : null, (int)fade.Value);
                var brush = key == "custom" ? customBrush : Picture(key);
                store.SetWallpaper(next);
                wallpaper = next;
                wallpaperBrush = brush;
                string? filter = search?.Text;
                Dashboard(board?.Id);
                if (search != null && filter != null) search.Text = filter;
                Toast(key == "plain" ? "已恢复默认背景" : "已应用到所有工作台");
            }
            catch (Exception ex) { Fail(error, Explain(ex)); }
        }
    }
}
