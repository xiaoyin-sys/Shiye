using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Shiye.Core;
using static Shiye.Ui;

namespace Shiye;

public partial class MainWindow
{
    Border LayoutPicker(AppLayout current, Action<AppLayout> apply)
    {
        var row = Row();
        var frame = Box(row, "#FDFDFFFF", 9);
        frame.BorderThickness = new(1);
        frame.BorderBrush = Paint("#D9DBE7");
        frame.Padding = new(2);
        var modes = new[] { (AppLayout.Cards, "大卡片"), (AppLayout.Compact, "紧凑图标"), (AppLayout.List, "列表") };
        foreach (var (mode, label) in modes)
        {
            var symbol = new UniformGrid { Width = 18, Height = 18, Columns = mode switch
            {
                AppLayout.List => 1, AppLayout.Cards => 2, _ => 3
            }};
            int n = mode == AppLayout.List ? 3 : symbol.Columns * symbol.Columns;
            for (int i = 0; i < n; i++)
            {
                var dot = Box(null, Muted, mode == AppLayout.Cards ? 2 : 1).Place(symbol);
                dot.Margin = mode == AppLayout.List ? new(1, 1.5, 1, 1.5) : new(1);
            }
            var pick = Ui.Button(symbol, () =>
            {
                if (mode == current) return;
                try { apply(mode); current = mode; Refresh(); }
                catch (Exception ex) { Toast(Explain(ex)); }
            }).Label(label).Place(row);
            pick.Tag = mode;
            pick.ToolTip = label + " · 仅此工作台";
            pick.Padding = new(0);
            pick.Width = 35;
            pick.Height = 31;
        }
        void Refresh()
        {
            foreach (Button pick in row.Children)
            {
                bool selected = Equals(pick.Tag, current);
                pick.Background = selected ? Paint("#EFEDFF") : Brushes.Transparent;
                AutomationProperties.SetItemStatus(pick, selected ? "已选择" : "");
                foreach (Border dot in ((UniformGrid)pick.Content).Children)
                    dot.Background = Paint(selected ? Accent : Muted);
            }
        }
        Refresh();
        return frame;
    }

    static FrameworkElement AppContent(AppEntry app, AppLayout layout, bool inside, string browser, string? login)
    {
        string domain = new Uri(app.Url).Authority;
        string glyph = inside ? "\xE737" : "\xE8A7";
        if (layout == AppLayout.List)
        {
            var line = Columns(40, -1, -1.12, 0).Gap(14, 0, 54);
            line.VerticalAlignment = VerticalAlignment.Center;
            Art.Tile(app.Icon, 36).Cell(line, 0);
            Text(app.Name, 15, Ink, true).Gap(12, 0, 10).Cell(line, 1);
            Text(domain, 13, Muted).Gap(0, 0, 10).Cell(line, 2);
            var status = Row().Cell(line, 3);
            Symbol(glyph, 13, Muted).Place(status);
            Text(!inside ? browser : login == null ? "拾页内" : "登录 · " + login,
                12.5, login == null ? Muted : Accent).Gap(6).Place(status).MaxWidth = 104;
            return line;
        }
        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (layout == AppLayout.Compact)
        {
            body.Margin = new(7, 4, 7, 0);
            Art.Tile(app.Icon, 44).Place(body).HorizontalAlignment = HorizontalAlignment.Center;
            Text(app.Name, 13, Ink, true).Place(body, 10).TextAlignment = TextAlignment.Center;
            return body;
        }
        body.Margin = new(18, 0, 18, 0);
        Art.Tile(app.Icon, 48).Place(body).HorizontalAlignment = HorizontalAlignment.Left;
        Text(app.Name, 16, Ink, true).Place(body, 17);
        var address = Columns(-1, 18).Place(body, 5);
        Text(domain, 12.5, Subtle).Cell(address, 0);
        Symbol(glyph, 12, Subtle).Cell(address, 1);
        return body;
    }
}
