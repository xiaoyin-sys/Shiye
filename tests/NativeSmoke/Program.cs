using System.Text.Json;
using Microsoft.Win32;
using Shiye.Browser;

// Control console for run.mjs. Use a new HKCU host name for each isolated
// browser, never the product registration or a user's application database.
if (args.Length != 1 || args[0] is not ("chrome" or "edge")) return 1;
var browser = args[0];
var host = "com.shiye.test_" + Guid.NewGuid().ToString("N");
var vendor = browser == "chrome" ? @"Google\Chrome" : @"Microsoft\Edge";
var registration = $@"Software\{vendor}\NativeMessagingHosts\{host}";
var manifestPath = Path.Combine(AppContext.BaseDirectory, host + ".json");
var exe = Path.Combine(AppContext.BaseDirectory, "Shiye.Bridge.exe");
if (!File.Exists(exe)) throw new FileNotFoundException(exe);
using (var manifest = new FileStream(manifestPath, FileMode.CreateNew, FileAccess.Write))
    JsonSerializer.Serialize(manifest, new
    {
        name = host, description = "Shiye isolated native smoke test",
        path = exe, type = "stdio",
        allowed_origins = new[] { "chrome-extension://ckpnjnncekeidlkljdhgbdpfbaodojkp/" }
    });

bool created = false;
BrowserService? desktop = null;
try
{
    using (var existing = Registry.CurrentUser.OpenSubKey(registration))
        if (existing != null) throw new InvalidOperationException("Unexpected registry collision");
    using (var key = Registry.CurrentUser.CreateSubKey(registration))
    {
        if (key.ValueCount != 0 || key.SubKeyCount != 0)
            throw new InvalidOperationException("Refusing to change a pre-existing registration");
        created = true;
        key.SetValue("", manifestPath, RegistryValueKind.String);
    }
    desktop = new BrowserService();
    Console.WriteLine(host);
    // Standard input is only the test harness control stream. Browser traffic
    // travels via the real extension, native host process and named pipe.
    while (Console.ReadLine() is { } line)
    {
        if (line == "stop") break;
        if (line == "restart")
        {
            desktop.Dispose();
            desktop = new BrowserService();
            Console.WriteLine("restarted");
            continue;
        }
        if (line == "status")
        {
            Console.WriteLine(desktop.IsConnected(browser) ? "connected" : "waiting");
            continue;
        }
        if (!desktop.IsConnected(browser) || !Uri.TryCreate(line, UriKind.Absolute, out var target)
            || target.Host != "127.0.0.1" || target.Scheme != "http")
            throw new InvalidOperationException("Only connected, isolated loopback tests are allowed");
        Console.WriteLine(await desktop.OpenAsync(browser, "expense", line, CancellationToken.None));
    }
}
finally
{
    desktop?.Dispose();
    if (created)
    {
        using (var key = Registry.CurrentUser.OpenSubKey(registration, writable: true))
        {
            if (key?.GetValue(null) as string == manifestPath)
                key.DeleteValue("", throwOnMissingValue: false);
            if (key is { ValueCount: 0, SubKeyCount: 0 })
                Registry.CurrentUser.DeleteSubKey(registration, throwOnMissingSubKey: false);
        }
    }
    File.Delete(manifestPath);
    using var check = Registry.CurrentUser.OpenSubKey(registration);
    if (check != null || File.Exists(manifestPath))
        throw new IOException("Cleanup incomplete for " + host);
}
return 0;
