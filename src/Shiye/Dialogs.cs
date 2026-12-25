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
            catch (Exception ex)
            {
                if (preview) Console.Error.WriteLine(ex);
                Fail(error, Explain(ex));
            }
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
        int count, linked;
        try { count = store.CountApps(deleting.Id); linked = store.CountProfileUsers(deleting.Id); }
        catch (Exception ex) { Toast(Explain(ex)); return; }
        int pages = PagesAffectedByDeletion(deleting.Id).Count();
        int elsewhere = pages - WebTabCount(deleting.Id);
        string impact = count == 0 ? "该工作台中没有应用。" : $"将删除 {count} 个应用入口。";
        impact += $"\n将关闭 {pages} 个拾页内的标签页，清除此工作台的网站登录状态、已保存的网站密码和缓存。";
        if (elsewhere > 0) impact += $"其中 {elsewhere} 个标签页位于其他工作台。";
        if (linked > 0) impact += $"\n其他工作台中有 {linked} 个应用沿用这里的登录状态。删除后它们将改用各自工作台的登录状态。";
        if (pages > 0) impact += "请先保存未完成的内容。";
        Confirm("删除工作台", $"确定删除工作台「{deleting.Name}」吗？\n{impact}此操作无法撤销。", "确认删除", () =>
        {
            var filter = board?.Id == deleting.Id ? null : search?.Text;
            store.DeleteBoard(deleting.Id);
            CloseBoardPages(deleting.Id);
            CleanDeletedProfiles();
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
        var loginPanel = new StackPanel().Place(Form);
        var login = editing == null ? null : new AppLoginChoice(this, loginPanel, editing);
        var modeHeader = Columns(-1, 0).Place(Form, 16);
        Text("打开方式", 14, Ink, true).Cell(modeHeader, 0);
        var hint = Text("", 12, Muted).Cell(modeHeader, 1);
        var mode = editing?.OpenMode ?? OpenMode.Inherit;
        var global = store.DefaultOpenMode;
        var browserName = BrowserName(store.Browser);
        OpenModePicker(mode, allowInherit: true, value =>
        {
            mode = value;
            login?.ShowBrowserHint((value == OpenMode.Inherit ? global : value) == OpenMode.External);
            hint.Text = value switch
            {
                OpenMode.Internal => "在拾页标签页中打开，无需扩展",
                OpenMode.External => $"使用 {browserName} 的登录状态",
                _ => global == OpenMode.Internal ? "当前默认在拾页内打开" : $"当前默认使用 {browserName}"
            };
        }).Place(Form, 7);
        var selection = IconPicker(editing?.Icon);
        var error = ErrorLine(Form);
        name.TextChanged += (_, _) => error.Visibility = Visibility.Collapsed;
        link.TextChanged += (_, _) => error.Visibility = Visibility.Collapsed;
        var save = Actions(editing == null ? "添加应用" : "保存修改", () =>
        {
            try
            {
                if (destination.SelectedItem is not Board selected)
                    throw new ArgumentException("请选择所属工作台。");
                if (editing == null) store.AddApp(selected.Id, name.Text, selection(), link.Text, mode);
                else SaveEditedApp(editing, selected, name.Text, selection(), link.Text, mode, login!.Keep);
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
        {
            void RefreshMove()
            {
                if (destination.SelectedItem is not Board selected) return;
                save.Content = selected.Id == editing.BoardId ? "保存修改" : "保存并移动";
                login!.Show(selected, link.Text);
            }
            destination.SelectionChanged += (_, _) => RefreshMove();
            link.TextChanged += (_, _) => RefreshMove();
            RefreshMove();
        }
        FocusLater(name);
    }

    static Grid OpenModePicker(OpenMode initial, bool allowInherit, Action<OpenMode> changed)
    {
        var row = allowInherit ? Columns(-1, 8, -1, 8, -1) : Columns(-1, 12, -1);
        var options = new List<(OpenMode Mode, Button Pick, TextBlock Label, TextBlock Tick)>();
        void Select(OpenMode value)
        {
            foreach (var (mode, pick, label, tick) in options)
            {
                bool selected = mode == value;
                label.Foreground = Paint(selected ? Accent : Ink);
                tick.Visibility = selected ? Visibility.Visible : Visibility.Hidden;
                pick.Background = Paint(selected ? "#F4F3FF" : "White");
                pick.BorderBrush = Paint(selected ? Accent : Line);
                System.Windows.Automation.AutomationProperties.SetItemStatus(pick, selected ? "已选择" : "");
            }
            changed(value);
        }
        void Add(OpenMode mode, string title)
        {
            var content = Columns(16, -1, 16);
            var label = Text(title, 14, Ink, true).Cell(content, 1);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var tick = Symbol("\xE73E", 14, Accent).Cell(content, 2);
            var pick = Ui.Button(content, () => Select(mode), "Outline").Label(title).Cell(row, options.Count * 2);
            pick.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            pick.Padding = new(9, 0, 9, 0);
            options.Add((mode, pick, label, tick));
        }
        if (allowInherit) Add(OpenMode.Inherit, "跟随全局");
        Add(OpenMode.Internal, "拾页内打开");
        Add(OpenMode.External, "外部浏览器");
        Select(initial);
        return row;
    }

    Func<string> IconPicker(string? initial)
    {
        string selection = initial ?? Art.Icons[0].Key;
        var header = Columns(0, -1, 0).Place(Form, 14);
        Text("选择图标", 14, Ink, true).Cell(header, 0);
        var categories = Row().Gap(14).Cell(header, 1);
        var iconName = Text("", 12.5, Accent, true).Cell(header, 2);
        var icons = new UniformGrid().Place(Form, 6);
        var localRow = Columns(40, -1);
        var thumbnail = new Border { Width = 36, Height = 36 }.Cell(localRow, 0);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center }.Gap(10).Cell(localRow, 1);
        var caption = Text("", 14, Accent, true).Place(info);
        var detail = Text("", 12, Muted).Place(info, 2);
        var local = new Button
        {
            Content = localRow,
            Height = 61, AllowDrop = true,
            Padding = new(10, 0, 16, 0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        }.Place(Form, 8);
        local.SetResourceReference(StyleProperty, "Outline");
        var iconError = ErrorLine(Form);
        local.Click += (_, _) => PickLocal(null);
        local.DragOver += (_, e) =>
        {
            e.Handled = true;
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop, false)
                ? e.AllowedEffects & DragDropEffects.Copy : DragDropEffects.None;
            if (e.Effects != DragDropEffects.None) local.Background = Paint("#EDEAFF");
        };
        void RestoreBackground() =>
            local.Background = Paint(selection.StartsWith(AppIcon.PngPrefix, StringComparison.Ordinal) ? "#F5F4FF" : "White");
        local.DragLeave += (_, _) => RestoreBackground();
        local.Drop += (_, e) =>
        {
            e.Handled = true;
            RestoreBackground();
            e.Effects = e.AllowedEffects.HasFlag(DragDropEffects.Copy) && PickLocal(e.Data)
                ? DragDropEffects.Copy : DragDropEffects.None;
        };

        foreach (var (group, label) in new[] { (IconGroup.Platforms, "常用平台"), (IconGroup.Models, "AI 大模型"),
            (IconGroup.General, "通用图标") })
        {
            var tab = Ui.Button(label, () => ShowGroup(group)).Gap(0, 0, 4).Place(categories);
            tab.Tag = group;
            tab.FontSize = 13; tab.Height = 30; tab.Padding = new(9, 0, 9, 0);
        }
        void ShowGroup(IconGroup group)
        {
            foreach (Button tab in categories.Children)
            {
                bool current = Equals(tab.Tag, group);
                tab.Background = current ? Paint("#EFEDFF") : Brushes.Transparent;
                tab.Foreground = Paint(current ? Accent : Muted);
                System.Windows.Automation.AutomationProperties.SetItemStatus(tab, current ? "已选择" : "");
            }
            bool wide = group == IconGroup.Platforms;
            icons.Columns = wide ? 3 : 8;
            icons.Children.Clear();
            foreach (var icon in Art.Icons.Where(i => i.Group == group))
            {
                var content = new StackPanel { Orientation = wide ? Orientation.Horizontal : Orientation.Vertical };
                Art.Tile(icon.Key, wide ? 29 : 31).Place(content).HorizontalAlignment = HorizontalAlignment.Center;
                var title = Text(icon.Name, wide ? 13 : 11.5);
                if (wide) title.Gap(9).Place(content);
                else new Viewbox { Child = title, StretchDirection = StretchDirection.DownOnly, Height = 16, MaxWidth = 52 }
                    .Place(content, 3);
                var pick = Ui.Button(content, () => { selection = icon.Key; Indicate(); }).Place(icons);
                pick.Label(icon.Name + "图标");
                pick.Tag = icon.Key; pick.ToolTip = icon.Name;
                pick.Height = wide ? 40 : 61; pick.Margin = new(1);
                pick.Padding = wide ? new(9, 0, 0, 0) : new(0);
                pick.HorizontalContentAlignment = wide ? HorizontalAlignment.Left : HorizontalAlignment.Center;
                pick.BorderThickness = new(1.5);
            }
            Indicate();
        }
        bool PickLocal(IDataObject? drop)
        {
            try
            {
                string? path = drop == null ? chooseIcon() : LocalIcons.DroppedFile(drop);
                if (path == null) return false;
                selection = LocalIcons.Load(path);
                Indicate();
                return true;
            }
            catch (Exception ex) { Fail(iconError, Explain(ex)); return false; }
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
            iconName.Text = custom ? "本地图片" : Art.Icons.FirstOrDefault(i => i.Key == selection)?.Name ?? "";
            thumbnail.Child = tile ?? Box(Symbol("\xEB9F", 18, Accent), "#EFEDFF");
            caption.Text = custom ? "更换图片" : "上传图片";
            local.Label(caption.Text);
            local.BorderBrush = Paint(custom ? Accent : "#D5D0FA");
            RestoreBackground();
            detail.Text = custom ? "已选中 · 保存后无需保留原图，拖入新图片即可替换" :
                "可拖入 · PNG、JPG、GIF、BMP、ICO · 最大 10 MB · 仅存本机";
        }
        ShowGroup(Art.Icons.FirstOrDefault(i => i.Key == initial)?.Group ?? IconGroup.Platforms);
        return () => selection;
    }

    void Settings(string? issue = null)
    {
        Dialog("浏览器设置", 532);
        if (issue != null) Fail(ErrorLine(Form), issue);
        Text("默认打开方式", 14, Ink, true).Place(Form, 16);
        var picker = new Grid().Place(Form, 7);
        var hint = Paragraph("").Place(Form, 8);
        var mode = store.DefaultOpenMode;
        bool expanded = issue != null;
        string selected = store.Browser;
        var savePasswords = WebsitePasswordSettings();
        var extra = Columns(-1, 0).Place(Form, 12);
        var summary = Text("", 13, Muted).Cell(extra, 0);
        var configure = new Button { Height = 34, FontSize = 13, Foreground = Paint(Accent) }.Cell(extra, 1);
        configure.SetResourceReference(StyleProperty, "Outline");
        var external = new StackPanel().Place(Form, 12);
        var error = ErrorLine(Form);
        var address = Text("", 14, Ink, true);
        var loadStep = Paragraph("", 13);
        var choices = new List<(string Key, Button Button, TextBlock Status, TextBlock Tick)>();
        var row = Columns(-1, 12, -1).Place(external);
        foreach (string browserKey in new[] { "chrome", "edge" })
        {
            var body = Columns(-1, 0);
            var labels = new StackPanel().Cell(body, 0);
            Text(browserKey == "chrome" ? "Google Chrome" : "Microsoft Edge", 15, Ink, true).Place(labels);
            var status = Text("", 12, Muted).Place(labels, 5);
            var check = Symbol("\xE73E", 17, Accent).Cell(body, 1);
            var button = Ui.Button(body, () =>
            {
                selected = browserKey;
                error.Visibility = Visibility.Collapsed;
                Refresh();
            }, "Outline").Cell(row, browserKey == "chrome" ? 0 : 2);
            button.Label(BrowserName(browserKey));
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Height = 68; button.Padding = new(15, 7, 12, 7);
            choices.Add((browserKey, button, status, check));
        }
        Text("连接浏览器扩展", 15, Ink, true).Place(external, 18);
        var line = Columns(-1, 0).Place(external, 8);
        address.Cell(line, 0);
        var copyUrl = Ui.Button("复制地址", () => Copy(address.Text), "Outline").Cell(line, 1);
        copyUrl.Height = 34; copyUrl.FontSize = 13;
        var extension = Path.Combine(AppContext.BaseDirectory, "extension");
        Paragraph("1. 把上方地址粘贴到浏览器地址栏，按 Enter。", 13).Place(external, 9);
        loadStep.Place(external, 5);
        Paragraph("3. 点击「复制目录」，在弹窗里按 Ctrl+L、Ctrl+V，再按回车。选择整个 extension 文件夹。", 13).Place(external, 5);
        var path = Columns(-1, 0).Place(external, 12);
        var addressText = Text(extension, 12, Muted).Gap(0, 0, 10).Cell(path, 0);
        addressText.ToolTip = extension;
        var copy = Ui.Button("复制目录", () => Copy(extension), "Outline").Cell(path, 1);
        copy.Height = 34; copy.FontSize = 13;
        var link = Row().Place(external, 10);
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
        void Copy(string value)
        {
            try { Clipboard.SetText(value); Toast("已复制到剪贴板"); }
            catch { Toast("无法复制，请稍后重试。"); }
        }
        void Refresh()
        {
            summary.Text = $"指定在外部打开的应用使用 {BrowserName(selected)}";
            if (external.Visibility != Visibility.Visible) return;
            foreach (var (key, pick, state, tick) in choices)
            {
                bool active = key == selected;
                pick.BorderBrush = Paint(active ? Accent : Line);
                pick.Background = Paint(active ? "#F5F4FF" : "#FFFFFF");
                System.Windows.Automation.AutomationProperties.SetItemStatus(pick, active ? "已选择" : "");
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
        void SelectMode(OpenMode value)
        {
            if (value != mode) expanded = false;
            mode = value;
            bool inside = mode == OpenMode.Internal;
            hint.Text = inside
                ? "默认按工作台独立登录，移动应用时可沿用原登录，无需扩展。"
                : "使用下方浏览器和扩展打开应用。各工作台共用浏览器的网站登录状态。";
            extra.Visibility = inside ? Visibility.Visible : Visibility.Collapsed;
            configure.Content = expanded ? "收起" : "配置外部浏览器";
            external.Visibility = !inside || expanded ? Visibility.Visible : Visibility.Collapsed;
            error.Visibility = Visibility.Collapsed;
            Refresh();
        }
        configure.Click += (_, _) => { expanded = !expanded; SelectMode(mode); };
        OpenModePicker(mode, allowInherit: false, SelectMode).Place(picker);
        updateSettings = Refresh;
        Actions("保存设置", () =>
        {
            try
            {
                if (mode == OpenMode.External && !browser.IsInstalled(selected) && !browser.IsConnected(selected))
                    throw new InvalidOperationException("未找到所选浏览器，请先安装。");
                bool changed = store.PasswordAutosaveEnabled != (savePasswords.IsChecked == true);
                SaveBrowserSettings(mode, selected, savePasswords.IsChecked == true);
                var existing = board?.Id;
                Dashboard(existing);
                if (changed)
                    Toast(savePasswords.IsChecked == true ? "已允许保存网站密码，登录时请按提示选择保存。" :
                        "已停止保存新密码，已保存的密码仍可自动填充。");
                else Toast(mode == OpenMode.Internal ? "默认在拾页内打开应用" : "默认使用 " + BrowserName(selected) + " 打开应用");
            }
            catch (Exception e) { Fail(error, Explain(e)); }
        });
    }
}
