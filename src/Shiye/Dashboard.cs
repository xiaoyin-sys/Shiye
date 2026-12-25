using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Shiye.Core;
using static Shiye.Ui;

namespace Shiye;

public partial class MainWindow
{
    static string BrowserName(string key) => key == "chrome" ? "Chrome" : "Edge";
    internal AppDragging? Dragging { get; private set; }
    Action<string, string>? reorderCards;
    IReadOnlyDictionary<string, string> boardNames = new Dictionary<string, string>();

    void Dashboard(string? current = null)
    {
        pageAction = null;
        Dismiss();
        SyncHotkeys(signedIn: true);
        var list = store.GetBoards();
        boardNames = list.ToDictionary(b => b.Id, b => b.Name);
        string? selected = current ?? store.LastBoardId;
        board = list.FirstOrDefault(b => b.Id == selected) ?? list.FirstOrDefault();
        if (board is not null && board.Id != store.LastBoardId) store.LastBoardId = board.Id;
        entries = board == null ? [] : store.GetApps(board.Id);
        var layout = Columns(220, -1);
        layout.Background = Paint(Paper);
        reorderCards = null;
        Dragging = new AppDragging(layout, ReorderApps, ConfirmAppMove);
        Sidebar(list, Dragging).Cell(layout, 0);
        search = null;
        if (board != null) WithWallpaper(AppsPanel(board, Dragging)).Cell(layout, 1);
        else FirstBoard().Cell(layout, 1);
        Surface.Content = layout;
        ShowBoardHome();
    }

