using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace Shiye.Browser;

internal static class WindowsIntegration
{
    private static readonly string[] RegistryKeys =
    [
        $@"Software\Google\Chrome\NativeMessagingHosts\{Protocol.Host}",
        $@"Software\Microsoft\Edge\NativeMessagingHosts\{Protocol.Host}"
    ];

    private static string Manifest => Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "Shiye", "NativeMessaging", Protocol.Host + ".json");
    private static string Bridge => Path.Combine(AppContext.BaseDirectory, Protocol.Exe);

    internal static byte[] HostManifest() => JsonSerializer.SerializeToUtf8Bytes(new
    {
        name = Protocol.Host,
        description = "Shiye desktop browser bridge",
        path = Bridge,
        type = "stdio",
        allowed_origins = new[] { Protocol.Origin }
    }, new JsonSerializerOptions { WriteIndented = true });

    public static void Register()
    {
        if (!File.Exists(Bridge))
            throw new InvalidOperationException("缺少 Shiye.Bridge.exe，请使用完整的拾页安装包。");

        try
        {
            string path = Manifest;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            byte[] bytes = HostManifest();
            if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
            {
                string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllBytes(temporary, bytes);
                    File.Move(temporary, path, true);
                }
                finally { File.Delete(temporary); }
            }

            foreach (var keyName in RegistryKeys)
            {
                using var key = Registry.CurrentUser.CreateSubKey(keyName, writable: true);
                if (!string.Equals(key.GetValue(null) as string, path, StringComparison.OrdinalIgnoreCase))
                    key.SetValue("", path, RegistryValueKind.String);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new InvalidOperationException("无法注册本机通信程序，请检查当前用户的文件和注册表权限。", ex);
        }
    }

    public static void Unregister()
    {
        string path = Manifest;
        // Another installation might already have taken over this user's
        // registration. Leave all unrelated settings and local account data.
        if (File.Exists(path))
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(path));
            if (!string.Equals(json.RootElement.Text("path"), Bridge, StringComparison.OrdinalIgnoreCase)) return;
        }
        foreach (var keyName in RegistryKeys)
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyName, writable: true);
            if (!string.Equals(key?.GetValue(null) as string, path, StringComparison.OrdinalIgnoreCase)) continue;
            key!.DeleteValue("", throwOnMissingValue: false);
            if (key.ValueCount == 0 && key.SubKeyCount == 0)
                Registry.CurrentUser.DeleteSubKey(keyName, throwOnMissingSubKey: false);
        }
        File.Delete(path);
    }

    public static string Label(string browser) => browser == "edge" ? "Edge" : "Chrome";

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint processId);

    // When the click originates in the foreground client, let the selected
    // browser focus its window. This temporary permission expires on user input.
    public static void PermitFocus(string browser)
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint active);
        if (active != Environment.ProcessId || Find(browser) is not { } path) return;
        if (FindWindowProcess(path) is { } pid)
            AllowSetForegroundWindow((uint)pid);
    }

    public static string? Find(string browser)
    {
        string exe = browser == "edge" ? "msedge.exe" : "chrome.exe";
        string subdirectory = browser == "edge" ? @"Microsoft\Edge\Application" : @"Google\Chrome\Application";
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
                                        Environment.SpecialFolder.LocalApplicationData })
        {
            string root = Environment.GetFolderPath(folder);
            if (string.IsNullOrWhiteSpace(root)) continue;
            string path = Path.Combine(root, subdirectory, exe);
            if (File.Exists(path)) return path;
        }

        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var registry = RegistryKey.OpenBaseKey(hive, view);
                using var key = registry.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exe}");
                string? path = (key?.GetValue(null) as string)?.Trim().Trim('"');
                if (path != null && Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\")
                        && Path.GetFileName(path).Equals(exe, StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                    return path;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // A policy may hide an App Paths entry from this Windows user.
            }
        }
        return null;
    }

    // An installed browser may still have a background process after its last
    // window closed. Start it in that case, but never spawn extra blank windows
    // if it is already visible and the extension is simply missing.
    public static int? FindWindowProcess(string executable)
    {
        using var current = Process.GetCurrentProcess();
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executable));
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    if (process.SessionId == current.SessionId && process.MainWindowHandle != IntPtr.Zero &&
                        string.Equals(process.MainModule?.FileName, executable, StringComparison.OrdinalIgnoreCase))
                        return process.Id;
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // The browser may have closed during enumeration.
                }
            }
            return null;
        }
        finally { foreach (var process in processes) process.Dispose(); }
    }
}
