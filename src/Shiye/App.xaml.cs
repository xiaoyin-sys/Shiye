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
    EventWaitHandle? activate;
    RegisteredWaitHandle? watch;
    TrayService? tray;

    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);

    static void AllowExistingToActivate()
    {
        // A hidden window has no Process.MainWindowHandle. Grant foreground permission
        // to the running copy, and let its UI thread do the actual restore.
        using var current = Process.GetCurrentProcess();
        foreach (var peer in Process.GetProcessesByName(current.ProcessName))
        {
            using (peer)
            {
                try
                {
                    if (peer.Id != current.Id && peer.SessionId == current.SessionId &&
                        string.Equals(peer.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
                        AllowSetForegroundWindow(peer.Id);
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            if (e.Args is ["--unregister"]) { BrowserService.Unregister(); Shutdown(); return; }
            // Create the auto-reset event first so a simultaneous second launch can
            // signal even while the main window is still loading. It carries no data.
            activate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Shiye.Desktop.Restore.v1");
            singleInstance = new Mutex(false, @"Local\Shiye.Desktop.v1", out var first);
            if (!first)
            {
                AllowExistingToActivate();
                activate.Set();
                Shutdown();
                return;
            }
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Shiye", "Data");
            var store = new LocalStore(directory);
            var service = new BrowserService();
            var window = new MainWindow(store, service);
            MainWindow = window;
            window.Show();
            tray = new TrayService(window);
            watch = ThreadPool.RegisterWaitForSingleObject(activate,
                (_, _) => Dispatcher.InvokeAsync(() => tray?.Restore()), null, Timeout.Infinite, false);
        }
        catch (Exception ex)
        {
            MessageBox.Show("无法启动工作台。请检查本机存储空间和目录访问权限。\n\n" + ex.Message, "拾页", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (!e.Cancel) tray?.Dispose();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        watch?.Unregister(null);
        activate?.Dispose();
        tray?.Dispose();
        singleInstance?.Dispose();
        base.OnExit(e);
    }
}
