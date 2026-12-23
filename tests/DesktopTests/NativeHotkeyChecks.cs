using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Shiye;

internal static class NativeHotkeyChecks
{
    const ModifierKeys Ctrl = ModifierKeys.Control, Alt = ModifierKeys.Alt, Shift = ModifierKeys.Shift;
    const ModifierKeys All = Ctrl | Alt | Shift;
    const int ProbeId = 0xBFFE;

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UnregisterHotKey(nint hwnd, int id);

    [DllImport("user32.dll")]
    static extern nint SendMessageW(nint hwnd, uint message, nint wParam, nint lParam);

    internal static void Run(Window window, Action<bool> check)
    {
        check(GlobalHotkeys.FromKey(Key.A, Ctrl) == "Ctrl+A");
        check(GlobalHotkeys.FromKey(Key.Z, Alt | Shift) == "Alt+Shift+Z");
        check(GlobalHotkeys.FromKey(Key.D0, Ctrl | Alt) == "Ctrl+Alt+0");
        check(GlobalHotkeys.FromKey(Key.D9, Alt) == "Alt+9");
        check(GlobalHotkeys.FromKey(Key.F1, Ctrl | Shift) == "Ctrl+Shift+F1");
        check(GlobalHotkeys.FromKey(Key.F11, All) == "Ctrl+Alt+Shift+F11");
        foreach (var (key, modifiers) in new[] {
            (Key.F, Ctrl), (Key.N, Ctrl), (Key.K, Ctrl), (Key.F4, Alt), (Key.F12, All),
            (Key.A, ModifierKeys.None), (Key.A, Shift), (Key.A, Ctrl | ModifierKeys.Windows),
            (Key.LeftCtrl, Ctrl), (Key.System, Alt), (Key.NumPad1, Ctrl), (Key.Space, Alt) })
            check(GlobalHotkeys.FromKey(key, modifiers) == null);

        // EnsureHandle creates our private HWND without showing or activating the window.
        var hidden = new Window { Owner = window, ShowInTaskbar = false, ShowActivated = false, Left = -5000, Top = -4000 };
        try
        {
            var hwnd = new WindowInteropHelper(hidden).EnsureHandle();
            var calls = new List<string>();
            using var hotkeys = new GlobalHotkeys(hidden, calls.Add);
            foreach (var invalid in new[] { "", "Ctrl+N", "Alt+Ctrl+G", "Ctrl+Ctrl+A", "Ctrl+d", "Alt+D9", "Ctrl+F12" })
                check(Throws<ArgumentException>(() => hotkeys.Set("launcher", invalid)));

            bool Available(Key key, Action? whileHeld = null)
            {
                if (!RegisterHotKey(hwnd, ProbeId, (uint)All | 0x4000, (uint)KeyInterop.VirtualKeyFromKey(key)))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == 1409) return false;
                    throw new Win32Exception(error);
                }
                try { whileHeld?.Invoke(); }
                finally
                {
                    if (!UnregisterHotKey(hwnd, ProbeId)) throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                return true;
            }

            // Only route WM_HOTKEY to the private HWND. No simulated keyboard input.
            void Dispatch(int id, Key key) =>
                SendMessageW(hwnd, 0x0312, id, (KeyInterop.VirtualKeyFromKey(key) << 16) | (int)All);

            Key[] candidates = [Key.F9, Key.F10, Key.F11, Key.F8, Key.F7, Key.F6, Key.F5, Key.F3, Key.F2, Key.F1];
            var free = candidates.Where(k => Available(k)).Take(3).ToArray();
            if (free.Length < 3) throw new InvalidOperationException("无法找到三个空闲的测试快捷键。");
            string Shortcut(int index) => GlobalHotkeys.FromKey(free[index], All)!;
            hotkeys.Set("launcher", Shortcut(0));
            hotkeys.Set("app", Shortcut(1));
            hotkeys.Set("app", Shortcut(1));
            check(!Available(free[0]) && !Available(free[1]));
            check(Throws<InvalidOperationException>(() => hotkeys.Set("app", Shortcut(0))));
            check(Available(free[2], () =>
                check(Throws<InvalidOperationException>(() => hotkeys.Set("app", Shortcut(2))))));
            check(!Available(free[1]));

            // A fresh instance assigns IDs 1 and 2 to the first two registrations.
            Dispatch(1, free[0]);
            Dispatch(2, free[1]);
            check(calls.SequenceEqual(["launcher", "app"]));
            hotkeys.ClearApps();
            check(!Available(free[0]) && Available(free[1]));
            Dispatch(2, free[1]);
            Dispatch(1, free[0]);
            check(calls.SequenceEqual(["launcher", "app", "launcher"]));
            hotkeys.Set("app", Shortcut(1));
            hotkeys.Set("app", Shortcut(2));
            check(Available(free[1]) && !Available(free[2]));
            hotkeys.Set("app", null);
            check(Available(free[2]));
            hotkeys.Set("app", Shortcut(1));
            hotkeys.Dispose();
            Dispatch(1, free[0]);
            check(calls.Count == 3 && Available(free[0]) && Available(free[1]));
            check(Throws<ObjectDisposedException>(() => hotkeys.Set("app", Shortcut(1))));
        }
        finally { hidden.Close(); }
    }

    static bool Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return true; }
        return false;
    }
}