    Border Sidebar(IReadOnlyList<Board> boards, AppDragging drag)
    {
        var panel = new DockPanel { Margin = new Thickness(16, 28, 16, 17) };
        var side = Box(panel, "White", 0);
        side.BorderBrush = Paint(Line); side.BorderThickness = new(0, 0, 1, 0);
        void Docked(FrameworkElement e, Dock dock) { DockPanel.SetDock(e, dock); panel.Children.Add(e); }
        if (boards.Count == 0) Docked(((FrameworkElement)Product(36)).Gap(10, 0, 0, 36), Dock.Top);
        else panel.Margin = new(16, 18, 16, 17);
        var title = Columns(-1, 0).Gap(12, 0, 0, 10);
        Text("我的工作台", 13, Muted, true).Cell(title, 0);
        Glyph("\xE710", "新建工作台", () => BoardDialog(), 14).Cell(title, 1);
        Docked(title, Dock.Top);

        var footer = new StackPanel();
        void Setting(string glyph, string caption, Action action)
        {
            var settings = Columns(26, -1, 0);
            Symbol(glyph, 17).Cell(settings, 0);
            Text(caption, 14, Muted).Gap(8).Cell(settings, 1);
            Symbol("\xE76C", 11, Subtle).Cell(settings, 2);
            var button = Ui.Button(settings, action).Label(caption).Place(footer);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Height = 38; button.Padding = new(8, 0, 12, 0);
        }
        Setting("\xEB9F", "背景设置", WallpaperSettings);
        Setting("\xE8B7", "导入与导出", TransferDialog);
        Setting("\xE765", "快捷键设置", () => ShortcutSettings());
        Setting("\xE774", "网络代理", () => ProxySettings());
        Setting("\xE713", "浏览器设置", () => Settings());
        var info = Columns(26, -1).Gap(12, 4, 6, 18).Place(footer);
        var dot = Box(null, "#C4CAD8", 5).Cell(info, 0);
        dot.Width = dot.Height = 7; dot.VerticalAlignment = VerticalAlignment.Center; dot.HorizontalAlignment = HorizontalAlignment.Center;
        var state = Text("", 12, Muted).Gap(5).Cell(info, 1);
        string preferred = store.Browser;
        bool inside = store.DefaultOpenMode == OpenMode.Internal;
        void Status()
        {
            if (inside)
            {
                state.Text = "默认在拾页内打开";
                dot.Background = Paint(Accent);
                return;
            }
            bool online = browser.IsConnected(preferred);
            state.Text = BrowserName(preferred) + (online ? " · 已连接" : " · 未连接");
            dot.Background = Paint(online ? "#2CAB82" : "#D99D3D");
        }
        updateBrowser = Status;
        Status();
        var divider = Box(null, Line, 0).Place(footer);
        divider.Height = 1;
        var account = Columns(38, -1, 32).Gap(8, 18, 2).Place(footer);
        var user = store.Username ?? "";
        var initial = user.Length > 0 ? System.Globalization.StringInfo.GetNextTextElement(user).ToUpperInvariant() : "我";
        var avatar = Text(initial, 16, Accent, true);
        avatar.HorizontalAlignment = HorizontalAlignment.Center;
        Box(avatar, "#ECEAFE", 20).Cell(account, 0).Height = 38;
        var details = new StackPanel().Gap(10).Cell(account, 1);
        Text(user, 14, Ink, true).Place(details).ToolTip = user;
        Text("本地账号", 12, Subtle).Place(details, 3);
        Glyph("\xE7E8", "退出登录", () => Confirm("退出登录",
            "退出后需要重新输入账号和密码。" + PageExitWarning() + "外部浏览器中的页面会保留。", "退出登录", Logout)).Cell(account, 2);
        Docked(footer, Dock.Bottom);
        if (boards.Count == 0)
        {
            Text("还没有工作台", 13, Subtle).Gap(12, 8).Place(panel).VerticalAlignment = VerticalAlignment.Top;
            return side;
        }
        var nav = new BoardList((id, index) =>
        {
            try { store.MoveBoard(id, index); return true; }
            catch (Exception ex) { Toast(Explain(ex)); return false; }
        }).Place(panel);
        string[] shapes = { "\xECA5", "\xE821", "\xE8F1", "\xE8B7", "\xEA86", "\xE7B8" };
        foreach (var b in boards)
        {
            bool active = b.Id == board?.Id;
            var item = Columns(26, -1, 0);
            string color = active ? Accent : Muted;
            Symbol(shapes[b.IconIndex % shapes.Length], 17, color).Cell(item, 0);
            var caption = Text(b.Name, 14, active ? Accent : Ink, active).Gap(9, 0, 4).Cell(item, 1);
            if (b.TagText.Length > 0)
            {
                item.Height = 42;
                caption.VerticalAlignment = VerticalAlignment.Top;
                caption.Margin = new(9, 2, 4, 0);
                var badge = TagBadge(b.TagText, b.TagColor, small: true).Gap(0, 0, 5, 2).Cell(item, 1);
                badge.VerticalAlignment = VerticalAlignment.Bottom;
            }
            if (boards.Count > 1)
            {
                var grip = new UniformGrid { Columns = 2, Rows = 3, Height = 18, Width = 12,
                    VerticalAlignment = VerticalAlignment.Center, Cursor = System.Windows.Input.Cursors.SizeNS }.Cell(item, 2);
                for (int i = 0; i < 6; i++)
                {
                    var gripDot = Box(null, active ? Accent : "#ACB1C3", 2).Place(grip);
                    gripDot.Width = gripDot.Height = 3;
                }
            }
            var choose = Ui.Button(item, () => Dashboard(b.Id)).Label(b.Name);
            choose.ToolTip = b.Name + (b.TagText.Length == 0 ? "" : " · " + b.TagText) +
                (boards.Count > 1 ? "\n按住拖动排序，右键管理工作台" : "\n右键管理工作台");
            choose.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            choose.Padding = new Thickness(9, 0, 14, 0);
            var rename = new MenuItem { Header = "重命名" };
            rename.Click += (_, _) => BoardDialog(b);
            var label = new MenuItem { Header = "设置标签" };
            label.Click += (_, _) => BoardDialog(b, focusTag: true);
            choose.ContextMenu = new ContextMenu { Items = { rename, label } };
            if (active) choose.Background = Paint("#EFEDFF");
            nav.AddBoard(choose, b, active, boards.Count > 1);
            drag.AddBoard(choose, b);
            var remove = new MenuItem { Header = "删除工作台", Foreground = Paint("#BD354E") };
            remove.Click += (_, _) => ConfirmDeleteBoard(b);
            choose.ContextMenu.Items.Add(new Separator());
            choose.ContextMenu.Items.Add(remove);
        }
        return side;
    }

