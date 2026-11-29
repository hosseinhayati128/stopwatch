using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace StopwatchOverlay.Desktop.Views;

internal sealed partial class DesktopPetWindow
{
    private const double LookEnterDistance = 64;
    private const double LookExitDistance = 80;
    private const double LookCenterDeadZone = 8;
    private const double DirectionMarginDegrees = 3;
    private readonly DispatcherTimer _lookTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly CroppedBitmap[] _lookFrames;
    private int _lookIndex = -1;

    private void RefreshLookTimer()
    {
        bool watchingIdle = _animationName == Idle && (_lookFrames.Length > 0 || _idleSleep != null);
        if (OperatingSystem.IsWindows() && IsVisible && (watchingIdle || _isFidgeting || IsSleeping))
            _lookTimer.Start();
        else
            _lookTimer.Stop();
    }

    private void SampleCursor()
    {
        Point? pointer = GetCursorPos(out var cursor)
            ? this.PointToClient(new PixelPoint(cursor.X, cursor.Y))
            : null;
        UpdateIdleSleep(pointer);
        UpdateGlance(pointer);
    }

    private void UpdateGlance(Point? pointer)
    {
        bool canGlance = IsVisible && _animationName == Idle && _lookFrames.Length > 0
            && _dragPress == null && !_dragMoved && ContextMenu?.IsOpen != true;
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
}
