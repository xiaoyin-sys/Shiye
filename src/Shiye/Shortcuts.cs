using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static Shiye.Ui;

namespace Shiye;

public partial class MainWindow
{
    const string Launcher = "launcher";
    internal Func<Action<string>, IGlobalHotkeys>? PreviewHotkeys { get; init; }
    IGlobalHotkeys? hotkeys;
    readonly Dictionary<string, string> registered = new();
    Action<string?>? recordShortcut;
    bool signedIn;

    void SyncHotkeys(bool signedIn)
    {
        this.signedIn = signedIn;
        if (hotkeys == null) return;
        if (!signedIn)
        {
            hotkeys.ClearApps();
            registered.Clear();
        }
        var saved = signedIn ? new Dictionary<string, string>(store.GetAppHotkeys()) : new();
        if (store.LauncherHotkey is { } launch) saved[Launcher] = launch;
        foreach (var target in registered.Keys.Except(saved.Keys).ToArray()) Register(target, null);
        bool failed = false;
        foreach (var (target, shortcut) in saved)
        {
            if (registered.GetValueOrDefault(target) == shortcut) continue;
            try { Register(target, shortcut); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { failed = true; }
        }
        if (failed) Toast("有快捷键未能启用，请在「快捷键设置」中更换组合。");
    }

    void Register(string target, string? shortcut)
    {
        if (hotkeys == null) throw new InvalidOperationException("快捷键服务不可用。");
        hotkeys.Set(target, shortcut);
        if (shortcut == null) registered.Remove(target);
        else registered[target] = shortcut;
    }

    void SaveShortcut(string target, string? shortcut)
    {
        var original = registered.GetValueOrDefault(target);
        Register(target, shortcut);
        try
        {
            if (target == Launcher) store.LauncherHotkey = shortcut;
            else store.SetAppHotkey(target, shortcut);
        }
        catch
        {
            Register(target, original);
            throw;
        }
    }

    void ShortcutTriggered(string target)
    {
        if (closing || !registered.TryGetValue(target, out var shortcut)) return;
        // Windows routes an already registered combination through WM_HOTKEY,
        // even when the shortcut editor itself has focus.
        if (recordShortcut != null && IsActive && IsVisible)
        {
            recordShortcut(shortcut);
            return;
        }
        if (target == Launcher) { RestoreWindow(); return; }
        if (!signedIn) return;
        try
        {
            if (store.FindApp(target) is { } app) _ = OpenApp(app);
            else Register(target, null);
        }
        catch (Exception ex) { RestoreWindow(); Toast(Explain(ex)); }
    }

    bool RecordShortcut(KeyEventArgs e)
    {
        if (recordShortcut == null) return false;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Escape or Key.Tab or Key.Enter or Key.Space or Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return false;
        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.None || (modifiers == ModifierKeys.Alt && key == Key.F4)) return false;
        e.Handled = true;
        if (!e.IsRepeat) recordShortcut(GlobalHotkeys.FromKey(key, modifiers));
        return true;
    }

