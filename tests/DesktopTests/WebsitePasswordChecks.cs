using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Shiye.Core;

static partial class Program
{
    static void CheckWebsitePasswordSettings()
    {
        win.Close(); Flush();
        string directory = Path.Combine(folder, "website-password-settings");
        string webRoot = Path.Combine(directory, "WebView2");
        Board office, project;
        using (var seed = new LocalStore(directory))
        {
            seed.Register("小林", "TestOnly-123", true);
            office = seed.AddBoard("日常办公");
            project = seed.AddBoard("项目协作");
            seed.LastBoardId = office.Id;
            seed.SetOpenSettings(OpenMode.Internal, "edge");
            seed.AddApp(office.Id, "办公门户", "briefcase", "https://office.example.com");
            foreach (var (name, icon) in new[] { ("团队知识库", "doc"), ("项目日历", "calendar") })
            {
                var app = seed.AddApp(office.Id, name, icon, $"https://{icon}.example.com");
                seed.UpdateApp(app.Id, project.Id, app.Name, app.Icon, app.Url, app.OpenMode, keepLogin: true);
            }
        }
        static CheckBox Autosave() => Find<CheckBox>("允许保存网站密码")
            ?? throw new Exception("Missing website password preference");
        static ComboBox Target() => Find<ComboBox>("密码所属工作台")
            ?? throw new Exception("Missing workspace for password removal");
        static bool Selected(string label) => AutomationProperties.GetItemStatus(Find<Button>(label)!) == "已选择";
        static void CheckSettings(bool enabled)
        {
            Check(store.PasswordAutosaveEnabled == enabled);
            Check(store.DefaultOpenMode == OpenMode.Internal && store.Browser == "edge");
        }

        Show(directory);
        CheckSettings(false);
        Click("浏览器设置");
        Check(Autosave().IsChecked == false && Find<Button>("确认清除") == null);
        Click("外部浏览器");
        Check(Selected("Edge"));
        Autosave().IsChecked = true;
        Click("Chrome");
        Click("拾页内打开");
        Check(Autosave().IsChecked == true);
        CheckSettings(false);
        Click("取消");
        CheckSettings(false);

        Click("浏览器设置");
        Check(Autosave().IsChecked == false);
        Autosave().IsChecked = true;
        Snap("password-settings");
        Click("保存设置");
        CheckSettings(true);
        Click(project.Name);
        Click("浏览器设置");
        Check(Autosave().IsChecked == true);
        Click("取消");
        win.Close(); Flush();
        Show(directory);
        Check(store.LastBoardId == project.Id);
        CheckSettings(true);

        // Removing passwords is a separate action. Neither cancelling nor confirming it
        // should write any pending changes to the browser preferences.
        Click("浏览器设置");
        Check(Autosave().IsChecked == true);
        Click("清除已保存的密码");
        Check(Equals(Target().SelectedValue, project.Id));
        Target().SelectedValue = office.Id; Flush();
        Check(All<TextBlock>().Any(t => t.Text.Contains("沿用") && t.Text.Contains('2')));
        Snap("password-clear");
        Click("取消清除");
        Check(Find<ComboBox>("密码所属工作台") == null && Find<Button>("确认清除") == null);

        Autosave().IsChecked = false;
        Click("配置外部浏览器"); Click("Chrome"); Click("收起");
        Click("清除已保存的密码"); Click("取消清除");
        Check(Autosave().IsChecked == false);
        Click("配置外部浏览器");
        Check(Selected("Chrome"));
        Click("收起");
        CheckSettings(true);
        Check(!Directory.Exists(webRoot));
        Click("清除已保存的密码");
        Target().SelectedValue = office.Id; Flush();
        Click("确认清除");
        Wait(() => Find<ComboBox>("密码所属工作台") == null && Find<Button>("保存设置") != null);
        Check(!Directory.Exists(webRoot) && Autosave().IsChecked == false);
        Check(store.LastBoardId == project.Id && store.CountProfileUsers(office.Id) == 2);
        CheckSettings(true);
        Click("取消");

        win.Width = win.MinWidth; win.Height = win.MinHeight; Flush();
        Click("浏览器设置"); Click("配置外部浏览器");
        Check(Selected("Edge") && Autosave().IsChecked == true);
        Autosave().IsChecked = false;
        var save = Find<Button>("保存设置")!;
        var position = save.TranslatePoint(new Point(0, 0), win);
        Check(position.X >= 0 && position.Y >= 0 && position.X + save.ActualWidth <= win.ActualWidth
            && position.Y + save.ActualHeight <= win.ActualHeight);
        Click("保存设置");
        CheckSettings(false);
        win.Close(); Flush(); Show(directory);
        Click(office.Name);
        Click("浏览器设置");
        Check(Autosave().IsChecked == false);
        Click("取消");
        CheckSettings(false);
        Check(!Directory.Exists(webRoot));
    }
}
