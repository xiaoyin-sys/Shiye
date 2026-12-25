using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Shiye.Browser;
using Shiye.Core;
using static Shiye.Ui;

namespace Shiye;

public partial class MainWindow : Window
{
    readonly LocalStore store;
    readonly BrowserService browser;
    readonly bool preview;
    readonly Func<string?> chooseIcon;
    readonly DispatcherTimer notification = new() { Interval = TimeSpan.FromSeconds(3.6) };
    readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    CancellationTokenSource session = new();
    string? registrationIssue;
    bool closing, initialized;
    WindowState restoreState = WindowState.Normal;
    internal Func<string, string, string, CancellationToken, Task<string>> OpenUrl { get; init; }
    TextBox? search;
    Button? defaultAction, pageAction;
    Action? updateBrowser;
    Action? updateSettings;
    Board? board;
    IReadOnlyList<AppEntry> entries = [];
    readonly HashSet<string> opening = [];

    public MainWindow(LocalStore store, BrowserService browser, bool preview = false, Func<string?>? chooseIcon = null)
    {
        this.store = store; this.browser = browser; this.preview = preview;
        this.chooseIcon = chooseIcon ?? ChooseIconFile;
        OpenUrl = browser.OpenAsync;
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 32);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 32);
        notification.Tick += (_, _) => { Notice.Visibility = Visibility.Collapsed; notification.Stop(); };
        statusTimer.Tick += (_, _) => { updateBrowser?.Invoke(); updateSettings?.Invoke(); };
        Loaded += (_, _) =>
        {
            if (initialized) return;
            initialized = true;
            if (!preview) TryRegister();
            if (!preview) hotkeys = new GlobalHotkeys(this, ShortcutTriggered);
            else hotkeys = PreviewHotkeys?.Invoke(ShortcutTriggered);
            if (store.TryResume()) { Dashboard(); CleanDeletedProfiles(); }
            else Account();
            statusTimer.Start();
        };
        Closed += (_, _) =>
        {
            closing = true; notification.Stop(); statusTimer.Stop();
            CloseAllPages();
            hotkeys?.Dispose();
            session.Cancel(); session.Dispose(); browser.Dispose(); store.Dispose();
        };
    }

    void TryRegister()
    {
        try { browser.Register(); registrationIssue = null; }
        catch (Exception e) { registrationIssue = e.Message; }
    }

    void Minimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void CloseWindow(object sender, RoutedEventArgs e) => Close();
    internal void RestoreWindow()
    {
        if (closing) return;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = restoreState;
        if (!preview) Activate();
    }
    void DragTitle(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.LeftButton != MouseButtonState.Pressed) return;
        if (e.ClickCount == 2) Maximize(sender, e);
        else DragMove();
    }
    void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState != WindowState.Minimized) restoreState = WindowState;
        if (SizeButton == null) return;
        bool full = WindowState == WindowState.Maximized;
        Shell.Margin = full ? new Thickness(SystemParameters.WindowResizeBorderThickness.Left + 4) : new Thickness(0);
        SizeButton.Content = full ? "\xE923" : "\xE922";
        SizeButton.ToolTip = full ? "还原" : "最大化";
    }
    void OnKeys(object sender, KeyEventArgs e)
    {
        if (transferring || clearingPasswords || switchingProxy) { e.Handled = true; return; }
        if (RecordShortcut(e)) return;
        if (Mouse.Captured is Button { Tag: Board or AppEntry } row)
        {
            if (e.Key == Key.Escape) row.ReleaseMouseCapture();
            e.Handled = true;
            return;
        }
        var modal = Shade.Visibility == Visibility.Visible;
        if (!modal && HandleWebKeys(e)) return;
        if (e.Key == Key.Escape)
        {
            if (e.OriginalSource is ComboBox { IsDropDownOpen: true }) return;
            if (modal) Dismiss();
            else search?.Clear();
            e.Handled = true;
        }
        else if (!modal && Keyboard.Modifiers == ModifierKeys.Control && search != null)
        {
            if (e.Key == Key.K || e.Key == Key.F) { search.Focus(); search.SelectAll(); e.Handled = true; }
            else if (e.Key == Key.N && board != null) { AppDialog(); e.Handled = true; }
        }
        else if (e.Key == Key.Return && Keyboard.FocusedElement is TextBox or PasswordBox)
        {
            if (defaultAction is { IsEnabled: true } button)
            {
                e.Handled = true;
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            }
        }
    }
    void Toast(string text)
    {
        notification.Stop(); NoticeText.Text = text; Notice.Visibility = Visibility.Visible; notification.Start();
    }
    void FocusLater(Control control)
    {
        Dispatcher.InvokeAsync(() => { if (control.IsVisible) Keyboard.Focus(control); }, DispatcherPriority.Input);
    }
    static string Explain(Exception ex) =>
        ex is ArgumentException or InvalidOperationException ? ex.Message : "操作未完成，请检查本机文件权限和存储空间后再试。";
    static TextBlock ErrorLine(Panel panel)
    {
        var error = Paragraph("", 13, "#BE354C").Place(panel, 8);
        error.Visibility = Visibility.Collapsed;
        return error;
    }
    static void Fail(TextBlock error, string text)
    {
        error.Text = text;
        error.Visibility = Visibility.Visible;
        error.BringIntoView();
    }
    static void EnablePasswordHint(PasswordBox password, string hint)
    {
        password.Tag = hint;
        password.PasswordChanged += (_, _) =>
        {
            using var value = password.SecurePassword;
            password.Tag = value.Length > 0 ? null : hint;
        };
    }

    void Account()
    {
        Dragging = null;
        reorderCards = null;
        boardNames = new Dictionary<string, string>();
        wallpaper = null;
        wallpaperBrush = null;
        SyncHotkeys(signedIn: false);
        search = null; updateBrowser = null; defaultAction = pageAction = null; board = null; entries = [];
        bool first = !store.HasAccount;
        var grid = Columns(-.46, -.54);
        var artBackground = new LinearGradientBrush();
        artBackground.StartPoint = new(0, 0); artBackground.EndPoint = new(.82, 1);
        artBackground.GradientStops.Add(new(Color.FromRgb(248, 248, 255), 0));
        artBackground.GradientStops.Add(new(Color.FromRgb(223, 219, 255), .56));
        artBackground.GradientStops.Add(new(Color.FromRgb(234, 236, 255), 1));
        var left = new Grid { Background = artBackground }.Cell(grid, 0);
        var brand = Product(36);
        ((FrameworkElement)brand).HorizontalAlignment = HorizontalAlignment.Left;
        ((FrameworkElement)brand).VerticalAlignment = VerticalAlignment.Top;
        ((FrameworkElement)brand).Gap(32, 30).Place(left);
        var banner = new StackPanel { Width = 416 };
        Art.Orbit(416).Place(banner);
        var heading = Text("常用应用，一处直达", 28, Ink, true).Place(banner, 16);
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        Text("按工作场景整理应用，随时切回原来的页面。", 15, "#555D80").Place(banner, 13).HorizontalAlignment = HorizontalAlignment.Center;
        new Viewbox
        {
            Child = banner,
            MaxWidth = 450,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new(14, 78, 14, 44)
        }.Place(left);

        var scroll = new ScrollViewer { Margin = new Thickness(0, 42, 0, 10), VerticalContentAlignment = VerticalAlignment.Center }.Cell(grid, 1);
        var panel = new StackPanel { MaxWidth = 366, Margin = new Thickness(34, 12, 34, 18), VerticalAlignment = VerticalAlignment.Center };
        scroll.Content = panel;
        Text(first ? "创建本地账号" : "欢迎回来", 28, Ink, true).Place(panel);
        Paragraph(first ? "账号与工作台数据仅保存在这台电脑上。" : "登录拾页，继续使用你的工作台。", 14).Place(panel, 8);
        Text("用户名", 14, Ink, true).Place(panel, 26);
        var name = Field("用户名", "输入用户名", 32, store.Username ?? "").Place(panel, 8);
        Text("密码", 14, Ink, true).Place(panel, 17);
        var password = new PasswordBox { MaxLength = 128 }.Label("密码").Place(panel, 8);
        EnablePasswordHint(password, first ? "至少 8 个字符" : "输入密码");
        PasswordBox? confirm = null;
        if (first)
        {
            Text("确认密码", 14, Ink, true).Place(panel, 17);
            confirm = new PasswordBox { MaxLength = 128 }.Label("确认密码").Place(panel, 8);
            EnablePasswordHint(confirm, "再次输入密码");
        }
        var remember = new CheckBox { Content = "记住登录", ToolTip = "仅在当前 Windows 账号中自动登录，主动退出后失效" }.Place(panel, 19);
        var error = ErrorLine(panel);
        string caption = first ? "创建账号并进入" : "登 录";
        var submit = new Button { Content = caption }.Place(panel, 22);
        submit.SetResourceReference(StyleProperty, "Primary");
        submit.Click += async (_, _) => await SubmitAsync();
        submit.Height = 46;
        defaultAction = submit;
        if (first)
        {
            var note = Row().Place(panel, 15);
            Symbol("\xE72E", 13, Subtle).Place(note);
            Text("暂不支持找回密码，请妥善保管。", 12, Muted).Gap(6).Place(note);
        }
        Surface.Content = grid;
        FocusLater(first ? name : password);

        async Task SubmitAsync()
        {
            if (!panel.IsEnabled) return;
            string user = name.Text.Trim(), secret = password.Password;
            bool persist = remember.IsChecked == true;
            if (user.Length == 0) { Fail(error, "请输入用户名。"); name.Focus(); return; }
            if (secret.Length < 8 && first) { Fail(error, "密码至少需要 8 个字符。"); password.Focus(); return; }
            if (first && secret != confirm!.Password) { Fail(error, "两次输入的密码不一致。"); confirm.Focus(); return; }
            panel.IsEnabled = false; error.Visibility = Visibility.Collapsed; submit.Content = "请稍候…";
            try
            {
                bool ok = await Task.Run(() =>
                {
                    if (!first) return store.Login(user, secret, persist);
                    store.Register(user, secret, persist); return true;
                });
                if (closing) return;
                if (!ok) { Fail(error, "用户名或密码不正确，请重新输入。"); password.Clear(); FocusLater(password); return; }
                password.Clear(); confirm?.Clear();
                defaultAction = null;
                Dashboard();
                CleanDeletedProfiles();
            }
            catch (Exception ex) { Fail(error, Explain(ex)); }
            finally { panel.IsEnabled = true; submit.Content = caption; }
        }
    }

    void Logout()
    {
        try
        {
            store.Logout();
            CloseAllPages();
            session.Cancel(); session.Dispose(); session = new();
            opening.Clear();
            Dismiss();
            Account();
        }
        catch (Exception ex) { Toast(Explain(ex)); }
    }
}
