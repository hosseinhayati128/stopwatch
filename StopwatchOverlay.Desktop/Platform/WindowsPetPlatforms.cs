using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Avalonia;

namespace StopwatchOverlay.Desktop.Platform;

[SupportedOSPlatform("windows")]
internal sealed partial class WindowsPetPlatforms
{
    internal readonly record struct DesktopWindow(nint Handle, PixelRect Bounds);
    private readonly record struct WindowControls(DesktopWindow Window, PixelRect[]? Bounds, long ReadAt);

    private Task<WindowControls[]>? _controlScan;
    private readonly Dictionary<nint, WindowControls> _controls = new();
    private DesktopPetPlatform[] _platforms = [];
    private long _lastWindowScan, _lastControlScan;
    private nint _lastForeground;

    internal IReadOnlyList<DesktopPetPlatform> Update(PixelRect area, nint pet, PixelPoint position)
    {
        long now = Stopwatch.GetTimestamp();
        if (_lastWindowScan != 0 && Stopwatch.GetElapsedTime(_lastWindowScan, now).TotalMilliseconds < 120)
            return _platforms;

        _lastWindowScan = now;
        var windows = CaptureWindows(area, pet);
        if (_controlScan?.IsCompletedSuccessfully == true)
        {
            foreach (var controls in _controlScan.Result)
                if (controls.Bounds != null) _controls[controls.Window.Handle] = controls;
            _controlScan = null;
        }
        else if (_controlScan?.IsFaulted == true)
        {
            _ = _controlScan.Exception;
            _controlScan = null;
        }
        nint foreground = GetForegroundWindow();
        if (_controlScan == null && (foreground != _lastForeground || _lastControlScan == 0
            || Stopwatch.GetElapsedTime(_lastControlScan, now).TotalMilliseconds >= 650))
        {
            _lastForeground = foreground;
            _lastControlScan = now;
            var nearby = windows.OrderBy(window => window.Handle == foreground ? 0 : 1)
                .ThenBy(window => DistanceSquared(position, window.Bounds)).Take(3).ToArray();
            _controlScan = Task.Run(() => nearby.Select(window =>
                new WindowControls(window, CaptureControls(window.Handle), Stopwatch.GetTimestamp())).ToArray());
        }

        foreach (var (handle, controls) in _controls)
            if (Stopwatch.GetElapsedTime(controls.ReadAt, now) > TimeSpan.FromSeconds(2))
                _controls.Remove(handle);
        var platforms = new List<DesktopPetPlatform>();
        for (int i = 0; i < windows.Length; i++)
        {
            var window = windows[i];
            var above = windows.AsSpan(0, i);
            AddVisibleTop(platforms, window.Bounds, area, above);
            if (_controls.TryGetValue(window.Handle, out var controls) &&
                controls.Window == window && controls.Bounds is { } bounds)
            {
                foreach (var rect in bounds)
                {
                    if (rect.Y <= window.Bounds.Y || rect.Y >= window.Bounds.Bottom) continue;
                    AddVisibleTop(platforms, rect.Intersect(window.Bounds), area, above);
                }
            }
        }
        return _platforms = [.. platforms.Distinct()];
    }

    private static double DistanceSquared(PixelPoint position, PixelRect rect)
    {
        double x = position.X - (double)Math.Clamp(position.X, rect.X, rect.Right);
        double y = position.Y - (double)Math.Clamp(position.Y, rect.Y, rect.Bottom);
        return x * x + y * y;
    }

    private static void AddVisibleTop(List<DesktopPetPlatform> result, PixelRect rect, PixelRect area,
        ReadOnlySpan<DesktopWindow> above)
    {
        if (rect.Y < area.Y || rect.Y >= area.Bottom || rect.Height < 1) return;
        int left = Math.Max(rect.X, area.X), right = Math.Min(rect.Right, area.Right);
        while (left < right)
        {
            int visibleTo = right, coveredTo = left;
            foreach (var cover in above)
            {
                var b = cover.Bounds;
                if (rect.Y < b.Y || rect.Y >= b.Bottom || b.Right <= left || b.X >= right) continue;
                if (b.X <= left) coveredTo = Math.Max(coveredTo, b.Right);
                else visibleTo = Math.Min(visibleTo, b.X);
            }
            if (coveredTo > left)
            {
                left = coveredTo;
                continue;
            }
            if (visibleTo - left >= 8)
                result.Add(new DesktopPetPlatform(left, visibleTo, rect.Y)
                {
                    LeftCorner = left == rect.X && left > area.X,
                    RightCorner = visibleTo == rect.Right && visibleTo < area.Right
                });
            left = visibleTo;
        }
    }

    internal static DesktopWindow[] CaptureWindows(PixelRect area, nint pet)
    {
        var windows = new List<DesktopWindow>();
        var className = new StringBuilder(128);
        EnumWindows((hwnd, state) =>
        {
            if (hwnd == pet || !IsWindowVisible(hwnd) || IsIconic(hwnd) ||
                (GetWindowCloaked(hwnd, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0)) return true;
            bool hasFrame = GetVisibleBounds(hwnd, 9, out var rect, Marshal.SizeOf<NativeRect>()) == 0
                && rect.Right > rect.Left && rect.Bottom > rect.Top;
            if (!hasFrame && !GetWindowRect(hwnd, out rect))
                return true;
            if (rect.Right - rect.Left < 8 || rect.Bottom - rect.Top < 8) return true;
            var bounds = rect.ToPixelRect();
            if (!bounds.Intersects(area)) return true;
            GetClassName(hwnd, className, className.Capacity);
            if (className.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
                return true;
            windows.Add(new DesktopWindow(hwnd, bounds));
            return true;
        }, 0);
        return [.. windows];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;

        internal readonly PixelRect ToPixelRect() => new(Left, Top, Math.Max(0, Right - Left), Math.Max(0, Bottom - Top));
    }

    private delegate bool WindowVisitor(nint hwnd, nint state);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowVisitor visitor, nint state);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder name, int capacity);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out NativeRect rect);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int GetVisibleBounds(nint window, int attribute, out NativeRect rect, int size);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int GetWindowCloaked(nint window, int attribute, out int cloaked, int size);
}
