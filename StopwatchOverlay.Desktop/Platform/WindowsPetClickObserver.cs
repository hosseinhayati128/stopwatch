using System.ComponentModel;
using System.Runtime.InteropServices;

namespace StopwatchOverlay.Desktop.Platform;

// Installed on the pet's UI thread while playing or while a tool panel is pinned by a shortcut.
internal sealed class WindowsPetClickObserver : IDisposable
{
    private readonly HookProc _callback;
    private nint _handle;

    internal WindowsPetClickObserver(nint pet, Action outsidePressed, nint popup = 0)
    {
        _callback = (code, message, data) =>
        {
            if (code >= 0 && message is 0x0201 or 0x0204 or 0x0207 or 0x020B)
            {
                var point = Marshal.PtrToStructure<NativePoint>(data);
                var target = TopLevelAt(point.X, point.Y);
                if (target != pet && !IsInPopup(target, popup)) outsidePressed();
            }
            return CallNextHookEx(0, code, message, data);
        };
        _handle = SetWindowsHookExW(14, _callback, GetModuleHandleW(0), 0);
        if (_handle == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public void Dispose()
    {
        if (_handle == 0) return;
        UnhookWindowsHookEx(_handle);
        _handle = 0;
    }

    internal static nint TopLevelAt(int x, int y) => GetAncestor(WindowFromPoint(new NativePoint { X = x, Y = y }), 2);

    private static bool IsInPopup(nint target, nint popup)
    {
        if (popup == 0) return false;
        // A priority menu can have its own native window owned by the tool panel.
        for (var window = target; window != 0; window = GetWindow(window, 4))
            if (window == popup) return true;
        return false;
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    private delegate nint HookProc(int code, nint message, nint data);
    [DllImport("kernel32", ExactSpelling = true)] private static extern nint GetModuleHandleW(nint name);
    [DllImport("user32", SetLastError = true)] private static extern nint SetWindowsHookExW(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32")] private static extern nint WindowFromPoint(NativePoint point);
    [DllImport("user32")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32")] private static extern nint GetWindow(nint window, uint command);
}