    FrameworkElement FirstBoard()
    {
        var card = new StackPanel { MaxWidth = 384, Margin = new(30, 16, 30, 20), VerticalAlignment = VerticalAlignment.Center };
        var image = Art.Orbit(208).Place(card);
        image.HorizontalAlignment = HorizontalAlignment.Center;
        Text("创建你的第一个工作台", 25, Ink, true).Place(card, 13).HorizontalAlignment = HorizontalAlignment.Center;
        Paragraph("给工作台起个名字，随后就可以添加常用应用。", 14).Place(card, 9).HorizontalAlignment = HorizontalAlignment.Center;
        Text("工作台名称", 14, Ink, true).Place(card, 26);
        var field = Field("工作台名称", "例如，日常办公", 24).Place(card, 8);
        var error = ErrorLine(card);
        defaultAction = pageAction = Ui.Button("创建工作台", () => SaveBoard(null, field.Text, error), "Primary").Place(card, 20);
        var import = Ui.Button("导入工作台", BeginImport).Place(card, 8);
        import.Foreground = Paint(Accent);
        import.ToolTip = "从另一台电脑导出的 .shiye 文件恢复工作台";
        FocusLater(field);
        return new ScrollViewer { Content = card, VerticalContentAlignment = VerticalAlignment.Center, Margin = new(0, 42, 0, 10) };
    }

    void ReorderApps(AppEntry dragged, AppEntry target)
    {
        if (board?.Id != dragged.BoardId || board.Id != target.BoardId || dragged.Id == target.Id) return;
        try
        {
            var ordered = entries.ToList();
            int index = ordered.FindIndex(a => a.Id == target.Id);
            int from = ordered.FindIndex(a => a.Id == dragged.Id);
            if (index < 0 || from < 0) return;
            store.MoveApp(board.Id, dragged.Id, index);
            var moved = ordered[from];
            ordered.RemoveAt(from);
            ordered.Insert(index, moved);
            entries = ordered;
            reorderCards?.Invoke(dragged.Id, target.Id);
        }
        catch (Exception ex) { Toast(Explain(ex)); }
    }

