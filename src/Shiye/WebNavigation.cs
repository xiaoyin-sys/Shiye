using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using static Shiye.Ui;

namespace Shiye;

public partial class MainWindow
{
    // One environment, one persistent WebView2 profile per board. Never use the
    // default browser profile, even when the runtime cannot create a named one.
    Task<CoreWebView2Environment>? webEnvironment;
    readonly Dictionary<string, CoreWebView2CompositionController?> sessionHosts = [];
    string WebRoot => Path.Combine(store.DataDirectory, "WebView2");
    readonly HashSet<string> cleaning = [];

    Task<CoreWebView2Environment> EnvironmentForPages()
    {
        if (webEnvironment == null || webEnvironment.IsFaulted || webEnvironment.IsCanceled)
            webEnvironment = CoreWebView2Environment.CreateAsync(userDataFolder: WebRoot);
        return webEnvironment;
    }

    static CoreWebView2ControllerOptions ProfileOptions(CoreWebView2Environment env, string id)
    {
        if (!Guid.TryParseExact(id, "N", out _)) throw new InvalidDataException("工作台标识无效。");
        var options = env.CreateCoreWebView2ControllerOptions();
        options.ProfileName = "Shiye_" + id;
        return options;
    }

    // Closing the final tab of a profile can discard its session-only cookies,
    // even while another workspace is open. Keep a blank, invisible controller
    // for each visited profile until deletion, logout or exit. Never load a URL.
    async Task KeepBrowserSession(CoreWebView2Environment env, string id)
    {
        if (!sessionHosts.TryAdd(id, null)) return;
        var token = session.Token;
        CoreWebView2CompositionController? pending = null;
        try
        {
            var options = ProfileOptions(env, id);
            pending = await env.CreateCoreWebView2CompositionControllerAsync(new WindowInteropHelper(this).Handle, options);
            if (closing || token.IsCancellationRequested || webEnvironment?.IsCompletedSuccessfully != true ||
                webEnvironment.Result != env || !sessionHosts.ContainsKey(id)) return;
            pending.IsVisible = false;
            var host = pending;
            host.CoreWebView2.ProcessFailed += (_, args) =>
            {
                if (sessionHosts.GetValueOrDefault(id) != host ||
                    args.ProcessFailedKind != CoreWebView2ProcessFailedKind.BrowserProcessExited) return;
                sessionHosts.Remove(id);
                if (webEnvironment?.IsCompletedSuccessfully == true && webEnvironment.Result == env) webEnvironment = null;
            };
            sessionHosts[id] = host;
            pending = null;
            await host.CoreWebView2.TrySuspendAsync();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            if (preview) Console.Error.WriteLine(ex);
        }
        finally
        {
            if (!token.IsCancellationRequested && sessionHosts.GetValueOrDefault(id) == null) sessionHosts.Remove(id);
            CloseSessionHost(pending);
        }
    }

    static void CloseSessionHost(CoreWebView2CompositionController? host)
    {
        try { host?.Close(); }
        catch (Exception ex) { Debug.WriteLine(ex); }
    }

    void CleanDeletedProfiles()
    {
        foreach (string id in store.PendingProfileDeletions())
            if (cleaning.Add(id)) _ = CleanProfile(id);
    }

