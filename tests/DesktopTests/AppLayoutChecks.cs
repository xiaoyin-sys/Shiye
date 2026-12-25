using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Shiye.Core;

static partial class Program
{
    static void CheckAppLayouts()
    {
        win.Close(); Flush();
        string directory = Path.Combine(folder, "app-layouts");
        Board tools, project;
        var order = new List<AppEntry>();
        AppEntry existing;
        using (var seed = new LocalStore(directory))
        {
            seed.Register("小林", "TestOnly-123", true);
            tools = seed.AddBoard("研发工具");
            project = seed.AddBoard("项目协作");
            seed.LastBoardId = tools.Id;
            seed.SetWallpaper(new Wallpaper("dusk", Fade: 16));
            foreach (var (name, icon) in new[]
            {
                ("阿里云", "aliyun"), ("腾讯云", "tencentcloud"), ("GitLab", "gitlab"), ("GitHub", "github"),
                ("Gitee", "gitee"), ("Docker", "docker"), ("Kubernetes", "kubernetes"), ("Jenkins", "jenkins")
            })
                order.Add(seed.AddApp(tools.Id, name, icon, $"https://{icon}.example.com"));
            existing = seed.AddApp(project.Id, "项目文档", "doc", "https://docs.example.com");
        }
        Show(directory);

        static Button ButtonNamed(string name) =>
            Find<Button>(name) ?? throw new Exception("Missing layout control: " + name);
        static Point Center(Button button) => button.TranslatePoint(
            new Point(button.ActualWidth / 2, button.ActualHeight / 2),
            (Grid)((ContentControl)win.FindName("Surface")).Content);
        int FirstRowCount()
        {
            var points = order.Select(a => Center(ButtonNamed("打开 " + a.Name))).ToArray();
            return points.Count(p => Math.Abs(p.Y - points[0].Y) < 1);
        }
        static void Layout(Board board, string label, AppLayout expected)
        {
            Check(store.LastBoardId == board.Id && store.GetAppLayout(board.Id) == expected);
            foreach (var name in new[] { "大卡片", "紧凑图标", "列表" })
                Check((AutomationProperties.GetItemStatus(ButtonNamed(name)) == "已选择") == (name == label));
        }
        static Point Track(AppEntry source, string destination)
        {
            var button = ButtonNamed("打开 " + source.Name);
            var end = Center(ButtonNamed(destination));
            var drag = win.Dragging!;
            drag.Press(button, Center(button));
            drag.Track(end);
            Flush();
            return end;
        }
        static void Drop(Point location)
        {
            win.Dragging!.Release(location);
            Flush();
        }
        void VerifyOrder()
        {
            Check(store.GetApps(tools.Id).SequenceEqual(order));
            var visible = All<Button>().Select(AutomationProperties.GetName)
                .Where(n => n.StartsWith("打开 ", StringComparison.Ordinal));
            Check(visible.SequenceEqual(order.Select(a => "打开 " + a.Name)));
        }
        void Reorder(int from, int to, bool capture = false)
        {
            var moving = order[from];
            var location = Track(moving, "打开 " + order[to].Name);
            if (capture) Snap("app-drag");
            Drop(location);
            order.RemoveAt(from);
            order.Insert(to, moving);
            VerifyOrder();
        }

        Layout(tools, "大卡片", AppLayout.Cards);
        VerifyOrder();
        int cardColumns = FirstRowCount();
        Check(cardColumns > 1);
        Set("搜索应用", "云");
        Click("紧凑图标");
        Layout(tools, "紧凑图标", AppLayout.Compact);
        Check(Find<TextBox>("搜索应用")?.Text == "云" && Find<Button>("打开 腾讯云") != null &&
            Find<Button>("打开 GitHub") == null);
        Click("清空搜索");
        VerifyOrder();
        Check(FirstRowCount() > cardColumns);
        Snap("layout-compact");
        Click(project.Name);
        Layout(project, "大卡片", AppLayout.Cards);
        Click("列表");
        Click(tools.Name);
        Layout(tools, "紧凑图标", AppLayout.Compact);
        Click("列表");
        Layout(tools, "列表", AppLayout.List);
        Check(FirstRowCount() == 1);
        Snap("layout-list");

        // Abandoning a drag must neither open the app nor change its position.
        Track(order[0], "打开 " + order[2].Name);
        win.Dragging!.Cancel(); Flush();
        Check(win.WebTabCount(tools.Id) == 0);
        VerifyOrder();
        Reorder(2, 0);
        Click("大卡片");
        Reorder(0, 3, capture: true);
        Click("紧凑图标");
        Reorder(3, 1);

        // Move across a hidden card without losing the query or recreating the icons.
        Set("搜索应用", "云");
        var firstCloud = ButtonNamed("打开 阿里云");
        Drop(Track(order[0], "打开 腾讯云"));
        Check(Find<TextBox>("搜索应用")?.Text == "云" && ButtonNamed("打开 阿里云") == firstCloud);
        Check(Center(firstCloud).X > Center(ButtonNamed("打开 腾讯云")).X);
        Check(store.GetApps(tools.Id).Take(3).SequenceEqual(new[] { order[1], order[2], order[0] }));
        Click("清空搜索");
        Drop(Track(order[0], "打开 " + order[1].Name));
        VerifyOrder();

        var entry = order[1];
        Drop(Track(entry, project.Name));
        Check(Find<Button>("确认移动") != null && store.FindApp(entry.Id) == entry);
        Snap("app-drop");
        Click("取消");
        VerifyOrder();
        Check(store.GetApps(project.Id).Single() == existing);
        Drop(Track(entry, project.Name));
        Click("确认移动");
        order.Remove(entry);
        var moved = entry with { BoardId = project.Id, ProfileBoardId = tools.Id };
        Check(store.GetApps(project.Id).SequenceEqual(new[] { existing, moved }));
        Check(store.GetApps(tools.Id).SequenceEqual(order) && win.WebTabCount(tools.Id) == 0);

        win.Close(); Flush();
        Show(directory);
        Click(tools.Name);
        Layout(tools, "紧凑图标", AppLayout.Compact);
        VerifyOrder();
        Click(project.Name);
        Layout(project, "列表", AppLayout.List);
        Check(store.GetApps(project.Id).SequenceEqual(new[] { existing, moved }));
        Check(Find<Button>("打开 " + moved.Name) != null);
        Click("编辑 " + moved.Name);
        Click("使用当前工作台");
        Click("保存修改");
        Check(store.FindApp(moved.Id) == moved with { ProfileBoardId = null });
    }
}
