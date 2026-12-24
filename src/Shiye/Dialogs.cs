using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Shiye.Core;
using static Shiye.Ui;

namespace Shiye;

public partial class MainWindow
{
    IInputElement? previousFocus;
    void Dialog(string title, double width = 466)
    {
        recordShortcut = null;
        if (Shade.Visibility != Visibility.Visible) previousFocus = Keyboard.FocusedElement;
        updateSettings = null;
        defaultAction = null;
        Form.Children.Clear();
        DialogFooter.Content = null;
        PanelBox.Width = width;
        Surface.IsEnabled = false;
        Shade.Visibility = Visibility.Visible;
        Notice.Visibility = Visibility.Collapsed;
        var heading = Columns(-1, 0).Place(Form);
        Text(title, 21, Ink, true).Cell(heading, 0);
        var close = Glyph("\xE711", "关闭对话框", Dismiss, 14).Cell(heading, 1);
        ModalScroll.ScrollToHome();
        close.Focus();
    }
    void Dismiss()
    {
        recordShortcut = null;
        defaultAction = pageAction;
        updateSettings = null;
        Shade.Visibility = Visibility.Collapsed;
        Surface.IsEnabled = true;
        Form.Children.Clear();
        DialogFooter.Content = null;
        if (previousFocus != null) Keyboard.Focus(previousFocus);
        previousFocus = null;
    }
    Button Actions(string primary, Action action, Action? remove = null)
    {
        var row = Columns(-1, 0, 0);
        DialogFooter.Content = row;
        if (remove != null)
        {
            var del = Ui.Button("删除", remove).Cell(row, 0);
            del.Foreground = Paint("#C63F55"); del.HorizontalAlignment = HorizontalAlignment.Left;
        }
        Ui.Button("取消", Dismiss, "Outline").Gap(0, 0, 10).Cell(row, 1).Width = 82;
        var submit = Ui.Button(primary, action, "Primary").Cell(row, 2);
        submit.MinWidth = 90; submit.Height = 40;
        defaultAction = submit;
        return submit;
    }
    void Confirm(string title, string body, string label, Action action)
    {
        Dialog(title, 416);
        Paragraph(body, 14).Place(Form, 16);
        var error = ErrorLine(Form);
        var button = Actions(label, () =>
        {
            try { action(); }
            catch (Exception ex) { Fail(error, Explain(ex)); }
        });
        if (label == "确认删除") button.Background = Paint("#C73D55");
        // A destructive confirmation always requires a new, deliberate action.
        defaultAction = null;
    }

    void SaveBoard(Board? editing, string name, TextBlock error, string tagText = "", string tagColor = "red")
    {
        try
        {
            if (editing == null) Dashboard(store.AddBoard(name, tagText, tagColor).Id);
            else
            {
                var filter = search?.Text;
                store.UpdateBoard(editing.Id, name, tagText, tagColor);
                Dashboard(board?.Id);
                if (search != null && filter != null) search.Text = filter;
            }
            Toast(editing == null ? "工作台已创建" : "工作台已更新");
        }
        catch (Exception ex) { Fail(error, Explain(ex)); }
    }
    void BoardDialog(Board? editing = null, bool focusTag = false)
    {
        Dialog(editing == null ? "新建工作台" : "编辑工作台");
        Text("工作台名称", 14, Ink, true).Place(Form, 22);
        var name = Field("工作台名称", "例如，项目管理", 24, editing?.Name ?? "").Place(Form, 8);
        var tag = TagEditor(editing?.TagText ?? "", editing?.TagColor ?? "red");
        var error = ErrorLine(Form);
        name.TextChanged += (_, _) => error.Visibility = Visibility.Collapsed;
        tag.Text.TextChanged += (_, _) => error.Visibility = Visibility.Collapsed;
        Actions(editing == null ? "创建" : "保存", () => SaveBoard(editing, name.Text, error, tag.Text.Text, tag.Color()),
            editing == null ? null : () => ConfirmDeleteBoard(editing));
        var field = focusTag ? tag.Text : name;
        field.SelectAll();
        FocusLater(field);
    }

