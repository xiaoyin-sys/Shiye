using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Wpf;
using Shiye.Core;
using static Shiye.Ui;

namespace Shiye;

public partial class MainWindow
{
    // BoardId controls tab visibility. LoginBoardId selects the WebView2 profile.
    sealed class WebTab(AppEntry app, WebTab? opener = null)
    {
        public AppEntry App = app;
        public readonly WebTab? Opener = opener;
        public readonly Grid Host = new() { Background = Brushes.White };
        public WebView2CompositionControl? View;
        public string Caption = opener == null ? app.Name : "新页面";
        public bool Loading = true;
        public bool Failed;
        public bool CanRetryNavigation;
        public Uri? FailedUri;
        public bool Closed;
    }

    readonly List<WebTab> tabs = [];
    WebTab? activeTab;
    internal WebView2CompositionControl? ActiveWebView => activeTab?.View;
    internal int WebTabCount(string boardId) => tabs.Count(t => t.App.BoardId == boardId);
    IEnumerable<WebTab> BoardTabs => tabs.Where(t => t.App.BoardId == board?.Id);

    void ShowBoardHome()
    {
        foreach (var tab in BoardTabs.Where(t => t.Opener == null))
        {
            var current = entries.FirstOrDefault(e => e.Id == tab.App.Id && e.Url == tab.App.Url &&
                e.LoginBoardId == tab.App.LoginBoardId);
            if (current == null) continue;
            tab.App = current;
            tab.Caption = current.Name;
        }
        Surface.Margin = new(0, board == null ? 0 : 46, 0, 0);
        SelectTab(null);
    }

    void OpenInside(AppEntry app)
    {
        var match = BoardTabs.FirstOrDefault(t => t.Opener == null && t.App.Id == app.Id &&
            t.App.Url == app.Url && t.App.LoginBoardId == app.LoginBoardId);
        if (match != null) { SelectTab(match); return; }
        var tab = AddTab(app);
        _ = InitializePage(tab);
    }

    WebTab AddTab(AppEntry app, WebTab? opener = null)
    {
        var tab = new WebTab(app, opener);
        tabs.Add(tab);
        tab.Host.Place(WebPages);
        tab.Host.Visibility = Visibility.Collapsed;
        if (board?.Id == app.BoardId && (opener == null || activeTab == opener)) SelectTab(tab);
        else if (board?.Id == app.BoardId) DrawTabs();
        return tab;
    }

    void SelectTab(WebTab? tab)
    {
        if (tab != null && (tab.Closed || tab.App.BoardId != board?.Id)) return;
        if (activeTab != null) activeTab.Host.Visibility = Visibility.Collapsed;
        activeTab = tab;
        Surface.Visibility = tab == null ? Visibility.Visible : Visibility.Collapsed;
        WebPanel.Visibility = tab == null ? Visibility.Collapsed : Visibility.Visible;
        DrawTabs();
        if (tab != null)
        {
            tab.Host.Visibility = Visibility.Visible;
            ShowNavigation(tab);
            FocusPage(tab);
        }
        else { updateNavigation = null; NavigationBar.Content = null; }
    }

    void FocusPage(WebTab tab) => Dispatcher.InvokeAsync(() =>
    {
        if (activeTab == tab && !Shade.IsVisible && !tab.Closed && !tab.Failed && tab.View?.IsVisible == true)
            tab.View.Focus();
    });