    FrameworkElement AppsPanel(Board current, AppDragging drag)
    {
        var defaultMode = store.DefaultOpenMode;
        var externalBrowser = BrowserName(store.Browser);
        var layout = store.GetAppLayout(current.Id);
        var outer = new DockPanel { Margin = new(34, 21, 34, 16) };
        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top); top.Place(outer);
        var bar = Columns(-1, 0).Place(top);
        var title = Columns(-1, 0).Cell(bar, 0);
        title.HorizontalAlignment = HorizontalAlignment.Left;
        title.Margin = new(0, 0, 12, 0);
        Text(current.Name, 27, Ink, true).Cell(title, 0).ToolTip = current.Name;
        var controls = Row().Gap(9, 3).Cell(title, 1);
        TextBlock BoardAction(string icon, string caption, Action action)
        {
            var content = Row();
            Symbol(icon, 14).Place(content);
            var label = Text(caption, 13, Muted).Gap(6).Place(content);
            var button = Ui.Button(content, action).Label(caption).Place(controls);
            button.Padding = new(8, 6, 8, 6);
            button.ToolTip = caption + "「" + current.Name + "」";
            return label;
        }
        var renameLabel = BoardAction("\xE70F", "重命名", () => BoardDialog(current));
        BoardAction("\xE8EC", "设置标签", () => BoardDialog(current, focusTag: true));
        var deleteLabel = BoardAction("\xE74D", "删除工作台", () => ConfirmDeleteBoard(current));
        bar.SizeChanged += (_, _) =>
        {
            renameLabel.Visibility = deleteLabel.Visibility =
                bar.ActualWidth < 620 ? Visibility.Collapsed : Visibility.Visible;
        };
        ActionButton("\xE710", "新增应用", () => AppDialog()).Cell(bar, 1).ToolTip = "新增应用  Ctrl+N";
        var tools = Columns(-1, 0, 0).Place(top, 24);
        var count = Text("全部应用", 15, Ink, true).Cell(tools, 0);
        var box = new Grid { Width = 228, Height = 37 }.Cell(tools, 1);
        var filter = Field("搜索应用", "搜索名称或网址", 256).Place(box);
        search = filter;
        filter.Height = 37; filter.Padding = new Thickness(36, 0, 34, 0); filter.FontSize = 13;
        filter.ToolTip = "搜索当前工作台  Ctrl+K";
        var lens = Symbol("\xE721", 14, Subtle).Gap(13).Place(box); lens.HorizontalAlignment = HorizontalAlignment.Left; lens.IsHitTestVisible = false;
        var clear = Glyph("\xE711", "清空搜索", () => { filter.Clear(); filter.Focus(); }, 11).Gap(0, 0, 2).Place(box);
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        top.Margin = new(0, 0, 0, 12);
        var grid = new UniformGrid { Columns = 3, VerticalAlignment = VerticalAlignment.Top };
        var scroll = new ScrollViewer { Content = grid, Margin = new(-7, 0, -7, 0) };
        drag.Watch(scroll);
        void ResizeGrid() => grid.Columns = layout == AppLayout.List ? 1 :
            Math.Max(2, (int)(scroll.ActualWidth / (layout == AppLayout.Compact ? 122 : 195)));
        scroll.SizeChanged += (_, _) => ResizeGrid();
        if (current.TagText.Length > 0)
        {
            var badge = TagBadge(current.TagText, current.TagColor).Place(outer, 6);
            DockPanel.SetDock(badge, Dock.Bottom);
        }
        var area = new Grid().Place(outer);
        scroll.Place(area);
        var empty = new StackPanel();
        var message = Box(empty, HasWallpaper ? "#EDFFFFFF" : "Transparent", 16).Place(area);
        message.VerticalAlignment = VerticalAlignment.Center;
        message.HorizontalAlignment = HorizontalAlignment.Center;
        message.Margin = new(10, 10, 10, 26);
        message.Padding = new(24, 20, 24, 20);
        void Filter()
        {
            string q = filter.Text.Trim();
            clear.Visibility = filter.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            var visible = entries.Where(a => a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || a.Url.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
            count.Text = (q.Length > 0 ? "搜索结果" : "全部应用") + "  ·  " + visible.Count;
            grid.Children.Clear();
            empty.Children.Clear();
            message.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (visible.Count == 0)
            {
                var tile = Art.Tile(q.Length == 0 ? "grid" : "globe", 62).Place(empty);
                tile.HorizontalAlignment = HorizontalAlignment.Center;
                Text(q.Length == 0 ? "添加常用应用" : "没有找到应用", 21, Ink, true).Place(empty, 18).HorizontalAlignment = HorizontalAlignment.Center;
                Text(q.Length == 0 ? "把常用网址放在这里，点击图标就能打开。" : "试试其他关键词，或清空搜索内容。", 14, Muted).Place(empty, 8);
                var b = q.Length == 0 ? Ui.Button("添加第一个应用", () => AppDialog(), "Outline") : Ui.Button("清空搜索", filter.Clear, "Outline");
                b.HorizontalAlignment = HorizontalAlignment.Center;
                b.Foreground = Paint(Accent); b.Padding = new(18, 0, 18, 0); b.Place(empty, 22);
            }
            else foreach (var app in visible) AppCard(app, defaultMode, externalBrowser, layout, drag).Place(grid);
        }
        LayoutPicker(layout, next =>
        {
            store.SetAppLayout(current.Id, next);
            layout = next;
            ResizeGrid();
            Filter();
            scroll.ScrollToTop();
        }).Gap(10).Cell(tools, 2);
        // Move just the visible card. Its position in filtered results may differ
        // from the stored index, and recreating every local image is expensive.
        reorderCards = (id, targetId) =>
        {
            var visible = grid.Children.OfType<FrameworkElement>().ToList();
            int from = visible.FindIndex(card => Equals(card.Tag, id));
            int to = visible.FindIndex(card => Equals(card.Tag, targetId));
            if (from < 0 || to < 0) { Filter(); return; }
            grid.Children.RemoveAt(from);
            grid.Children.Insert(to, visible[from]);
        };
        filter.TextChanged += (_, _) => Filter();
        Filter();
        return outer;
    }