    void ConfirmDeleteBoard(Board deleting)
    {
        int count;
        try { count = store.CountApps(deleting.Id); }
        catch (Exception ex) { Toast(Explain(ex)); return; }
        string impact = count == 0 ? "该工作台中没有应用。" : $"其中的 {count} 个应用入口也会被删除，已打开的网页不受影响。";
        Confirm("删除工作台", $"确定删除工作台「{deleting.Name}」吗？\n{impact}此操作无法撤销。", "确认删除", () =>
        {
            var filter = board?.Id == deleting.Id ? null : search?.Text;
            store.DeleteBoard(deleting.Id);
            Dashboard();
            if (search != null && filter != null) search.Text = filter;
            Toast($"已删除工作台「{deleting.Name}」");
        });
    }

    string? ChooseIconFile()
    {
        var picker = new OpenFileDialog
        {
            Title = "选择本地图片作为应用图标",
            Filter = "图片文件 (*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.ico)|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.ico",
            CheckFileExists = true,
            RestoreDirectory = true
        };
        return picker.ShowDialog(this) == true ? picker.FileName : null;
    }

    void AppDialog(AppEntry? editing = null)
    {
        var target = board;
        if (target == null) return;
        var boards = store.GetBoards();
        Dialog(editing == null ? "新增应用" : "编辑应用", 532);
        var fields = Columns(-1.2, 16, -1).Place(Form, 20);
        var names = new StackPanel().Cell(fields, 0);
        Text("应用名称", 14, Ink, true).Place(names);
        var name = Field("应用名称", "例如，报销系统", 40, editing?.Name ?? "").Place(names, 7);
        var destinations = new StackPanel().Cell(fields, 2);
        Text("所属工作台", 14, Ink, true).Place(destinations);
        var destination = new ComboBox
        {
            ItemsSource = boards,
            DisplayMemberPath = nameof(Board.Name),
            SelectedValuePath = nameof(Board.Id),
            SelectedValue = target.Id,
            IsEnabled = boards.Count > 1,
            ToolTip = boards.Count == 1 ? "新建其他工作台后，可以在这里移动应用" : "选择应用所在的工作台"
        }.Label("所属工作台").Place(destinations, 7);
        ToolTipService.SetShowOnDisabled(destination, true);
        Text("应用链接", 14, Ink, true).Place(Form, 16);
        var link = Field("应用链接", "https://example.com", 8192, editing?.Url ?? "").Place(Form, 7);
        var selection = IconPicker(editing?.Icon ?? Art.Icons[0].Key);
        var error = ErrorLine(Form);
        name.TextChanged += (_, _) => error.Visibility = Visibility.Collapsed;
        link.TextChanged += (_, _) => error.Visibility = Visibility.Collapsed;
        var save = Actions(editing == null ? "添加应用" : "保存修改", () =>
        {
            try
            {
                if (destination.SelectedItem is not Board selected)
                    throw new ArgumentException("请选择所属工作台。");
                if (editing == null) store.AddApp(selected.Id, name.Text, selection(), link.Text);
                else store.UpdateApp(editing.Id, selected.Id, name.Text, selection(), link.Text);
                Dashboard(selected.Id);
                Toast(editing == null ? "应用已添加" : selected.Id == editing.BoardId
                    ? "应用已更新" : $"已将「{name.Text.Trim()}」移至「{selected.Name}」");
            }
            catch (Exception ex) { Fail(error, Explain(ex)); }
        }, editing == null ? null : () => Confirm("删除应用", $"从「{target.Name}」移除「{editing.Name}」？已打开的网页会保留。", "确认删除", () =>
        {
            store.DeleteApp(editing.Id); Dashboard(target.Id); Toast("应用已删除");
        }));
        if (editing != null)
            destination.SelectionChanged += (_, _) => save.Content =
                Equals(destination.SelectedValue, editing.BoardId) ? "保存修改" : "保存并移动";
        FocusLater(name);
    }