    void ShortcutSettings(string filter = "")
    {
        Dialog("快捷键设置", 548);
        Paragraph("拾页运行时，即使隐藏到系统托盘，也可以使用全局快捷键。").Place(Form, 8);
        var bindings = store.GetAppHotkeys();
        var targets = store.GetShortcutTargets();
        void AddRow(Panel panel, string id, string name, string note, string? value)
        {
            bool unavailable = value != null && registered.GetValueOrDefault(id) != value;
            var row = Columns(-1, 0).Place(panel, 10);
            var labels = new StackPanel().Gap(0, 0, 10).Cell(row, 0);
            Text(name, 14, Ink, true).Place(labels).ToolTip = name;
            Text(unavailable ? "未生效 · 请重新设置" : note, 12, unavailable ? "#BD354E" : Muted).Place(labels, 3);
            var button = Ui.Button(value ?? "设置快捷键", () =>
                EditShortcut(id, name, note, value, filter), "Outline").Label("设置快捷键 " + name).Cell(row, 1);
            button.Height = 36;
            button.MinWidth = 112;
            button.Foreground = Paint(Accent);
            button.FontSize = 13;
        }
        var launcher = new StackPanel { Margin = new(15, 4, 15, 14) };
        Box(launcher, "#F4F3FF").Place(Form, 18);
        AddRow(launcher, Launcher, "显示拾页", "将工作台窗口切到前台", store.LauncherHotkey);
        var header = Columns(-1, 214).Place(Form, 22);
        Text("应用快捷键", 15, Ink, true).Cell(header, 0);
        var searchBox = Field("筛选快捷键", "搜索应用或工作台", 60, filter).Cell(header, 1);
        searchBox.Height = 36; searchBox.FontSize = 13;
        var apps = new StackPanel();
        new ScrollViewer { Content = apps, MaxHeight = 255 }.Place(Form, 6);
        void Filter()
        {
            filter = searchBox.Text;
            var query = filter.Trim();
            apps.Children.Clear();
            foreach (var entry in targets)
            {
                if (!entry.AppName.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !entry.BoardName.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                if (apps.Children.Count > 0) Box(null, Line, 0).Place(apps, 10).Height = 1;
                AddRow(apps, entry.AppId, entry.AppName, entry.BoardName, bindings.GetValueOrDefault(entry.AppId));
            }
            if (apps.Children.Count == 0)
                Paragraph(targets.Count == 0 ? "添加应用后，就能在这里为它设置快捷键。" : "没有找到匹配的应用。").Place(apps, 12);
        }
        searchBox.TextChanged += (_, _) => Filter();
        Filter();
        var done = Ui.Button("完成", Dismiss, "Primary");
        done.HorizontalAlignment = HorizontalAlignment.Right;
        done.MinWidth = 88;
        DialogFooter.Content = done;
    }

    sealed record KeyOption(Key Value, string Name);

    void EditShortcut(string target, string name, string note, string? original, string filter)
    {
        Dialog("设置快捷键", 494);
        Text(target == Launcher ? name : $"打开「{name}」 · {note}", 15, Ink, true).Place(Form, 16);
        Paragraph("直接按下组合键，或在下方选择。请至少包含 Ctrl 或 Alt。").Place(Form, 8);
        var previewKey = Text("", 22, Accent, true);
        previewKey.HorizontalAlignment = HorizontalAlignment.Center;
        Box(previewKey, "#F4F3FF").Place(Form, 18).Height = 72;
        var options = Columns(-1, -1, -1, 32, 105).Place(Form, 16);
        var ctrl = new CheckBox { Content = "Ctrl", VerticalAlignment = VerticalAlignment.Center }.Label("Ctrl").Cell(options, 0);
        var alt = new CheckBox { Content = "Alt", VerticalAlignment = VerticalAlignment.Center }.Label("Alt").Cell(options, 1);
        var shift = new CheckBox { Content = "Shift", VerticalAlignment = VerticalAlignment.Center }.Label("Shift").Cell(options, 2);
        Text("+", 18, Muted).Cell(options, 3);
        var choices = Enum.GetValues<Key>().Distinct()
            .Where(k => GlobalHotkeys.FromKey(k, ModifierKeys.Control | ModifierKeys.Alt) != null)
            .Select(k => new KeyOption(k, k is >= Key.D0 and <= Key.D9 ? k.ToString()[1..] : k.ToString())).ToArray();
        var main = new ComboBox
        {
            ItemsSource = choices, DisplayMemberPath = nameof(KeyOption.Name), SelectedValuePath = nameof(KeyOption.Value)
        }.Label("主键").Cell(options, 4);
        Paragraph("可选字母、数字或 F1 至 F11。请避开其他程序常用的组合键。", 12).Place(Form, 12);
        var error = ErrorLine(Form);
        string? pending = null;
        void Refresh()
        {
            var modifiers = (ctrl.IsChecked == true ? ModifierKeys.Control : 0) |
                            (alt.IsChecked == true ? ModifierKeys.Alt : 0) |
                            (shift.IsChecked == true ? ModifierKeys.Shift : 0);
            pending = main.SelectedValue is Key selected ? GlobalHotkeys.FromKey(selected, modifiers) : null;
            previewKey.Text = pending?.Replace("+", " + ") ?? "请选择组合键";
            error.Visibility = Visibility.Collapsed;
        }
        void Capture(string? chord)
        {
            if (chord == null)
            {
                main.SelectedIndex = -1;
                Refresh();
                Fail(error, "此组合不可用，请改用其他快捷键。");
                return;
            }
            string[] parts = chord.Split('+');
            ctrl.IsChecked = parts.Contains("Ctrl");
            alt.IsChecked = parts.Contains("Alt");
            shift.IsChecked = parts.Contains("Shift");
            main.SelectedItem = choices.FirstOrDefault(item => item.Name == parts[^1]);
            Refresh();
        }
        foreach (var modifier in new[] { ctrl, alt, shift }) modifier.Click += (_, _) => Refresh();
        main.SelectionChanged += (_, _) => Refresh();
        if (original != null) Capture(original);
        else { ctrl.IsChecked = alt.IsChecked = true; Refresh(); }
        recordShortcut = Capture;

        void Save(string? value)
        {
            try
            {
                SaveShortcut(target, value);
                ShortcutSettings(filter);
                Toast(value == null ? "已清除快捷键" : "快捷键已保存");
            }
            catch (Exception ex) { Fail(error, Explain(ex)); }
        }
        var footer = Columns(-1, 0, 0);
        DialogFooter.Content = footer;
        if (original != null)
        {
            var clear = Ui.Button("清除快捷键", () => Save(null)).Cell(footer, 0);
            clear.HorizontalAlignment = HorizontalAlignment.Left;
            clear.Foreground = Paint("#BD354E");
        }
        Ui.Button("取消", () => ShortcutSettings(filter), "Outline").Gap(0, 0, 10).Cell(footer, 1).Width = 80;
        var save = Ui.Button("保存快捷键", () =>
        {
            if (pending == null) { Fail(error, "请先选择可用的组合键。"); return; }
            Save(pending);
        }, "Primary").Cell(footer, 2);
        FocusLater(save);
    }
}
