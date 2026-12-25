using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Shiye.Core;
using static Shiye.Ui;

namespace Shiye;

public partial class MainWindow
{
    // Both the editor and the drag-to-board dialog use the same choice and commit path.
    sealed class AppLoginChoice
    {
        readonly MainWindow window;
        readonly AppEntry app;
        readonly StackPanel panel;
        readonly Grid options;
        readonly TextBlock note;
        readonly TextBlock warning;
        readonly TextBlock browserHint;
        readonly Button original, destination;
        Board? target;
        bool sameSite;
        public bool Keep { get; private set; } = true;

        internal AppLoginChoice(MainWindow window, StackPanel panel, AppEntry app)
        {
            this.window = window;
            this.panel = panel;
            this.app = app;
            panel.Margin = new(0, 12, 0, 0);
            options = Columns(0, -1, 8, -1).Place(panel);
            Text("拾页内登录", 14, Ink, true).Gap(0, 0, 14).Cell(options, 0);
            original = Ui.Button("沿用原登录", () => Select(true), "Outline").Cell(options, 1);
            destination = Ui.Button("", () => Select(false), "Outline").Cell(options, 3);
            original.Height = destination.Height = 35;
            note = Paragraph("", 12).Place(panel, 6);
            warning = Paragraph("", 12, "#975014").Place(panel, 3);
            browserHint = Paragraph("此选项只影响拾页内的网页。外部浏览器的账号和标签页保持不变。", 12).Place(panel, 3);
        }

        public void ShowBrowserHint(bool external) =>
            browserHint.Visibility = external ? Visibility.Visible : Visibility.Collapsed;

        public void Show(Board selected, string url)
        {
            if (target?.Id != selected.Id) Keep = true;
            target = selected;
            sameSite = LocalStore.SameOrigin(app.Url, url);
            Select(Keep);
        }

        void Select(bool keep)
        {
            if (target == null) return;
            Keep = keep;
            bool moving = target.Id != app.BoardId;
            bool different = target.Id != app.LoginBoardId;
            panel.Visibility = moving || app.ProfileBoardId != null ? Visibility.Visible : Visibility.Collapsed;
            options.Visibility = different && sameSite ? Visibility.Visible : Visibility.Collapsed;
            destination.Content = moving ? "使用目标工作台" : "使用当前工作台";
            foreach (var button in new[] { original, destination })
            {
                bool active = (button == original) == Keep;
                button.Background = Paint(active ? "#F2F0FF" : "White");
                button.Foreground = Paint(active ? Accent : Ink);
                button.BorderBrush = Paint(active ? Accent : Line);
                AutomationProperties.SetItemStatus(button, active ? "已选择" : "");
            }
            var source = window.boardNames.GetValueOrDefault(app.LoginBoardId);
            note.Text = !sameSite ? "网址的协议、主机或端口已更改，将使用所属工作台的登录状态。" :
                different && Keep ? $"此应用沿用「{source}」的登录状态和已保存的网站密码，退出网站也会同步生效。" :
                $"此应用将使用「{target.Name}」的登录状态，未登录时需要登录。";
            int count = window.tabs.Count(t => t.App.Id == app.Id);
            bool reset = app.ProfileBoardId != null && (!Keep || !sameSite);
            warning.Visibility = (moving || reset) && count > 0 ? Visibility.Visible : Visibility.Collapsed;
            warning.Text = $"保存后将关闭此应用的 {count} 个内置标签页，请先保存未完成的内容。";
        }
    }

    void ConfirmAppMove(AppEntry item, Board target)
    {
        if (board?.Id != item.BoardId || item.BoardId == target.Id || Shade.IsVisible) return;
        Dialog("移动应用", 490);
        var line = Columns(52, -1).Place(Form, 16);
        Art.Tile(item.Icon, 44).Cell(line, 0);
        var info = new StackPanel().Gap(4).Cell(line, 1);
        Text(item.Name, 16, Ink, true).Place(info).ToolTip = item.Name;
        Paragraph($"从「{board.Name}」移到「{target.Name}」", 13).Place(info, 3);
        var choice = new AppLoginChoice(this, new StackPanel().Place(Form), item);
        choice.Show(target, item.Url);
        choice.ShowBrowserHint(!OpensInside(item, store.DefaultOpenMode));
        var error = ErrorLine(Form);
        Actions("确认移动", () =>
        {
            try
            {
                SaveEditedApp(item, target, item.Name, item.Icon, item.Url, item.OpenMode, choice.Keep);
                Dashboard(target.Id);
                Toast($"已将「{item.Name}」移至「{target.Name}」");
            }
            catch (Exception ex) { Fail(error, Explain(ex)); }
        });
    }

    void SaveEditedApp(AppEntry item, Board target, string name, string icon, string url, OpenMode mode, bool keepLogin)
    {
        store.UpdateApp(item.Id, target.Id, name, icon, url, mode, keepLogin);
        // Never close a draft on validation or database failure. Popups share the parent app ID.
        if (item.BoardId == target.Id &&
            (item.ProfileBoardId == null || keepLogin && LocalStore.SameOrigin(item.Url, url))) return;
        foreach (var page in tabs.Where(t => t.App.Id == item.Id).ToList()) ReleasePage(page);
    }
}
