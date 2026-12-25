// Built with the Windows .NET Framework compiler so setup itself needs no .NET 10 installation.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("拾页安装程序")]
[assembly: AssemblyProduct("拾页")]
[assembly: AssemblyVersion("1.8.0.0")]

internal static class Setup
{
    internal static readonly string Home = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Shiye");
    internal static readonly string App = Path.Combine(Home, "Shiye.exe");
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Shiye";
    private const string Inventory = "Shiye.install";
    private const string Uninstaller = "Uninstall.exe";
    private const string Signature = "Shiye.Windows/1";
    private static readonly StringComparer IgnoreCase = StringComparer.OrdinalIgnoreCase;
    private static readonly Assembly Self = Assembly.GetExecutingAssembly();
    internal static readonly bool Removing = !Self.GetManifestResourceNames().Contains("payload.zip");

    [STAThread]
    private static int Main(string[] args)
    {
        // This mode must never open a window, create files or change the current user's settings.
        if (args.Length == 1 && args[0] == "--verify")
        {
            try { ReadPackage(null, new List<string>()); return 0; }
            catch { return 1; }
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try
        {
            if (Removing && IgnoreCase.Equals(Self.Location, Path.Combine(Home, Uninstaller)))
            {
                // Run the small uninstaller from the user's temporary folder to release the original file.
                string copy = Path.Combine(Path.GetTempPath(), "Shiye.Remove-" + Guid.NewGuid().ToString("N") + ".exe");
                File.Copy(Self.Location, copy);
                Process.Start(new ProcessStartInfo(copy, "--remove") { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
                return 0;
            }
            if (Removing && (args.Length != 1 || args[0] != "--remove"))
                throw new InvalidOperationException("安装包不完整，请重新下载安装包。");
            bool first;
            using (var guard = new Mutex(true, @"Local\Shiye.Setup.v1", out first))
            {
                if (!first) throw new InvalidOperationException("请先完成正在进行的安装或卸载。");
                Application.Run(new SetupWindow());
            }
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "拾页", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
    }

    private static void CheckPath(string path)
    {
        if ((Directory.Exists(path) || File.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("检测到符号链接，已停止操作以保护现有文件。");
    }

    // Reject ambiguous Windows paths and refuse to follow directory links during cleanup.
    private static string Target(string root, string name)
    {
        string path = root ?? "";
        foreach (var part in name.Split('\\'))
        {
            if (part.Length == 0 || part.EndsWith(".") || part.EndsWith(" ") ||
                part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidDataException("安装包中的文件路径无效。");
            path = Path.Combine(path, part);
            if (root != null) CheckPath(path);
        }
        return path;
    }

    private static void ReadPackage(string stage, List<string> files)
    {
        using (var source = Self.GetManifestResourceStream("payload.zip"))
        using (var digest = new StreamReader(Self.GetManifestResourceStream("payload.sha256")))
        using (var sha = SHA256.Create())
        {
            var hash = BitConverter.ToString(sha.ComputeHash(source)).Replace("-", "");
            if (!IgnoreCase.Equals(hash, digest.ReadToEnd().Trim()))
                throw new InvalidDataException("安装包校验失败，请重新获取安装包。");
            source.Position = 0;
            var seen = new HashSet<string>(IgnoreCase) { Inventory, Uninstaller };
            using (var archive = new ZipArchive(source, ZipArchiveMode.Read))
            {
                foreach (var entry in archive.Entries)
                {
                    var name = entry.FullName.Replace('/', '\\');
                    if (name.EndsWith("\\")) continue;
                    if (!seen.Add(name)) throw new InvalidDataException("安装包中有重名文件。");
                    var destination = Target(stage, name);
                    files.Add(name);
                    if (stage != null) Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    using (var input = entry.Open())
                    using (Stream output = stage == null ? Stream.Null : File.Open(destination, FileMode.CreateNew, FileAccess.Write))
                        input.CopyTo(output);
                }
            }
            if (!seen.Contains("Shiye.exe") || !seen.Contains("Shiye.ico") ||
                !seen.Contains("Shiye.Bridge.exe") || !seen.Contains(@"extension\manifest.json"))
                throw new InvalidDataException("安装包缺少拾页的运行文件。");
        }
        using (var binary = Self.GetManifestResourceStream("remove.exe"))
        {
            if (binary == null || binary.Length == 0) throw new InvalidDataException("安装包缺少卸载程序。");
            if (stage == null) return;
            files.Add(Uninstaller);
            using (var output = File.Open(Path.Combine(stage, Uninstaller), FileMode.CreateNew, FileAccess.Write))
                binary.CopyTo(output);
        }
        files.Add(Inventory);
        File.WriteAllLines(Path.Combine(stage, Inventory), new[] { Signature }.Concat(files));
    }

    private static string[] InstalledFiles()
    {
        var path = Path.Combine(Home, Inventory);
        CheckPath(Home);
        CheckPath(path);
        if (!File.Exists(path)) throw new IOException("未找到安装清单。请先将原目录中的文件移到安全位置，再重新安装。");
        var entries = File.ReadAllLines(path);
        if (entries.FirstOrDefault() != Signature || !entries.Contains("Shiye.exe") || !entries.Contains(Uninstaller))
            throw new IOException("安装清单已损坏，已停止操作。");
        var files = entries.Skip(1).ToArray();
        foreach (var name in files) Target(Home, name);
        return files;
    }

    // Never recursively remove a tree. Keep unrelated files and any directories containing them.
    private static bool RemoveFiles(string root, IEnumerable<string> files)
    {
        CheckPath(root);
        var folders = new HashSet<string>(IgnoreCase) { root };
        foreach (var name in files)
        {
            var path = Target(root, name);
            if (File.Exists(path)) File.Delete(path);
            for (var parent = Path.GetDirectoryName(path); !IgnoreCase.Equals(parent, root); parent = Path.GetDirectoryName(parent))
                folders.Add(parent);
        }
        foreach (var dir in folders.OrderByDescending(x => x.Length))
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        return !Directory.Exists(root);
    }

    private static void CheckRunning()
    {
        int session;
        using (var current = Process.GetCurrentProcess()) session = current.SessionId;
        foreach (var name in new[] { "Shiye", "Shiye.Bridge" })
        {
            var processes = Process.GetProcessesByName(name);
            try
            {
                if (processes.Any(p => p.SessionId == session))
                    throw new IOException("请先右键点击系统托盘里的拾页图标，选择「退出程序」。旧版没有托盘图标时直接关闭窗口。暂时停用浏览器中的「拾页 · 工作台助手」后重试。");
            }
            finally { foreach (var p in processes) p.Dispose(); }
        }
    }

    private static void Shortcut(bool remove)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "拾页.lnk");
        if (remove && !File.Exists(path)) return;
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
        dynamic link = shell.CreateShortcut(path);
        if (File.Exists(path) && !IgnoreCase.Equals((string)link.TargetPath, App))
        {
            if (!remove) throw new IOException("桌面上已有同名快捷方式，已保留原文件。");
            return;
        }
        if (remove) { File.Delete(path); return; }
        link.TargetPath = App;
        // Use a different icon source so an upgrade can replace Explorer's cached executable icon.
        link.IconLocation = Path.Combine(Home, "Shiye.ico") + ",0";
        link.WorkingDirectory = Home;
        link.Description = "拾页 · 个人工作台";
        link.Save();
    }

    internal static string Install()
    {
        CheckRunning();
        var suffix = Guid.NewGuid().ToString("N");
        var stage = Home + ".install-" + suffix;
        var old = Home + ".previous-" + suffix;
        var files = new List<string>();
        var warnings = new List<string>();
        CheckPath(Home);
        string[] previous = null;
        if (Directory.Exists(Home))
            previous = Directory.EnumerateFileSystemEntries(Home).Any() ? InstalledFiles() : new string[0];
        Directory.CreateDirectory(stage);
        try
        {
            ReadPackage(stage, files);
            CheckRunning();
            if (previous != null) Directory.Move(Home, old);
            try { Directory.Move(stage, Home); }
            catch
            {
                if (previous != null) Directory.Move(old, Home);
                throw;
            }
        }
        finally
        {
            if (Directory.Exists(stage)) RemoveFiles(stage, files);
        }
        if (previous != null)
        {
            bool removed = false;
            try { removed = RemoveFiles(old, previous); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (!removed) warnings.Add("旧目录中的剩余文件已保留在 " + old);
        }
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Key))
            {
                key.SetValue("DisplayName", "拾页");
                key.SetValue("DisplayVersion", "1.8.0");
                key.SetValue("InstallLocation", Home);
                key.SetValue("DisplayIcon", App);
                key.SetValue("UninstallString", "\"" + Path.Combine(Home, Uninstaller) + "\"");
                key.SetValue("NoModify", 1);
                key.SetValue("NoRepair", 1);
            }
        }
        catch (Exception) { warnings.Add("未能登记系统卸载入口，卸载时请在安装目录运行 Uninstall.exe。"); }
        try { Shortcut(false); }
        catch (Exception ex) { warnings.Add("未能创建桌面快捷方式。" + ex.Message); }
        return string.Join("\n", warnings);
    }

    internal static string Remove()
    {
        CheckRunning();
        var files = InstalledFiles();
        if (File.Exists(App))
        {
            using (var app = Process.Start(new ProcessStartInfo(App, "--unregister") { UseShellExecute = false, WorkingDirectory = Home }))
            {
                if (!app.WaitForExit(30000) || app.ExitCode != 0)
                    throw new IOException("无法注销浏览器连接，请关闭浏览器后重试。");
            }
        }
        CheckRunning();
        Shortcut(true);
        var removed = RemoveFiles(Home, files);
        using (var key = Registry.CurrentUser.OpenSubKey(Key))
        {
            if (key != null && IgnoreCase.Equals(key.GetValue("InstallLocation") as string, Home))
                Registry.CurrentUser.DeleteSubKey(Key, false);
        }
        return removed ? "" : "安装目录中的其他文件已保留。";
    }
}

internal sealed class SetupWindow : Form
{
    private static readonly Color Ink = Color.FromArgb(32, 34, 52);
    private static readonly Color Grey = Color.FromArgb(87, 92, 114);
    private static readonly Color Accent = Color.FromArgb(85, 70, 223);
    private readonly Label title;
    private readonly Label detail;
    private readonly Button action;
    private readonly Button cancel;
    private readonly ProgressBar progress;
    private readonly bool updating;
    private bool busy;
    private bool finished;

    public SetupWindow()
    {
        var removing = Setup.Removing;
        updating = !removing && File.Exists(Setup.App);
        var verb = removing ? "卸载" : updating ? "更新" : "安装";
        Text = verb + "拾页";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        BackColor = Color.White;
        Font = new Font("Microsoft YaHei UI", 10f);
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(516, 328);

        Controls.Add(new PictureBox { Image = Icon.ToBitmap(), Bounds = new Rectangle(32, 28, 32, 32) });
        Line("拾页", 73, 24, 100, 40, Ink, 16, true);
        Line("Windows  x64     /     1.8.0", 275, 25, 209, 38, Grey, 9, false).TextAlign = ContentAlignment.MiddleRight;
        title = Line(removing ? "确认卸载拾页？" : updating ? "更新拾页" : "安装个人工作台",
            30, 87, 456, 40, Ink, 16, true);
        detail = Line(removing ? "将移除程序和桌面快捷方式，保留本机账号及工作台数据。"
                        : updating ? "请先从托盘退出拾页。如果已安装「拾页 · 工作台助手」，请暂时停用扩展。更新会保留本机账号和工作台数据。"
                        : "仅为当前 Windows 用户安装，并在桌面创建快捷方式。",
            32, 129, 452, 58, Grey, 10, false);
        detail.TextAlign = ContentAlignment.TopLeft;
        Line(Setup.Home, 32, 187, 452, 46, Grey, 9, false).AutoEllipsis = true;
        progress = new ProgressBar { Bounds = new Rectangle(32, 238, 452, 5), Style = ProgressBarStyle.Marquee, Visible = false };
        Controls.Add(progress);
        cancel = MakeButton("取消", 247, false);
        action = MakeButton(removing ? "确认卸载" : updating ? "立即更新" : "立即安装", 371, true);
        cancel.Click += delegate { Close(); };
        action.Click += RunAction;
        FormClosing += delegate(object sender, FormClosingEventArgs e) { if (busy) e.Cancel = true; };
        CancelButton = cancel;
        AcceptButton = action;
    }

    private Label Line(string text, int x, int y, int w, int h, Color color, float size, bool bold)
    {
        var label = new Label {
            Text = text, Bounds = new Rectangle(x, y, w, h), ForeColor = color, UseMnemonic = false,
            Font = new Font(Font.FontFamily, size, bold ? FontStyle.Bold : FontStyle.Regular),
            TextAlign = ContentAlignment.MiddleLeft
        };
        Controls.Add(label);
        return label;
    }

    private Button MakeButton(string caption, int x, bool primary)
    {
        var button = new Button {
            Bounds = new Rectangle(x, 259, 113, 40), Text = caption, FlatStyle = FlatStyle.Flat,
            ForeColor = primary ? Color.White : Ink, Cursor = Cursors.Hand,
            BackColor = primary ? Accent : Color.FromArgb(242, 243, 249)
        };
        button.FlatAppearance.BorderSize = 0;
        Controls.Add(button);
        return button;
    }

    private async void RunAction(object sender, EventArgs args)
    {
        if (finished)
        {
            try
            {
                if (!Setup.Removing)
                    Process.Start(new ProcessStartInfo(Setup.App) { UseShellExecute = false, WorkingDirectory = Setup.Home });
                Close();
            }
            catch (Exception ex) { MessageBox.Show(this, "无法启动拾页。\n" + ex.Message, Text); }
            return;
        }
        busy = true;
        cancel.Enabled = action.Enabled = false;
        progress.Visible = true;
        title.Text = Setup.Removing ? "正在卸载拾页…" : updating ? "正在更新拾页…" : "正在安装拾页…";
        detail.Text = "请稍候，完成后即可关闭此窗口。";
        try
        {
            var warning = await Task.Run(() => Setup.Removing ? Setup.Remove() : Setup.Install());
            finished = true;
            title.Text = Setup.Removing ? "拾页已卸载" : updating ? "更新完成" : "安装完成";
            detail.Text = Setup.Removing
                ? "本机账号和工作台数据已保留。如已安装「拾页 · 工作台助手」，请在浏览器的扩展管理页移除。"
                : updating ? "首次升级后默认在拾页内打开应用。需要外部浏览器时，请重新启用扩展，并在「浏览器设置」中选择。"
                : "默认在拾页内打开应用，无需扩展。如需使用 Chrome 或 Edge，请前往「浏览器设置」配置扩展。";
            action.Text = Setup.Removing ? "完成" : "启动拾页";
            cancel.Text = "关闭";
            cancel.Visible = !Setup.Removing;
            if (warning.Length > 0) MessageBox.Show(this, warning, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            title.Text = Setup.Removing ? "卸载未完成" : updating ? "更新未完成" : "安装未完成";
            detail.Text = "请根据提示处理后重试。";
            action.Text = "重试";
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            busy = false;
            progress.Visible = false;
            cancel.Enabled = action.Enabled = true;
        }
    }
}
