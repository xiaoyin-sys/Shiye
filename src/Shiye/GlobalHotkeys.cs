using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Shiye;

internal interface IGlobalHotkeys : IDisposable
{
    void Set(string target, string? shortcut);
    void ClearApps();
}

internal sealed class GlobalHotkeys : IGlobalHotkeys
{
    const int WmHotkey = 0x0312;
    const uint ModNoRepeat = 0x4000;
    const int MaxId = 0xBFFF;
    const ModifierKeys Ctrl = ModifierKeys.Control, Alt = ModifierKeys.Alt, Shift = ModifierKeys.Shift;

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(nint hwnd, int id);

    readonly HwndSource source;
    readonly Action<string> triggered;
    readonly Dictionary<string, (int Id, string Shortcut)> bindings = new();
    readonly Dictionary<int, string> targets = new();
    int lastId;
    bool disposed;

    internal GlobalHotkeys(Window window, Action<string> triggered)
    {
        source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)
            ?? throw new InvalidOperationException("窗口尚未就绪，无法设置全局快捷键。");
        this.triggered = triggered;
        source.AddHook(WindowProc);
    }

    internal static string? FromKey(Key key, ModifierKeys modifiers)
    {
        if ((modifiers & (Ctrl | Alt)) == 0 || (modifiers & ~(Ctrl | Alt | Shift)) != 0)
            return null;
        if (modifiers == Ctrl && key is Key.N or Key.K or Key.F || modifiers == Alt && key == Key.F4)
            return null;
        string? name = key switch
        {
            >= Key.A and <= Key.Z or >= Key.F1 and <= Key.F11 => key.ToString(),
            >= Key.D0 and <= Key.D9 => key.ToString()[1..],
            _ => null
        };
        if (name == null) return null;
        return ((modifiers & Ctrl) != 0 ? "Ctrl+" : "") +
               ((modifiers & Alt) != 0 ? "Alt+" : "") +
               ((modifiers & Shift) != 0 ? "Shift+" : "") + name;
    }

    static (uint Modifiers, uint Key) Parse(string shortcut)
    {
        string[] parts = shortcut.Split('+');
        var modifiers = ModifierKeys.None;
        if (parts.Contains("Ctrl")) modifiers |= Ctrl;
        if (parts.Contains("Alt")) modifiers |= Alt;
        if (parts.Contains("Shift")) modifiers |= Shift;
        string main = parts[^1];
        if (main.Length == 1 && char.IsAsciiDigit(main[0])) main = "D" + main;
        if (!Enum.TryParse<Key>(main, out var key) || FromKey(key, modifiers) != shortcut)
            throw new ArgumentException("此快捷键不可用，请用 Ctrl 或 Alt 搭配字母、数字或 F1 至 F11，可加 Shift。");
        // WPF ModifierKeys uses the Win32 MOD_ALT, MOD_CONTROL and MOD_SHIFT bit values.
        return ((uint)modifiers | ModNoRepeat, (uint)KeyInterop.VirtualKeyFromKey(key));
    }

    public void Set(string target, string? shortcut)
    {
        ObjectDisposedException.ThrowIf(disposed || source.IsDisposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        if (shortcut == null) { Remove(target); return; }
        if (bindings.TryGetValue(target, out var current) && current.Shortcut == shortcut) return;
        var (modifiers, key) = Parse(shortcut);
        if (bindings.Values.Any(b => b.Shortcut == shortcut))
            throw new InvalidOperationException($"「{shortcut}」已被拾页中的其他操作使用，请换一个组合。");

        // Give the new binding a fresh ID so registration failure leaves the old one active.
        if (targets.Count == MaxId) throw new InvalidOperationException("全局快捷键数量已达上限。");
        do { lastId = lastId % MaxId + 1; } while (targets.ContainsKey(lastId));
        if (!RegisterHotKey(source.Handle, lastId, modifiers, key))
            throw new InvalidOperationException(Marshal.GetLastWin32Error() == 1409
                ? $"「{shortcut}」已被系统或其他程序占用，请换一个组合。"
                : $"系统无法注册「{shortcut}」，请换一个组合。");
        Remove(target);
        bindings.Add(target, (lastId, shortcut));
        targets.Add(lastId, target);
    }

    void Remove(string target)
    {
        if (!bindings.Remove(target, out var binding)) return;
        targets.Remove(binding.Id);
        if (!source.IsDisposed) UnregisterHotKey(source.Handle, binding.Id);
    }

    nint WindowProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WmHotkey && targets.TryGetValue((int)wParam, out var target))
        {
            handled = true;
            triggered(target);
        }
        return 0;
    }

    public void ClearApps()
    {
        foreach (string target in bindings.Keys.ToArray())
            if (target != "launcher") Remove(target);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (!source.IsDisposed) source.RemoveHook(WindowProc);
        foreach (string target in bindings.Keys.ToArray()) Remove(target);
    }
}
