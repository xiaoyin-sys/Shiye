using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Shiye.Core;

static partial class Program
{
    static void CheckTags()
    {
        win.Close(); Flush();
        var directory = Path.Combine(folder, "tags");
        using (var seed = new LocalStore(directory))
        {
            seed.Register("小林", "TestOnly-123", true);
            var office = seed.AddBoard("日常办公");
            seed.LastBoardId = office.Id;
            seed.AddBoard("研发协作", "测试环境", "blue");
            seed.AddBoard("财务管理", "内部", "orange");
            seed.AddBoard("个人工具");
            foreach (var (name, icon, host) in new[]
            {
                ("办公门户","briefcase","oa"), ("团队知识库","doc","wiki"), ("企业邮箱","mail","mail"),
                ("会议日历","calendar","calendar"), ("费用报销","money","finance"), ("项目进度","check","projects"),
                ("客户管理","users","crm"), ("数据看板","chart","data"), ("云端文件","cloud","drive")
            }) seed.AddApp(office.Id, name, icon, $"https://{host}.example.com");
        }
        static Border[] Badges(string text) => All<Border>()
            .Where(b => AutomationProperties.GetName(b) == "工作台标签 " + text).ToArray();
        Show(directory);
        Click("设置标签");
        Check(Find<TextBox>("标签文字")!.MaxLength == 12);
        Set("标签文字", "生产环境");
        Click("红色标签");
        Check(Badges("生产环境").Length == 1);
        Snap("tag-editor");
        Click("保存");
        Check(store.GetBoards()[0] is { TagText: "生产环境", TagColor: "red" });
        Check(Badges("生产环境").Length == 2 && Badges("测试环境").Length == 1);
        win.Close(); Flush();
        Show(directory);
        Snap("tags");
        win.Width = win.MinWidth; win.Height = win.MinHeight; Flush();
        Snap("tag-compact");
        var pills = Badges("生产环境").OrderBy(b => b.TranslatePoint(new Point(), win).X).ToArray();
        Check(pills.Length == 2 && pills[0].ActualHeight > 10);
        var corner = pills[1].TranslatePoint(new Point(pills[1].ActualWidth, pills[1].ActualHeight), win);
        Check(corner.X > win.ActualWidth - 50 && corner.X <= win.ActualWidth &&
            corner.Y > win.ActualHeight - 35 && corner.Y <= win.ActualHeight);
        var edit = Find<Button>("研发协作")!.ContextMenu!.Items.OfType<MenuItem>()
            .Single(i => i.Header as string == "设置标签");
        edit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Flush();
        Click("清除标签");
        Click("取消");
        Check(Badges("测试环境").Length == 1);
        Click("研发协作");
        Check(Badges("测试环境").Length == 2 && Badges("生产环境").Length == 1);
        Click("重命名");
        Set("工作台名称", "版本管理");
        Click("保存");
        Check(Badges("测试环境").Length == 2 && store.GetBoards()[1].TagColor == "blue");
        Click("设置标签");
        Click("清除标签");
        Click("保存");
        Check(Badges("测试环境").Length == 0 && store.GetBoards()[1].TagText == "");
        Click("新建工作台");
        Set("工作台名称", "人事管理");
        Set("标签文字", "常用");
        Click("紫色标签");
        Click("创建");
        Check(Badges("常用").Length == 2 && store.GetBoards()[^1].TagColor == "purple");
    }
}
