using System.ComponentModel;
using System.Runtime.InteropServices;

namespace StopwatchOverlay.Desktop.Platform;

// Installed on the pet's UI thread only while playing. Every button press is forwarded normally.
internal sealed class WindowsPetClickObserver : IDisposable
{
    private readonly HookProc _callback;
    private nint _handle;

    internal WindowsPetClickObserver(nint pet, Action outsidePressed)
    {
        _callback = (code, message, data) =>
        {
            if (code >= 0 && message is 0x0201 or 0x0204 or 0x0207 or 0x020B)
            {
                var target = WindowFromPoint(Marshal.PtrToStructure<NativePoint>(data));
                if (GetAncestor(target, 2) != pet) outsidePressed();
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

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    private delegate nint HookProc(int code, nint message, nint data);
    [DllImport("kernel32", ExactSpelling = true)] private static extern nint GetModuleHandleW(nint name);
    [DllImport("user32", SetLastError = true)] private static extern nint SetWindowsHookExW(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32")] private static extern nint WindowFromPoint(NativePoint point);
    [DllImport("user32")] private static extern nint GetAncestor(nint window, uint flags);
}
