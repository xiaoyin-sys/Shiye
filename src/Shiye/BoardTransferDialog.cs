using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Shiye.Core;
using static Shiye.Ui;

namespace Shiye;

public partial class MainWindow
{
    const string TransferFilter = "拾页工作台文件 (*.shiye)|*.shiye";
    internal Func<string?>? PickExportPath { get; set; }
    internal Func<string?>? PickImportPath { get; set; }
    bool transferring;

    string? ExportPath()
    {
        if (PickExportPath != null) return PickExportPath();
        var dialog = new SaveFileDialog
        {
            Title = "导出所选工作台", Filter = TransferFilter, DefaultExt = ".shiye",
            FileName = $"拾页工作台-{DateTime.Now:yyyyMMdd-HHmmss}.shiye",
            AddExtension = true, OverwritePrompt = true, RestoreDirectory = true
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    string? ImportPath()
    {
        if (PickImportPath != null) return PickImportPath();
        var dialog = new OpenFileDialog
        {
            Title = "选择要导入的工作台文件", Filter = TransferFilter, DefaultExt = ".shiye",
            CheckFileExists = true, RestoreDirectory = true
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    static string TransferError(Exception ex) => ex switch
    {
        InvalidDataException => ex.Message,
        UnauthorizedAccessException => "没有访问权限，请换一个文件或保存位置。",
        IOException => "无法读写文件，请检查文件是否被占用、路径是否可用以及剩余空间。",
        _ => Explain(ex)
    };

    async Task<T> TransferAsync<T>(string message, Func<T> work)
    {
        transferring = true;
        var previous = DialogFooter.Content;
        Form.IsEnabled = false;
        DialogFooter.Content = Text(message, 14, Accent, true).Gap(0, 10, 0, 10);
        try { return await Task.Run(work); }
        finally
        {
            transferring = false;
            Form.IsEnabled = true;
            DialogFooter.Content = previous;
        }
    }

    static Grid BoardSummary(string name, string tag, string color, int count)
    {
        var row = Columns(-1, 150, 90);
        Text(name, 14, Ink, true).Gap(0, 0, 8).Cell(row, 0).ToolTip = name;
        if (tag.Length > 0) TagBadge(tag, color, small: true).Cell(row, 1);
        Text($"{count} 个应用", 13, Muted).Gap(0, 0, 6).Cell(row, 2).HorizontalAlignment = HorizontalAlignment.Right;
        return row;
    }

    void TransferDialog()
    {
        Dialog("导入与导出", 544);
        var import = Columns(-1, 0);
        var importCard = Box(import, "#F4F3FF").Place(Form, 16);
        importCard.Padding = new(15, 14, 15, 14);
        var title = new StackPanel().Cell(import, 0);
        Text("导入工作台", 15, Ink, true).Place(title);
        Text("选择另一台电脑导出的 .shiye 文件", 13, Muted).Place(title, 4);
        Ui.Button("导入文件", BeginImport, "Outline").Cell(import, 1).Foreground = Paint(Accent);
        var boards = store.GetBoards();
        if (boards.Count == 0)
        {
            Paragraph("创建工作台后，可以在这里选择要导出的工作台。").Place(Form, 18);
            return;
        }
        var header = Columns(-1, 0).Place(Form, 22);
        Text("导出工作台", 15, Ink, true).Cell(header, 0);
        var all = new CheckBox { Content = "全选" }.Label("全选").Cell(header, 1);
        var rows = new StackPanel();
        var list = new ScrollViewer { Content = rows, MaxHeight = Math.Clamp(Shell.ActualHeight - 375, 130, 220) };
        var frame = Box(list, "White").Place(Form, 10);
        frame.BorderBrush = Paint(Line); frame.BorderThickness = new(1);
        frame.Padding = new(12, 2, 7, 2);
        var choices = new List<(CheckBox Check, Board Board, int Count)>();
        foreach (var b in boards)
        {
            int count = store.CountApps(b.Id);
            var summary = BoardSummary(b.Name, b.TagText, b.TagColor, count);
            summary.Background = System.Windows.Media.Brushes.Transparent;
            var check = new CheckBox { Content = summary, IsChecked = b.Id == board?.Id }
                .Label("导出 " + b.Name).Gap(0, 11, 0, 11).Place(rows);
            choices.Add((check, b, count));
        }
        // The checkbox template uses 17 px for the box and 8 px before its content.
        rows.SizeChanged += (_, _) =>
        {
            foreach (var choice in choices)
                ((Grid)choice.Check.Content).Width = Math.Max(0, rows.ActualWidth - 25);
        };
        var status = Text("", 13, Accent, true).Place(Form, 12);
        Paragraph("将保存标签、应用、图标和应用快捷键，不包含本地账号和密码。文件含完整链接，未加密，请妥善保管。", 13).Place(Form, 8);
        var error = ErrorLine(Form);
        var export = Actions("导出所选", Export);
        void Refresh()
        {
            var selected = choices.Where(x => x.Check.IsChecked == true).ToList();
            all.IsChecked = selected.Count == choices.Count;
            status.Text = $"已选 {selected.Count} 个工作台，共 {selected.Sum(x => x.Count)} 个应用";
            export.IsEnabled = selected.Count > 0;
            error.Visibility = Visibility.Collapsed;
        }
        all.Click += (_, _) =>
        {
            foreach (var choice in choices) choice.Check.IsChecked = all.IsChecked;
            Refresh();
        };
        foreach (var choice in choices) choice.Check.Click += (_, _) => Refresh();
        Refresh();

        async void Export()
        {
            if (transferring) return;
            try
            {
                var ids = choices.Where(x => x.Check.IsChecked == true).Select(x => x.Board.Id).ToArray();
                if (ids.Length == 0 || ExportPath() is not { } path) return;
                await TransferAsync("正在导出工作台…", () => { store.ExportBoards(path, ids); return true; });
                if (closing) return;
                Dismiss();
                Toast($"已导出 {ids.Length} 个工作台到「{Path.GetFileName(path)}」");
            }
            catch (Exception ex) { if (!closing) Fail(error, TransferError(ex)); }
        }
    }

    async void BeginImport()
    {
        if (transferring) return;
        try
        {
            if (ImportPath() is not { } path) return;
            Dialog("导入工作台", 544);
            var data = await TransferAsync("正在检查工作台文件…", () => store.ReadTransfer(path));
            if (!closing) ImportPreview(data, Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            if (closing) return;
            Dialog("无法导入工作台", 450);
            Paragraph(TransferError(ex), 14).Place(Form, 15);
            Actions("重新选择", BeginImport);
        }
    }

    void ImportPreview(BoardTransfer data, string filename)
    {
        Dialog("导入工作台", 544);
        Text(filename, 13, Muted).Place(Form, 7).ToolTip = filename;
        var apps = data.Boards.Sum(b => b.Apps.Count);
        Text($"将导入 {data.Boards.Count} 个工作台，共 {apps} 个应用", 15, Ink, true).Place(Form, 18);
        var rows = new StackPanel();
        var list = new ScrollViewer { Content = rows, MaxHeight = Math.Clamp(Shell.ActualHeight - 375, 130, 226) };
        var frame = Box(list, "#F7F8FC").Place(Form, 10);
        frame.Padding = new(14, 3, 14, 3);
        foreach (var b in data.Boards)
        {
            var row = BoardSummary(b.Name, b.TagText, b.TagColor, b.Apps.Count);
            row.Gap(0, 11, 0, 11).Place(rows);
        }
        Paragraph("工作台会追加到列表末尾。同名工作台将自动加上序号，原有数据会保留。请仅导入来源可信的文件。").Place(Form, 14);
        var keys = new CheckBox { Content = "导入应用快捷键" }.Label("导入应用快捷键");
        int keyCount = data.Boards.Sum(b => b.Apps.Count(a => a.Shortcut != null));
        if (keyCount > 0)
        {
            keys.Place(Form, 15);
            Paragraph($"文件中包含 {keyCount} 个应用快捷键，已分配的组合会自动跳过。", 12)
                .Gap(25, 4).Place(Form);
        }
        var error = ErrorLine(Form);
        Actions("确认导入", Import);
        defaultAction = null;
        async void Import()
        {
            if (transferring) return;
            try
            {
                bool withKeys = keys.IsChecked == true;
                var result = await TransferAsync("正在导入工作台…", () => store.ImportBoards(data, withKeys));
                if (closing) return;
                Dashboard(result.Boards[0].Id);
                var message = $"已导入 {result.Boards.Count} 个工作台、{apps} 个应用";
                if (result.SkippedShortcuts > 0) message += $"，跳过 {result.SkippedShortcuts} 个重复快捷键";
                if (withKeys && registered.Keys.Count(k => k != Launcher) < store.GetAppHotkeys().Count)
                    message += "。部分快捷键未生效，请检查快捷键设置";
                Toast(message);
            }
            catch (Exception ex) { if (!closing) Fail(error, TransferError(ex)); }
        }
    }
}