    FrameworkElement AppCard(AppEntry app, OpenMode defaultMode, string externalBrowser,
        AppLayout layout, AppDragging drag)
    {
        bool list = layout == AppLayout.List;
        bool small = layout == AppLayout.Compact;
        double height = list ? 58 : small ? 108 : 157;
        var layer = new Grid { Margin = list ? new(7, 4, 7, 4) : small ? new(5) : new(7, 7, 7, 8), Height = height };
        layer.Tag = app.Id;
        bool inside = OpensInside(app, defaultMode);
        var login = inside && app.ProfileBoardId != null ? boardNames.GetValueOrDefault(app.ProfileBoardId) : null;
        var body = AppContent(app, layout, inside, externalBrowser, login);
        var button = Ui.Button(body, () => _ = OpenApp(app), "Outline").Label("打开 " + app.Name).Place(layer);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Height = height; button.Padding = new Thickness(0); button.BorderBrush = Paint(Line);
        if (HasWallpaper)
        {
            button.Background = Paint("#E9FFFFFF");
            button.BorderBrush = Paint("#CCFFFFFF");
        }
        button.Effect = Shadow(9, 3, .035);
        button.ToolTip = app.Name + " · " + (inside ? "拾页内打开" : externalBrowser + " 打开") +
            (login == null ? "" : "\n使用「" + login + "」的登录状态") + "\n" + app.Url +
            "\n拖动排序，拖到左侧工作台可移动应用";
        var edit = Glyph("\xE712", "编辑 " + app.Name, () => AppDialog(app), 16)
            .Gap(0, list ? 0 : small ? 1 : 10, small ? 1 : 11, 0).Place(layer);
        edit.ToolTip = "编辑、移动或删除应用";
        if (small) edit.Width = edit.Height = 25;
        edit.HorizontalAlignment = HorizontalAlignment.Right;
        edit.VerticalAlignment = list ? VerticalAlignment.Center : VerticalAlignment.Top;
        drag.AddApp(layer, button, app);
        return layer;
    }

    static bool OpensInside(AppEntry app, OpenMode defaultMode) =>
        (app.OpenMode == OpenMode.Inherit ? defaultMode : app.OpenMode) == OpenMode.Internal;

    async Task OpenApp(AppEntry app)
    {
        try
        {
            if (!OpensInside(app, store.DefaultOpenMode)) { await OpenExternal(app); return; }
            RestoreWindow();
            if (Shade.IsVisible) { Toast("请先完成或取消当前操作，再打开应用。"); return; }
            if (board?.Id != app.BoardId) Dashboard(app.BoardId);
            OpenInside(app);
        }
        catch (Exception ex) { if (!closing) Toast(Explain(ex)); }
    }

    async Task OpenExternal(AppEntry app)
    {
        if (!opening.Add(app.Id)) return;
        var token = session.Token;
        try
        {
            if (registrationIssue != null) { ShowLaunchError(registrationIssue); return; }
            var key = store.Browser;
            var work = OpenUrl(key, app.Id, app.Url, token);
            if (await Task.WhenAny(work, Task.Delay(500, token)) != work && !token.IsCancellationRequested)
                Toast("正在连接 " + BrowserName(key) + "…");
            string action = await work;
            if (!token.IsCancellationRequested) Toast((action == "focused" ? "已切回「" : "已打开「") + app.Name + "」");
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            if (!token.IsCancellationRequested) ShowLaunchError(Explain(e));
        }
        finally { if (!token.IsCancellationRequested) opening.Remove(app.Id); }
    }

    void ShowLaunchError(string message)
    {
        if (!IsVisible || WindowState == WindowState.Minimized) RestoreWindow();
        if (Shade.Visibility == Visibility.Visible) Toast(message);
        else Settings(message);
    }
}