    void DrawTabs()
    {
        if (board == null)
        {
            TabStrip.Content = null;
            WindowHeader.Background = Brushes.Transparent;
            return;
        }
        WindowHeader.Background = Paint("#EFF0F8");
        var header = Columns(152, 0, -1);
        TabStrip.Content = header;
        var brand = ((FrameworkElement)Product(27)).Gap(22).Cell(header, 0);
        brand.IsHitTestVisible = false;
        var homeContent = Row();
        Symbol("\xE80F", 15, activeTab == null ? Accent : Muted).Place(homeContent);
        Text("工作台", 14, activeTab == null ? Accent : Ink, true).Gap(7).Place(homeContent);
        var home = Ui.Button(homeContent, () => SelectTab(null)).Label("工作台首页").Gap(0, 0, 6).Cell(header, 1);
        home.Height = 34;
        home.ToolTip = "回到「" + board.Name + "」";
        if (activeTab == null) home.Background = Brushes.White;
        var area = Columns(0, -1, 0).Cell(header, 2);
        var row = Row();
        var strip = new ScrollViewer
        {
            Content = row, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden
        }.Cell(area, 1);
        var left = Glyph("\xE76B", "向左滚动标签", () => strip.ScrollToHorizontalOffset(strip.HorizontalOffset - 175), 12).Cell(area, 0);
        var right = Glyph("\xE76C", "向右滚动标签", () => strip.ScrollToHorizontalOffset(strip.HorizontalOffset + 175), 12).Cell(area, 2);
        left.Visibility = right.Visibility = Visibility.Collapsed;
        strip.ScrollChanged += (_, _) =>
        {
            left.Visibility = right.Visibility = strip.ExtentWidth > area.ActualWidth + 1 ? Visibility.Visible : Visibility.Collapsed;
            left.IsEnabled = strip.HorizontalOffset > 0;
            right.IsEnabled = strip.HorizontalOffset < strip.ScrollableWidth;
        };
        strip.PreviewMouseWheel += (_, e) =>
        {
            strip.ScrollToHorizontalOffset(strip.HorizontalOffset - e.Delta);
            e.Handled = true;
        };
        foreach (var tab in BoardTabs)
        {
            var item = Columns(-1, 29);
            bool selected = activeTab == tab;
            var card = Box(item, selected ? "White" : "#E6E8F4", 8).Gap(0, 0, 5).Place(row);
            card.Height = 34; card.Width = 170;
            var label = Columns(23, -1);
            Art.Tile(tab.Opener == null ? tab.App.Icon : "globe", 22).Cell(label, 0);
            Text(tab.Caption, 13, selected ? Accent : Ink, selected).Gap(6).Cell(label, 1);
            var pick = Ui.Button(label, () => SelectTab(tab)).Label("切换标签 " + tab.Caption).Cell(item, 0);
            pick.ToolTip = tab.Caption;
            pick.Padding = new(8, 0, 3, 0);
            pick.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var close = Glyph("\xE711", "关闭标签 " + tab.Caption, () => ClosePage(tab), 10).Gap(0, 0, 4).Cell(item, 1);
            close.Width = close.Height = 24;
            card.MouseDown += (_, e) =>
            {
                if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; ClosePage(tab); }
            };
            if (selected) card.Loaded += (_, _) => card.BringIntoView();
        }
    }

    void ClosePage(WebTab tab)
    {
        if (tab.Closed) return;
        var all = BoardTabs.ToList();
        int index = all.IndexOf(tab);
        ReleasePage(tab);
        if (activeTab == tab)
        {
            var next = tab.Opener is { Closed: false } ? tab.Opener :
                all.ElementAtOrDefault(index + 1) ?? all.ElementAtOrDefault(index - 1);
            SelectTab(next);
        }
        else if (index >= 0) DrawTabs();
    }

    void ReleasePage(WebTab tab)
    {
        tab.Closed = true;
        tabs.Remove(tab);
        WebPages.Children.Remove(tab.Host);
        DetachView(tab);
    }

    static void DetachView(WebTab tab)
    {
        var view = tab.View;
        tab.View = null;
        tab.Host.Children.Clear();
        try { view?.Dispose(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }

    IEnumerable<WebTab> PagesAffectedByDeletion(string boardId) =>
        tabs.Where(t => t.App.BoardId == boardId || t.App.LoginBoardId == boardId);

    void CloseBoardPages(string boardId)
    {
        foreach (var tab in PagesAffectedByDeletion(boardId).ToList()) ReleasePage(tab);
        if (sessionHosts.Remove(boardId, out var host)) CloseSessionHost(host);
    }

    void CloseAllPages()
    {
        foreach (var tab in tabs.ToList()) ReleasePage(tab);
        foreach (var host in sessionHosts.Values.ToList()) CloseSessionHost(host);
        sessionHosts.Clear();
        activeTab = null;
        updateNavigation = null;
        WebPanel.Visibility = Visibility.Collapsed;
        NavigationBar.Content = TabStrip.Content = null;
        WindowHeader.Background = Brushes.Transparent;
        Surface.Margin = new(0);
        Surface.Visibility = Visibility.Visible;
    }

    string PageExitWarning() => tabs.Count > 0
        ? $"将关闭拾页内的 {tabs.Count} 个标签页，请先保存未完成的内容。" : "";

    internal bool CanExitWithPages()
    {
        if (tabs.Count == 0 || preview) return true;
        RestoreWindow();
        return MessageBox.Show(this, PageExitWarning() + "\n确定退出拾页吗？", "退出程序",
            MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;
    }

    bool HandleWebKeys(KeyEventArgs e)
    {
        if (board != null && e.Key == Key.Tab && Keyboard.Modifiers is ModifierKeys.Control
            or (ModifierKeys.Control | ModifierKeys.Shift))
        {
            var pages = BoardTabs.ToList();
            if (pages.Count == 0) return false;
            int delta = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1;
            int current = activeTab == null ? 0 : pages.IndexOf(activeTab) + 1;
            int next = (current + delta + pages.Count + 1) % (pages.Count + 1);
            SelectTab(next == 0 ? null : pages[next - 1]);
            e.Handled = true;
            return true;
        }
        if (activeTab == null) return false;
        if (e.Key == Key.W && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            var page = activeTab;
            if (!e.IsRepeat) Dispatcher.InvokeAsync(() => ClosePage(page));
        }
        // Other accelerators, including Ctrl+F, belong to the active website.
        return true;
    }
}
