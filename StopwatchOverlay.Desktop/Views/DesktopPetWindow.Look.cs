using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using StopwatchOverlay.Desktop.Platform;

namespace StopwatchOverlay.Desktop.Views;

internal sealed partial class DesktopPetWindow
{
    private const double LookEnterDistance = 64;
    private const double LookExitDistance = 80;
    private const double LookCenterDeadZone = 8;
    private const double DirectionMarginDegrees = 3;
    private static readonly TimeSpan LookInterval = TimeSpan.FromMilliseconds(50);
    private readonly DispatcherTimer _lookTimer = new() { Interval = LookInterval };
    private readonly CroppedBitmap[] _lookFrames;
    private int _lookIndex = -1;
    private nint _x11Display;
    private nuint _x11Root;

    private void OpenCursorDisplay()
    {
        if (!OperatingSystem.IsLinux() || TryGetPlatformHandle()?.HandleDescriptor != "XID") return;
        _x11Display = XOpenDisplay(0);
        if (_x11Display != 0) _x11Root = XDefaultRootWindow(_x11Display);
    }

    private void RefreshLookTimer()
    {
        bool watchingIdle = _animationName == Idle && (_lookFrames.Length > 0 || _idleSleep != null);
        if (IsVisible && !IsKeyboardControlled && (OperatingSystem.IsWindows() || watchingIdle || _isFidgeting || IsSleeping || _animationName == Working || IsPunching))
            _lookTimer.Start();
        else
        {
            _lookTimer.Stop();
            StopCursorPush();
            _hoverSince = null;
            _punchArmed = false;
        }
    }

    private void SampleCursor()
    {
        var pointer = ReadPointer(out bool buttonDown, out var screen);
        long now = Environment.TickCount64;
        if (_cursorPush != null && StepCursorPush(pointer == null ? null : screen, buttonDown, now) is { } next)
            MoveCursor(next);
        UpdateIdleSleep(pointer);
        UpdateGlance(pointer);
        ObservePunch(pointer, buttonDown, now);
    }

    private Point? ReadPointer(out bool buttonDown, out PixelPoint screen)
    {
        buttonDown = false;
        screen = default;
        if (OperatingSystem.IsWindows() && GetCursorPos(out var cursor))
        {
            screen = new PixelPoint(cursor.X, cursor.Y);
            var point = this.PointToClient(screen);
            UpdateNativeToolPointer(WindowsPetClickObserver.TopLevelAt(cursor.X, cursor.Y));
            if (IsKeyboardControlled || _cursorPush != null || IsCursorNearPet(point, 8))
                buttonDown = GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0 || GetAsyncKeyState(4) < 0
                    || GetAsyncKeyState(5) < 0 || GetAsyncKeyState(6) < 0;
            return point;
        }
        if (_x11Display != 0 && XQueryPointer(_x11Display, _x11Root, out _, out _,
            out int x, out int y, out _, out _, out uint mask) != 0)
        {
            buttonDown = (mask & 0x1f00) != 0;
            screen = new PixelPoint(x, y);
            return this.PointToClient(screen);
        }
        return null;
    }

    private void UpdateGlance(Point? pointer)
    {
        bool canGlance = IsVisible && _animationName == Idle && _lookFrames.Length > 0
            && !IsKeyboardControlled && _dragPress == null && !_dragMoved && ContextMenu?.IsOpen != true;
        int next = canGlance && pointer is { } point ? SelectLookDirection(point) : -1;
        if (next == _lookIndex) return;
        _lookIndex = next;
        PresentFrame();
    }

    private int SelectLookDirection(Point pointer)
    {
        var size = ClientSize;
        double distance = _lookIndex < 0 ? LookEnterDistance : LookExitDistance;
        if (!IsCursorNearPet(pointer, distance)) return -1;

        var offset = pointer - new Point(size.Width / 2, size.Height / 2);
        if (offset.X * offset.X + offset.Y * offset.Y <= LookCenterDeadZone * LookCenterDeadZone) return -1;

        double step = 360.0 / _lookFrames.Length;
        double angle = (Math.Atan2(offset.X, -offset.Y) * 180 / Math.PI + 360) % 360;
        if (_lookIndex >= 0 && Math.Abs(Math.IEEERemainder(angle - _lookIndex * step, 360)) <= step / 2 + DirectionMarginDegrees)
            return _lookIndex;
        return (int)Math.Floor((angle + step / 2) / step) % _lookFrames.Length;
    }

    private bool IsCursorNearPet(Point pointer, double distance)
    {
        var size = ClientSize;
        double outsideX = Math.Max(0, Math.Max(-pointer.X, pointer.X - size.Width));
        double outsideY = Math.Max(0, Math.Max(-pointer.Y, pointer.Y - size.Height));
        return outsideX * outsideX + outsideY * outsideY <= distance * distance;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPosition
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out CursorPosition position);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("libX11.so.6")]
    private static extern nint XOpenDisplay(nint name);

    [DllImport("libX11.so.6")]
    private static extern nuint XDefaultRootWindow(nint display);

    [DllImport("libX11.so.6")]
    private static extern int XQueryPointer(nint display, nuint window, out nuint root, out nuint child,
        out int rootX, out int rootY, out int windowX, out int windowY, out uint mask);

    [DllImport("libX11.so.6")]
    private static extern int XCloseDisplay(nint display);
}
