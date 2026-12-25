using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Shiye;

internal static class Ui
{
    public const string Accent = "#5546DF", Ink = "#1C2039", Muted = "#666D84",
        Subtle = "#7C8298", Line = "#E5E7F0", Paper = "#F6F7FB";
    public static SolidColorBrush Paint(string code)
    {
        var color = new SolidColorBrush((Color)ColorConverter.ConvertFromString(code));
        color.Freeze();
        return color;
    }
    public static T Place<T>(this T element, Panel parent, double top = 0) where T : FrameworkElement
    {
        if (top != 0) element.Margin = new Thickness(0, top, 0, 0);
        parent.Children.Add(element);
        return element;
    }
    public static T Gap<T>(this T item, double l, double t = 0, double r = 0, double b = 0) where T : FrameworkElement
    {
        item.Margin = new Thickness(l, t, r, b);
        return item;
    }
    public static T Label<T>(this T item, string title) where T : FrameworkElement
    {
        AutomationProperties.SetName(item, title);
        return item;
    }
    public static TextBlock Text(string value, double size = 14, string color = Ink, bool strong = false) => new()
    {
        Text = value,
        FontSize = size,
        Foreground = Paint(color),
        FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    public static TextBlock Paragraph(string value, double size = 13, string color = Muted) =>
        new() { Text = value, FontSize = size, Foreground = Paint(color), TextWrapping = TextWrapping.Wrap, LineHeight = size * 1.62 };
    public static Border Box(UIElement? child, string color, double radius = 10) => new()
    {
        Background = Paint(color),
        CornerRadius = new(radius),
        Child = child
    };
    public static StackPanel Row() => new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    public static Grid Columns(params double[] sizes)
    {
        var grid = new Grid();
        foreach (var size in sizes)
            grid.ColumnDefinitions.Add(new() { Width = size switch { 0 => GridLength.Auto, < 0 => new(-size, GridUnitType.Star), _ => new(size) } });
        return grid;
    }
    public static T Cell<T>(this T item, Grid grid, int column) where T : UIElement
    {
        Grid.SetColumn(item, column);
        grid.Children.Add(item);
        return item;
    }
    public static TextBlock Symbol(string code, double size = 16, string color = Muted)
    {
        var s = Text(code, size, color);
        s.FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets");
        s.HorizontalAlignment = HorizontalAlignment.Center;
        return s;
    }
    public static Button Button(object content, Action onClick, string? style = null)
    {
        var result = new Button { Content = content };
        if (style is not null) result.SetResourceReference(FrameworkElement.StyleProperty, style);
        result.Click += (_, _) => onClick();
        return result;
    }
    public static Button Glyph(string code, string title, Action click, double size = 16)
    {
        var b = Button(Symbol(code, size), click).Label(title);
        b.Padding = new(0); b.Width = 32; b.Height = 32; b.ToolTip = title;
        return b;
    }
    public static Button ActionButton(string code, string label, Action action)
    {
        var row = Row();
        Symbol(code, 15, "White").Place(row);
        Text(label, 14, "White", true).Gap(9).Place(row);
        return Button(row, action, "Primary").Label(label);
    }
    public static TextBox Field(string title, string hint, int max, string value = "") =>
        new TextBox { Text = value, Tag = hint, MaxLength = max, VerticalContentAlignment = VerticalAlignment.Center }.Label(title);
    public static UIElement Product(double size = 35)
    {
        var row = Row();
        var mark = new Image { Width = size, Height = size, Source = new BitmapImage(new Uri("pack://application:,,,/Shiye;component/Assets/Brand.png")) };
        RenderOptions.SetBitmapScalingMode(mark, BitmapScalingMode.HighQuality);
        mark.Place(row);
        Text("拾页", size * .59, Ink, true).Gap(10, -2).Place(row);
        return row;
    }
    public static DropShadowEffect Shadow(double blur, double depth, double opacity) =>
        new() { Color = Color.FromRgb(51, 43, 140), BlurRadius = blur, ShadowDepth = depth, Direction = 270, Opacity = opacity };
}

internal enum IconGroup { Platforms, Models, General }

internal record IconData(string Key, string Name, string Color, string Path = "", bool Model = false)
{
    public bool IsPlatform => Path.Length == 0;
    public IconGroup Group => Model ? IconGroup.Models : IsPlatform ? IconGroup.Platforms : IconGroup.General;
}
internal static class Art
{
    public static readonly IconData[] Icons = [
        new("globe","网站","#6357DC","M12 2 A10 10 0 1 0 12 22 A10 10 0 1 0 12 2 M2 12H22 M12 2 C6 7 6 17 12 22 C18 17 18 7 12 2"),
        new("briefcase","办公","#387BE6","M9 6V4 Q9 3 10 3H14 Q15 3 15 4V6 M4 6H20Q22 6 22 8V18Q22 20 20 20H4Q2 20 2 18V8Q2 6 4 6 M2 10 L11 13H13L22 10 M12 12V15"),
        new("chart","报表","#138E86","M4 20V12 H7V20Z M11 20V4 H14V20Z M18 20V9H21V20Z"),
        new("doc","文档","#D9841B","M5 4 Q5 2 7 2 H14 L20 8V20 Q20 22 18 22H7 Q5 22 5 20Z M14 2V8H20 M9 12H16M9 16H14"),
        new("calendar","日历","#E4546F","M4 5H20Q22 5 22 7V19Q22 21 20 21H4 Q2 21 2 19V7Q2 5 4 5M7 3V7M17 3V7M2 10H22M8 15L11 18L16 13"),
        new("code","代码","#4B5FD2","M7 6L1 12L7 18 M17 6L23 12L17 18 M14 3L10 21"),
        new("chat","沟通","#039CBA","M5 3H19Q22 3 22 6V15Q22 18 19 18H10L5 22V18Q2 18 2 15V6Q2 3 5 3 M7 9H17 M7 13H13"),
        new("folder","文件","#D59405","M2 7 Q2 4 5 4H9L12 7H20Q22 7 22 9V18 Q22 20 20 20H4Q2 20 2 18Z M2 10H22"),
        new("money","财务","#209768","M12 2A10 10 0 1 0 12 22 A10 10 0 1 0 12 2 M8 7L12 11L16 7 M8 11H16 M8 14H16 M12 11V18"),
        new("users","成员","#9860D7","M9 3 A4 4 0 1 0 9 11A4 4 0 1 0 9 3 M2 21V19 Q2 14 9 14 Q16 14 16 19V21M16 3C21 3 21 11 16 11M18 15 Q22 16 22 21"),
        new("cloud","云服务","#428AE1","M7 19A5 5 0 0 1 6 9A7 7 0 0 1 20 10A4.6 4.6 0 0 1 18 19Z"),
        new("database","数据库","#297B9D","M3 6A9 4 0 1 0 21 6A9 4 0 1 0 3 6 M3 6V18A9 4 0 0 0 21 18V6 M3 12A9 4 0 0 0 21 12"),
        new("mail","邮箱","#E76B3F","M4 5H20Q22 5 22 7V17Q22 19 20 19H4Q2 19 2 17V7Q2 5 4 5 M3 6L12 13L21 6"),
        new("shield","安全","#5B6B90","M12 2L21 6V11 Q21 18 12 22 Q3 18 3 11V6Z M8 12L11 15L16 9"),
        new("check","任务","#537BC7","M19 13V19Q19 21 17 21H5Q3 21 3 19V7Q3 5 5 5H14 M8 11L12 15L22 4"),
        new("grid","平台","#9852AB","M3 3H10V10H3Z M14 3H21V10H14Z M3 14H10V21H3Z M14 14H21V21H14Z"),
        new("aliyun", "阿里云", "#FF6A00"),
        new("tencentcloud", "腾讯云", "#006EFF"),
        new("feishu", "飞书", "#1456F0"),
        new("gitlab", "GitLab", "#FC6D26"),
        new("github", "GitHub", "#24292F"),
        new("gitee", "Gitee", "#C71D23"),
        new("docker", "Docker", "#2396ED"),
        new("kubernetes", "Kubernetes", "#326DE6"),
        new("jenkins", "Jenkins", "#D33833"),
        new("chatgpt", "ChatGPT", "#10A37F", Model: true),
        new("claude", "Claude", "#D97757", Model: true),
        new("gemini", "Gemini", "#4285F4", Model: true),
        new("grok", "Grok", "#18181B", Model: true),
        new("copilot", "Copilot", "#1574D7", Model: true),
        new("perplexity", "Perplexity", "#20808D", Model: true),
        new("llama", "Llama", "#0866FF", Model: true),
        new("mistral", "Mistral", "#FF7000", Model: true),
        new("deepseek", "DeepSeek", "#4D6BFE", Model: true),
        new("qwen", "通义千问", "#615CED", Model: true),
        new("doubao", "豆包", "#3D84FF", Model: true),
        new("kimi", "Kimi", "#1783FF", Model: true),
        new("yuanbao", "腾讯元宝", "#00B776", Model: true),
        new("wenxin", "文心一言", "#4C60F9", Model: true),
        new("zhipu", "智谱 GLM", "#3859FF", Model: true),
        new("minimax", "MiniMax", "#FF5747", Model: true)
    ];