    async Task CleanProfile(string id)
    {
        // Profile deletion may have to run on the next start after an interruption.
        // The supported API also handles locked files and deferred disk cleanup.
        try
        {
            if (Directory.Exists(WebRoot) || webEnvironment != null)
            {
                var env = await EnvironmentForPages();
                if (closing) return;
                var options = ProfileOptions(env, id);
                var controller = await env.CreateCoreWebView2CompositionControllerAsync(new WindowInteropHelper(this).Handle, options);
                try
                {
                    controller.IsVisible = false;
                    var profile = controller.CoreWebView2.Profile;
                    if (!string.Equals(profile.ProfileName, options.ProfileName, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("工作台资料不匹配。");
                    profile.Delete();
                }
                finally
                {
                    try { controller.Close(); } catch (InvalidOperationException) { /* Profile.Delete closed it. */ }
                }
            }
            if (!closing) store.MarkProfileDeleted(id);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            if (preview) Console.Error.WriteLine(ex);
            if (!closing) Toast("工作台已删除，网站资料将在下次启动时重试清理。");
        }
        finally { cleaning.Remove(id); }
    }

    static bool AllowedPage(string value) =>
        value == "about:blank" || (Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme is "https" or "http" && uri.Host.Length > 0 && uri.UserInfo.Length == 0);

    async Task InitializePage(WebTab tab, CoreWebView2NewWindowRequestedEventArgs? popup = null)
    {
        if (closing || tab.Closed) return;
        tab.Loading = true;
        tab.Failed = false;
        tab.CanRetryNavigation = false;
        DetachView(tab);
        var loading = Text("正在打开网页…", 14, Muted).Place(tab.Host);
        loading.HorizontalAlignment = HorizontalAlignment.Center;
        try
        {
            var env = await EnvironmentForPages();
            if (closing || tab.Closed) return;
            var options = ProfileOptions(env, tab.App.LoginBoardId);
            var view = new WebView2CompositionControl();
            tab.View = view;
            tab.Host.Children.Insert(0, view);
            bool Current() => !closing && !tab.Closed && tab.View == view;
            await view.EnsureCoreWebView2Async(env, options);
            if (!Current()) return;
            var core = view.CoreWebView2;
            if (!string.Equals(core.Profile.ProfileName, options.ProfileName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("无法使用独立的网站资料。");
            _ = KeepBrowserSession(env, tab.App.LoginBoardId);
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsBuiltInErrorPageEnabled = false;
            core.LaunchingExternalUriScheme += (_, args) => args.Cancel = true;
            ulong currentNavigation = 0;
            core.NavigationStarting += (_, args) =>
            {
                if (!Current() || !AllowedPage(args.Uri))
                {
                    args.Cancel = true;
                    if (Current() && activeTab == tab) Toast("拾页只支持打开 HTTP 或 HTTPS 网页。");
                    return;
                }
                currentNavigation = args.NavigationId;
                tab.Loading = true;
                if (tab.Failed) ClearWebError(tab);
                RefreshNavigation(tab);
            };
            core.SourceChanged += (_, _) => { if (Current()) RefreshNavigation(tab); };
            core.HistoryChanged += (_, _) => { if (Current()) RefreshNavigation(tab); };
            core.NavigationCompleted += (_, args) =>
            {
                if (!Current() || args.NavigationId != currentNavigation) return;
                tab.Loading = false;
                tab.Host.Children.Remove(loading);
                // A 401 or 403 may be the site's login page or access request form.
                if (!args.IsSuccess && args.HttpStatusCode == 0 &&
                    args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                    PageFailure(tab, "无法打开网页", "请检查网络、公司内网连接或网站地址，稍后再试。", retryNavigation: true);
                RefreshNavigation(tab);
            };
            core.DocumentTitleChanged += (_, _) =>
            {
                if (!Current() || tab.Opener == null) return;
                string title = core.DocumentTitle.Trim();
                tab.Caption = title.Length == 0 ? "新页面" : title;
                if (board?.Id == tab.App.BoardId) DrawTabs();
            };
            core.WindowCloseRequested += (_, _) =>
                Dispatcher.InvokeAsync(() => { if (Current()) ClosePage(tab); });
            core.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                if (!Current() || !args.IsUserInitiated || !AllowedPage(args.Uri)) return;
                var deferral = args.GetDeferral();
                _ = CreatePopup(tab, args, deferral);
            };
            core.ProcessFailed += (_, args) =>
            {
                if (!Current() || args.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited
                    or CoreWebView2ProcessFailedKind.RenderProcessExited)) return;
                if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited &&
                    webEnvironment?.IsCompletedSuccessfully == true && webEnvironment.Result == env)
                    webEnvironment = null;
                PageFailure(tab, "网页进程已结束", "可以重新打开应用，尚未保存的内容可能已丢失。");
            };
            if (popup != null)
            {
                if (tab.Opener!.Closed) { ClosePage(tab); return; }
                popup.NewWindow = core;
            }
            else core.Navigate(tab.App.Url);
            RefreshNavigation(tab);
            FocusPage(tab);
        }
        catch (Exception ex)
        {
            if (closing || tab.Closed) return;
            Debug.WriteLine(ex);
            if (preview) Console.Error.WriteLine(ex);
            if (ex is WebView2RuntimeNotFoundException)
                PageFailure(tab, "需要安装 WebView2 运行时", "请从微软官网安装运行时，或使用外部浏览器访问。", true);
            else
                PageFailure(tab, "无法启动内置浏览器", "请检查 WebView2 运行时和本机数据目录权限，或使用外部浏览器访问。", true);
        }
    }

    async Task CreatePopup(WebTab opener, CoreWebView2NewWindowRequestedEventArgs args, CoreWebView2Deferral deferral)
    {
        try
        {
            // Complete the opener's callback on its STA, without re-entering WebView2.
            await System.Windows.Threading.Dispatcher.Yield();
            if (!opener.Closed && !closing) await InitializePage(AddTab(opener.App, opener), args);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            if (!closing && !opener.Closed) Toast("无法打开新页面，请重试。");
        }
        finally
        {
            try { deferral.Complete(); }
            catch (Exception ex) { Debug.WriteLine(ex); }
        }
    }

    static void ClearWebError(WebTab tab)
    {
        tab.Failed = false;
        tab.CanRetryNavigation = false;
        foreach (var child in tab.Host.Children.OfType<Border>().ToList()) tab.Host.Children.Remove(child);
        if (tab.View != null) tab.View.Visibility = Visibility.Visible;
    }

    void RetryPage(WebTab tab)
    {
        if (tab.Closed) return;
        if (tab.CanRetryNavigation && tab.View != null)
        {
            try { tab.View.CoreWebView2.Reload(); return; }
            catch (Exception ex) { Debug.WriteLine(ex); }
        }
        _ = InitializePage(tab);
    }

    void PageFailure(WebTab tab, string title, string detail, bool runtime = false, bool retryNavigation = false)
    {
        if (tab.Closed) return;
        tab.Failed = true;
        tab.CanRetryNavigation = retryNavigation;
        tab.Loading = false;
        var box = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, MaxWidth = 450
        };
        var overlay = Box(box, "White", 0);
        foreach (var child in tab.Host.Children.OfType<UIElement>().Where(c => c != tab.View).ToList())
            tab.Host.Children.Remove(child);
        if (tab.View != null) tab.View.Visibility = Visibility.Collapsed;
        overlay.Place(tab.Host);
        Text(title, 22, Ink, true).Place(box);
        Paragraph(detail, 14).Place(box, 12);
        var actions = Row().Place(box, 20);
        Ui.Button("重试", () => RetryPage(tab), "Primary").Place(actions);
        if (runtime)
        {
            Ui.Button("获取 WebView2", () =>
            {
                try { Process.Start(new ProcessStartInfo("https://developer.microsoft.com/microsoft-edge/webview2/") { UseShellExecute = true }); }
                catch { Toast("请在微软官网查找 WebView2 运行时。"); }
            }, "Outline").Gap(10).Place(actions);
        }
        RefreshNavigation(tab);
    }
}
