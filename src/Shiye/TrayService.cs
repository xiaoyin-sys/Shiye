using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Windows;
using Forms = System.Windows.Forms;

namespace Shiye;

internal sealed class TrayService : IDisposable
{
    readonly MainWindow window;
    Forms.NotifyIcon? tray;
    Forms.ContextMenuStrip? menu;
    Icon? icon;
    bool disposed;
    bool explained;

    internal TrayService(MainWindow window, bool showIcon = true)
    {
        this.window = window;
        window.Closed += OnClosed;
        try { CreateIcon(showIcon); }
        catch (Exception ex)
        {
            // Leave normal close behavior intact if the shell icon is unavailable.
            Debug.WriteLine(ex);
            ReleaseIcon();
            if (!showIcon) throw;
            window.CloseButton.ToolTip = "退出程序";
            window.CloseButton.Label("退出程序");
            return;
        }
        window.Closing += OnClosing;
    }

    void CreateIcon(bool showIcon)
    {
        var uri = new Uri("pack://application:,,,/Shiye;component/Assets/Shiye.ico");
        using var stream = Application.GetResourceStream(uri).Stream;
        icon = new Icon(stream, Forms.SystemInformation.SmallIconSize);
        menu = new Forms.ContextMenuStrip();
        menu.Items.Add("打开拾页", null, (_, _) => window.Dispatcher.InvokeAsync(Restore));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出程序", null, (_, _) => window.Dispatcher.InvokeAsync(ExitProgram));
        tray = new Forms.NotifyIcon { Icon = icon, Text = "拾页 · 个人工作台", ContextMenuStrip = menu };
        tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) Restore();
        };
        tray.BalloonTipClicked += (_, _) => Restore();
        tray.Visible = showIcon;
    }

    void OnClosing(object? sender, CancelEventArgs e)
    {
        e.Cancel = true;
        window.Hide();
        if (!explained && tray is { Visible: true })
        {
            explained = true;
            try
            {
                tray.ShowBalloonTip(3000, "拾页已隐藏到系统托盘",
                    "单击图标打开拾页，右键选择「退出程序」可完全退出。", Forms.ToolTipIcon.Info);
            }
            catch (InvalidOperationException) { /* Notifications may be unavailable. */ }
        }
    }

    internal void Restore()
    {
        if (!disposed) window.RestoreWindow();
    }

    internal void ExitProgram()
    {
        if (disposed) return;
        if (!window.CanExitWithPages()) return;
        window.Closing -= OnClosing;
        window.Close();
    }

    void OnClosed(object? sender, EventArgs e) => Dispose();

    void ReleaseIcon()
    {
        tray?.Dispose();
        menu?.Dispose();
        icon?.Dispose();
        tray = null;
        menu = null;
        icon = null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        window.Closing -= OnClosing;
        window.Closed -= OnClosed;
        ReleaseIcon();
    }
}