    public static Border Tile(string key, double size = 46, bool solid = false)
    {
        if (LocalIcons.TryTile(key, size) is { } custom) return custom;
        var data = Icons.FirstOrDefault(i => i.Key == key) ?? Icons[0];
        if (data.IsPlatform)
        {
            // Only the built-in catalogue supplies resource names, never an imported string or URL.
            var uri = new Uri($"pack://application:,,,/Shiye;component/Assets/Platforms/{data.Key}.png");
            var edge = size * (size <= 24 || data.Key == "jenkins" ? .82 : .68);
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = uri;
            image.DecodePixelWidth = (int)Math.Ceiling(edge * 3);
            image.EndInit();
            image.Freeze();
            var mark = new Image { Width = edge, Height = edge, Source = image };
            RenderOptions.SetBitmapScalingMode(mark, BitmapScalingMode.HighQuality);
            var badge = Ui.Box(mark, "#13" + data.Color[1..], size * .272);
            badge.Width = badge.Height = size;
            return badge;
        }
        var shape = new Path
        {
            Data = Geometry.Parse(data.Path),
            Stroke = Ui.Paint(solid ? "White" : data.Color),
            StrokeThickness = 1.8,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(shape);
        var view = new Viewbox { Width = size * .57, Height = size * .57, Child = canvas };
        var tile = Ui.Box(view, solid ? data.Color : "#17" + data.Color[1..], size * .272);
        tile.Width = size; tile.Height = size;
        return tile;
    }

    // A small vector illustration keeps the welcome screen crisp at high display scaling.
    public static Viewbox Orbit(double width)
    {
        const int cx = 208, cy = 163;
        var c = new Canvas { Width = 416, Height = 326 };
        void Put(FrameworkElement item, double x, double y, double tilt = 0)
        {
            Canvas.SetLeft(item, x - item.Width / 2); Canvas.SetTop(item, y - item.Height / 2);
            item.RenderTransformOrigin = new(.5, .5);
            item.RenderTransform = new RotateTransform(tilt);
            c.Children.Add(item);
        }
        void Dot(double x, double y, double size, string color) =>
            Put(new Ellipse { Width = size, Height = size, Fill = Ui.Paint(color) }, x, y);
        for (int i = 0; i < 3; i++)
        {
            var w = 344 - 70 * i;
            Put(new Ellipse
            {
                Width = w,
                Height = w * .77,
                Stroke = Ui.Paint("#AEFFFFFF"),
                StrokeThickness = 1.8,
                Fill = Ui.Paint("#28FFFFFF")
            }, cx, cy, -23);
        }
        void Star(double x, double y, double size, string color) =>
            Put(new Path { Width = size, Height = size, Stretch = Stretch.Fill, Fill = Ui.Paint(color), Data = Geometry.Parse("M12 0Q13 11 24 12Q13 13 12 24Q11 13 0 12Q11 11 12 0Z") }, x, y);
        Dot(84, 119, 10, "#8976ED"); Dot(332, 199, 7, "#8B82F4"); Dot(253, 35, 8, "#FFFFFF");
        Star(161, 48, 19, "#FFFFFF"); Star(350, 130, 24, "#8B83F8"); Star(188, 288, 21, "#FFB546"); Star(48, 231, 14, "#A093FD");
        void AddTile(string name, double x, double y, double size, double rot)
        {
            var tile = Ui.Box(Tile(name, size * .74, true), "#FCFFFFFF", size * .28);
            tile.Width = tile.Height = size; tile.Effect = Ui.Shadow(22, 8, .13);
            Put(tile, x, y, rot);
        }
        AddTile("calendar", 109, 64, 53, -13);
        AddTile("chart", 299, 67, 62, 12);
        AddTile("briefcase", 96, 234, 66, 10);
        AddTile("folder", 310, 259, 53, -12);
        var page = Ui.Box(new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Shiye;component/Assets/Brand.png")), Width = 94, Height = 94 },
            "#FFFFFF", 32);
        page.Width = page.Height = 114; page.Effect = Ui.Shadow(32, 13, .23);
        Put(page, cx, cy, -8);
        var cursor = new Path
        {
            Width = 40,
            Height = 44,
            Stretch = Stretch.Fill,
            Fill = Ui.Paint("#2C2859"),
            Stroke = Brushes.White,
            StrokeThickness = 3,
            StrokeLineJoin = PenLineJoin.Round,
            Data = Geometry.Parse("M1 1 L35 15 L22 20 L19 36Z"),
            Effect = Ui.Shadow(7, 2, .2)
        };
        Put(cursor, 262, 210, 4);
        return new Viewbox { MaxWidth = width, Child = c, Stretch = Stretch.Uniform };
    }
}
