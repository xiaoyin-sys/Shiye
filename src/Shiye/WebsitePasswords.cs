using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Shiye.Core;
using static Shiye.Ui;

namespace Shiye;

public partial class MainWindow
{
    bool clearingPasswords;

    CheckBox WebsitePasswordSettings()
    {
        var panel = new StackPanel();
        var frame = Box(panel, "#F8F9FE", 12).Place(Form, 15);
        frame.BorderBrush = Paint(Line);
        frame.BorderThickness = new(1);
        frame.Padding = new(15, 10, 15, 14);
        var row = Columns(-1, 0).Place(panel);
        const string label = "允许保存网站密码";
        var save = new CheckBox
        {
            Content = Text(label, 14, Ink, true),
            IsChecked = store.PasswordAutosaveEnabled,
            VerticalAlignment = VerticalAlignment.Center
        }.Label(label).Cell(row, 0);
        var clear = new Button { Content = "清除已保存的密码" }.Cell(row, 1);
        clear.Foreground = Paint(Accent);
        clear.FontSize = 13;
        clear.Height = 32;
        clear.Padding = new(6, 0, 2, 0);
        clear.IsEnabled = board != null;
        Paragraph("仅用于拾页内的网页。登录时选择保存，下次可自动填充。密码按工作台分开保存，沿用原登录的应用除外。", 13).Place(panel, 3);
        Paragraph("关闭后不再保存新密码，已保存的密码仍可自动填充。", 12, Muted).Place(panel, 5);

        var area = new StackPanel().Place(panel);
        var result = Paragraph("", 13, "#177151").Place(panel, 8);
        result.Visibility = Visibility.Collapsed;
        clear.Click += (_, _) => ShowClear();
        void HideClear()
        {
            area.Children.Clear();
            clear.Visibility = Visibility.Visible;
            clear.Focus();
        }
        void ShowClear()
        {
            if (board == null || clearingPasswords) return;
            var boards = store.GetBoards();
            result.Visibility = Visibility.Collapsed;
            clear.Visibility = Visibility.Hidden;
            new Border { Background = Paint(Line), Height = 1 }.Place(area, 13);
            var line = Columns(0, -1).Place(area, 12);
            const string title = "密码所属工作台";
            Text(title, 13, Ink, true).Gap(0, 0, 14).Cell(line, 0);
            var selection = new ComboBox
            {
                ItemsSource = boards,
                SelectedValuePath = nameof(Board.Id),
                DisplayMemberPath = nameof(Board.Name),
                SelectedValue = board.Id,
                Height = 38
            }.Label(title).Cell(line, 1);
            var warning = Paragraph("", 13, "#904516").Place(area, 9);
            Paragraph("不会退出已登录的网站，也不会清除拾页账号或外部浏览器的密码。", 12).Place(area, 4);
            var error = ErrorLine(area);
            var actions = Columns(-1, 0, 9, 0).Place(area, 12);
            var cancel = Ui.Button("取消清除", HideClear, "Outline").Cell(actions, 1);
            var confirm = new Button { Content = "确认清除" }.Cell(actions, 3);
            confirm.SetResourceReference(StyleProperty, "Primary");
            confirm.Click += async (_, _) => await ClearSelected();
            cancel.Height = confirm.Height = 35;
            confirm.Background = Paint("#BD3651");

            void UpdateWarning()
            {
                error.Visibility = Visibility.Collapsed;
                confirm.IsEnabled = false;
                if (selection.SelectedItem is not Board target) return;
                try
                {
                    int linked = store.CountProfileUsers(target.Id);
                    warning.Text = $"将立即清除「{target.Name}」保存的全部网站密码，无法撤销。" +
                        (linked > 0 ? $"另有 {linked} 个应用沿用此工作台的登录，也会受到影响。" : "");
                    confirm.IsEnabled = true;
                }
                catch (Exception ex) { Fail(error, Explain(ex)); }
            }
            async Task ClearSelected()
            {
                if (clearingPasswords || selection.SelectedItem is not Board target) return;
                clearingPasswords = true;
                PanelBox.IsEnabled = false;
                confirm.Content = "清除中…";
                error.Visibility = Visibility.Collapsed;
                try
                {
                    await ClearWebsitePasswords(target.Id);
                    if (closing) return;
                    HideClear();
                    result.Text = $"已清除「{target.Name}」保存的网站密码。";
                    result.Visibility = Visibility.Visible;
                }
                catch (Exception ex)
                {
                    if (closing) return;
                    Fail(error, ex is WebView2RuntimeNotFoundException
                        ? "请先安装 WebView2 运行时，再清除网站密码。"
                        : "未能清除网站密码，请重启拾页后重试。");
                }
                finally
                {
                    clearingPasswords = false;
                    PanelBox.IsEnabled = true;
                    confirm.Content = "确认清除";
                }
            }
            selection.SelectionChanged += (_, _) => UpdateWarning();
            UpdateWarning();
            selection.Focus();
            area.UpdateLayout();
            area.BringIntoView();
        }
        return save;
    }
}