    Func<string> IconPicker(string selection)
    {
        Text("选择图标", 14, Ink, true).Place(Form, 16);
        var icons = new UniformGrid { Rows = 2, Columns = 8 }.Place(Form, 7);
        var localRow = Columns(40, -1, 0);
        var thumbnail = new Border { Width = 36, Height = 36 }.Cell(localRow, 0);
        var caption = Text("", 14, Ink, true).Gap(10).Cell(localRow, 1);
        var detail = Text("", 12, Muted).Cell(localRow, 2);
        var local = new Button
        {
            Content = localRow,
            Height = 56,
            Padding = new(10, 0, 16, 0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        }.Place(Form, 10);
        local.SetResourceReference(StyleProperty, "Outline");
        var iconError = ErrorLine(Form);
        local.Click += (_, _) => PickLocal();
        foreach (var icon in Art.Icons)
        {
            var pick = Ui.Button(Art.Tile(icon.Key, 34), () => { selection = icon.Key; Indicate(); }).Place(icons);
            pick.Label(icon.Name + "图标");
            pick.Tag = icon.Key; pick.ToolTip = icon.Name;
            pick.Width = 46; pick.Height = 46; pick.Margin = new(0, 3, 0, 3);
            pick.Padding = new Thickness(3);
            pick.BorderThickness = new(1.5);
        }
        void PickLocal()
        {
            try
            {
                if (chooseIcon() is not { } path) return;
                selection = LocalIcons.Load(path);
                Indicate();
            }
            catch (Exception ex) { Fail(iconError, Explain(ex)); }
        }
        void Indicate()
        {
            iconError.Visibility = Visibility.Collapsed;
            foreach (Button b in icons.Children)
            {
                bool chosen = Equals(selection, b.Tag);
                b.BorderBrush = chosen ? Paint(Accent) : Brushes.Transparent;
                b.Background = chosen ? Paint("#F2F0FF") : Brushes.Transparent;
                System.Windows.Automation.AutomationProperties.SetItemStatus(b, chosen ? "已选择" : "");
            }
            var tile = LocalIcons.TryTile(selection, 36);
            bool custom = tile != null;
            thumbnail.Child = tile ?? Box(Symbol("\xEB9F", 18, Accent), "#EFEDFF");
            caption.Text = custom ? "更换本地图片" : "选择本地图片";
            local.Label(caption.Text);
            local.BorderBrush = Paint(custom ? Accent : Line);
            local.Background = Paint(custom ? "#F5F4FF" : "White");
            detail.Text = custom ? "已选中 · 保存后无需保留原图" : "PNG、JPG、GIF、BMP、ICO · 最大 10 MB";
            detail.Foreground = Paint(custom ? Accent : Muted);
        }
        Indicate();
        return () => selection;
    }

    void Settings(string? issue = null)
    {
        Dialog("浏览器设置", 532);
        if (issue != null) Fail(ErrorLine(Form), issue);
        Paragraph("选择拾页打开应用时使用的浏览器。此设置仅对拾页生效。").Place(Form, 10);
        string selected = store.Browser;
        var address = Text("", 14, Ink, true);
        var loadStep = Paragraph("", 13);
        var choices = new List<(string Key, Button Button, TextBlock Status, TextBlock Tick)>();
        var row = Columns(-1, 14, -1).Place(Form, 18);
        foreach (string browserKey in new[] { "chrome", "edge" })
        {
            var body = Columns(-1, 0);
            var labels = new StackPanel().Cell(body, 0);
            Text(browserKey == "chrome" ? "Google Chrome" : "Microsoft Edge", 15, Ink, true).Place(labels);
            var status = Text("", 12, Muted).Place(labels, 5);
            var check = Symbol("\xE73E", 17, Accent).Cell(body, 1);
            var button = Ui.Button(body, () => { selected = browserKey; Refresh(); }, "Outline").Cell(row, browserKey == "chrome" ? 0 : 2);
            button.Label(BrowserName(browserKey));
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Height = 75; button.Padding = new(15, 7, 12, 7);
            choices.Add((browserKey, button, status, check));
        }
        Text("连接浏览器扩展", 15, Ink, true).Place(Form, 24);
        var line = Columns(-1, 0).Place(Form, 10);
        address.Cell(line, 0);
        var copyUrl = Ui.Button("复制地址", () => Copy(address.Text), "Outline").Cell(line, 1);
        copyUrl.Height = 34; copyUrl.FontSize = 13;
        var extension = Path.Combine(AppContext.BaseDirectory, "extension");
        Paragraph("1. 把上方地址粘贴到浏览器地址栏，按 Enter。", 13).Place(Form, 9);
        loadStep.Place(Form, 5);
        Paragraph("3. 点击「复制目录」，在弹窗里按 Ctrl+L、Ctrl+V，再按回车。选择整个 extension 文件夹。", 13).Place(Form, 5);
        var path = Columns(-1, 0).Place(Form, 12);
        var addressText = Text(extension, 12, Muted).Gap(0, 0, 10).Cell(path, 0);
        addressText.ToolTip = extension;
        var copy = Ui.Button("复制目录", () => Copy(extension), "Outline").Cell(path, 1);
        copy.Height = 34; copy.FontSize = 13;
        var link = Row().Place(Form, 10);
        var show = Ui.Button("打开扩展目录", () =>
        {
            try { Process.Start(new ProcessStartInfo(extension) { UseShellExecute = true }); }
            catch { Toast("未找到扩展目录，请检查安装包。"); }
        }).Place(link);
        show.Foreground = Paint(Accent); show.FontSize = 13;
        var register = Ui.Button("修复本机连接", () =>
        {
            TryRegister();
            Toast(registrationIssue ?? "注册已更新，请点击浏览器扩展中的「重新连接」。");
        }).Place(link);
        register.Foreground = Paint(Accent); register.FontSize = 13;
        var error = ErrorLine(Form);
        void Copy(string value)
        {
            try { Clipboard.SetText(value); Toast("已复制到剪贴板"); }
            catch { Toast("无法复制，请稍后重试。"); }
        }
        void Refresh()
        {
            foreach (var (key, pick, state, tick) in choices)
            {
                bool active = key == selected;
                pick.BorderBrush = Paint(active ? Accent : Line);
                pick.Background = Paint(active ? "#F5F4FF" : "#FFFFFF");
                tick.Visibility = active ? Visibility.Visible : Visibility.Hidden;
                bool connected = browser.IsConnected(key);
                state.Text = connected ? "扩展已连接" : browser.IsInstalled(key) ? "未连接 · 检查扩展" : "未检测到浏览器";
                state.Foreground = Paint(connected ? "#187859" : Muted);
            }
            address.Text = selected == "chrome" ? "chrome://extensions/" : "edge://extensions/";
            loadStep.Text = selected == "chrome"
                ? "2. 开启右上角「开发者模式」，点击左上角「加载未打包的扩展程序」。"
                : "2. 开启「开发人员模式」，点击「加载解压缩的扩展」。";
        }
        updateSettings = Refresh;
        Refresh();
        Actions("保存设置", () =>
        {
            try
            {
                if (!browser.IsInstalled(selected) && !browser.IsConnected(selected))
                    throw new InvalidOperationException("未找到所选浏览器，请先安装。");
                store.Browser = selected;
                var existing = board?.Id;
                Dashboard(existing);
                Toast("默认浏览器已设为 " + BrowserName(selected));
            }
            catch (Exception e) { Fail(error, Explain(e)); }
        });
    }
}
