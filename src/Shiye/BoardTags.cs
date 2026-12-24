using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using static Shiye.Ui;

namespace Shiye;

public partial class MainWindow
{
    sealed record TagStyle(string Key, string Name, string Ink, string Tint, string Swatch);
    static readonly TagStyle[] tagStyles =
    [
        new("red", "红色", "#C32340", "#FFE5EB", "#E73955"),
        new("orange", "橙色", "#AA4A03", "#FFEBCD", "#E8720D"),
        new("green", "绿色", "#006F51", "#D6F6E9", "#07986D"),
        new("blue", "蓝色", "#1857BD", "#E1EEFF", "#2977E8"),
        new("purple", "紫色", "#6535B7", "#EDE2FF", "#844DDD"),
        new("pink", "粉色", "#B12175", "#FFE2F4", "#D53B90")
    ];

    static Border TagBadge(string label, string color, bool small = false)
    {
        var style = tagStyles.FirstOrDefault(s => s.Key == color) ?? tagStyles[0];
        var text = Text(label, small ? 11 : 12.5, style.Ink, true);
        var badge = Box(text, style.Tint, small ? 5 : 7).Label("工作台标签 " + label);
        badge.HorizontalAlignment = HorizontalAlignment.Right;
        badge.Padding = small ? new Thickness(6, 1, 6, 1) : new Thickness(10, 4, 10, 4);
        badge.ToolTip = label;
        return badge;
    }

    (TextBox Text, Func<string> Color) TagEditor(string label, string color)
    {
        var head = Columns(0, -1, 0).Place(Form, 18);
        Text("标签文字", 14, Ink, true).Cell(head, 0);
        Text("选填，最多 12 个字符", 12, Muted).Gap(9).Cell(head, 1);
        var preview = new Border { Height = 26 }.Cell(head, 2);
        var field = new Grid().Place(Form, 6);
        var value = Field("标签文字", "例如，生产环境、测试、常用", 12, label).Place(field);
        value.Padding = new(12, 0, 40, 0);
        var clear = Glyph("\xE711", "清除标签", () => { value.Clear(); value.Focus(); }, 12)
            .Gap(0, 0, 5).Place(field);
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        Text("标签颜色", 14, Ink, true).Place(Form, 17);
        var choices = Row().Place(Form, 8);
        var buttons = new List<(Button Pick, TagStyle Style, TextBlock Tick)>();
        void Refresh()
        {
            string text = value.Text.Trim();
            preview.Child = text.Length == 0 ? null : TagBadge(text, color);
            clear.Visibility = value.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            foreach (var (pick, style, tick) in buttons)
            {
                bool active = style.Key == color;
                tick.Visibility = active ? Visibility.Visible : Visibility.Hidden;
                pick.BorderBrush = active ? Paint(style.Swatch) : Brushes.Transparent;
                AutomationProperties.SetItemStatus(pick, active ? "已选择" : "");
            }
        }
        foreach (var style in tagStyles)
        {
            var tick = Symbol("\xE73E", 14, "White");
            var circle = Box(tick, style.Swatch, 14);
            circle.Width = circle.Height = 27;
            var pick = Ui.Button(circle, () => { color = style.Key; Refresh(); })
                .Label(style.Name + "标签").Gap(0, 0, 11).Place(choices);
            pick.Width = pick.Height = 39;
            pick.Padding = new(0);
            pick.BorderThickness = new(1.5);
            pick.ToolTip = style.Name;
            buttons.Add((pick, style, tick));
        }
        value.TextChanged += (_, _) => Refresh();
        Refresh();
        return (value, () => color);
    }
}
