using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Shiye.Core;
using static Shiye.Ui;

namespace Shiye;

public partial class MainWindow
{
    Action? updateNavigation;

    void RefreshNavigation(WebTab tab)
    {
        if (tab == activeTab && !tab.Closed) updateNavigation?.Invoke();
    }

    void ShowNavigation(WebTab tab)
    {
        var toolbar = Columns(0, 0, 0, -1, 0, 0);
        var background = Box(toolbar, "White", 0);
        background.Padding = new(14, 7, 18, 7);
        background.BorderBrush = Paint(Line);
        background.BorderThickness = new(0, 0, 0, 1);
        NavigationBar.Content = background;
        void Navigate(Action action)
        {
            try { if (!tab.Closed) action(); }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                PageFailure(tab, "网页不可用", "请重试或在外部浏览器打开。");
            }
        }
        var back = Glyph("\xE72B", "后退", () => Navigate(() => tab.View?.CoreWebView2?.GoBack()), 15).Cell(toolbar, 0);
        var forward = Glyph("\xE72A", "前进", () => Navigate(() => tab.View?.CoreWebView2?.GoForward()), 15).Cell(toolbar, 1);
        var refresh = Glyph("\xE72C", "刷新", () => Navigate(() =>
        {
            if (tab.Failed) RetryPage(tab);
            else tab.View?.CoreWebView2?.Reload();
        }), 15).Cell(toolbar, 2);
        var address = Columns(22, -1);
        var location = Box(address, Paper, 8).Gap(9, 0, 14).Cell(toolbar, 3);
        location.Padding = new(8, 0, 12, 0);
        location.Height = 33;
        var icon = Symbol("\xE774", 14, Muted).Cell(address, 0);
        var host = Text("", 13, Ink).Gap(6).Cell(address, 1);
        string? sourceBoard = tab.App.ProfileBoardId == null ? null : boardNames.GetValueOrDefault(tab.App.LoginBoardId);
        var name = Text(sourceBoard == null ? board!.Name : $"登录 · {sourceBoard}",
            13, sourceBoard == null ? Muted : Accent, true).Gap(0, 0, 10).Cell(toolbar, 4);
        name.MaxWidth = 158;
        name.ToolTip = "当前工作台 · " + board!.Name +
            (sourceBoard == null ? "" : $"\n此标签页使用「{sourceBoard}」的网站登录状态");
        var content = Row();
        Symbol("\xE8A7", 14, Accent).Place(content);
        Text("在外部浏览器打开", 13, Accent, true).Gap(7).Place(content);
        var open = Ui.Button(content, () => ExternalChoices(tab)).Label("在外部浏览器打开").Cell(toolbar, 5);
        open.Padding = new(8, 6, 8, 6);
        open.ToolTip = "使用 " + BrowserName(store.Browser) + " 打开应用入口";
        updateNavigation = () =>
        {
            var core = tab.Failed && !tab.CanRetryNavigation ? null : tab.View?.CoreWebView2;
            string source = tab.Opener == null ? tab.App.Url : "about:blank";
            back.IsEnabled = forward.IsEnabled = false;
            refresh.IsEnabled = tab.Failed || !tab.Loading;
            if (core != null)
            {
                try
                {
                    back.IsEnabled = core.CanGoBack;
                    forward.IsEnabled = core.CanGoForward;
                    if (core.Source.Length > 0) source = core.Source;
                }
                catch (InvalidOperationException) { return; }
            }
            if (tab.Failed && tab.FailedUri != null) source = tab.FailedUri.AbsoluteUri;
            bool valid = Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
            host.Text = valid ? uri!.GetLeftPart(UriPartial.Authority) : "新页面";
            host.ToolTip = host.Text;
            icon.Text = tab.Loading ? "\xE823" : "\xE774";
        };
        updateNavigation();
    }

    void ExternalChoices(WebTab tab)
    {
        var app = tab.App;
        var saved = store.FindApp(app.Id);
        bool canSave = saved?.BoardId == app.BoardId && saved.Url == app.Url;
        Dialog("在外部浏览器打开", 492);
        Paragraph($"用 {BrowserName(store.Browser)} 打开「{app.Name}」的应用入口。原标签页会保留，内置页面的登录状态和表单内容不会转移。", 14).Place(Form, 14);
        Text(new Uri(app.Url).GetLeftPart(UriPartial.Authority), 13, Accent).Place(Form, 8);
        var error = ErrorLine(Form);
        Ui.Button("仅本次打开", () => Launch(false), "Primary").Place(Form, 22);
        if (canSave)
            Ui.Button("以后始终使用外部浏览器打开此应用", () => Launch(true), "Outline").Place(Form, 10);
        else
            Paragraph("原应用已移动、被删除或修改过网址，只能临时打开原入口。").Place(Form, 10);
        Ui.Button("取消", Dismiss).Place(Form, 8);
        void Launch(bool persist)
        {
            try
            {
                if (persist)
                {
                    store.SetAppOpenMode(app.Id, OpenMode.External);
                    // Rebuild cards with the new preference without losing the user's page.
                    var filter = search?.Text;
                    Dashboard(app.BoardId);
                    if (search != null && filter != null) search.Text = filter;
                    SelectTab(tab);
                }
                else Dismiss();
                _ = OpenExternal(app);
            }
            catch (Exception ex) { Fail(error, Explain(ex)); }
        }
    }
}
