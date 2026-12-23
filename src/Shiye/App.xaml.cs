using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using Shiye.Browser;
using Shiye.Core;

namespace Shiye;

public partial class App : Application
{
    Mutex? singleInstance;

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(nint window, int how);

    static bool ShowExisting()
    {
        using var current = Process.GetCurrentProcess();
        var peers = Process.GetProcessesByName(current.ProcessName);
        try
        {
            foreach (var peer in peers)
            {
                try
                {
                    if (peer.Id == current.Id || peer.SessionId != current.SessionId || peer.MainWindowTitle != "拾页 · 个人工作台") continue;
                    var window = peer.MainWindowHandle;
                    if (window == 0) continue;
                    if (IsIconic(window)) ShowWindowAsync(window, 9);
                    return SetForegroundWindow(window);
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
            return false;
        }
        finally { foreach (var peer in peers) peer.Dispose(); }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            if (e.Args is ["--unregister"]) { BrowserService.Unregister(); Shutdown(); return; }
            singleInstance = new Mutex(true, @"Local\Shiye.Desktop.v1", out var first);
            if (!first)
            {
                if (!ShowExisting()) MessageBox.Show("拾页已在运行。请从任务栏切换到拾页窗口。", "拾页");
                Shutdown();
                return;
            }
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Shiye", "Data");
            var store = new LocalStore(directory);
            var service = new BrowserService();
            var window = new MainWindow(store, service);
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show("无法启动工作台。请检查本机存储空间和目录访问权限。\n\n" + ex.Message, "拾页", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        singleInstance?.Dispose();
        base.OnExit(e);
    }
}
