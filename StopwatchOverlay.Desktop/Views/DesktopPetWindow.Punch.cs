using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace StopwatchOverlay.Desktop.Views;

internal sealed partial class DesktopPetWindow
{
    private sealed record PunchPose(int X, int Y, int FistX, int FistY);
    private readonly (Point Fist, CroppedBitmap Image)[] _punchPoses;
    private readonly ScaleTransform _punchFacing = new(1, 1);
    private CroppedBitmap? _contactPose;
    private long? _hoverSince;
    private bool _punchedThisVisit;
    private bool _punchArmed;
    private int _punchCount;
    private (PixelPoint From, PixelPoint To, PixelPoint Last, long Start)? _cursorPush;
    private bool IsPunching => _animationName is "pistol_hit" or "pistol_practice";

    private bool CanPunch(bool buttonDown) =>
        !buttonDown && CanShowTools && !IsKeyboardControlled && !IsChoosingLedgeMonitor &&
        !_nativePointerOverTools && !Tools.IsPointerOver && !Tools.HasOpenTodoMenu &&
        !Tools.IsShowing(PetToolPanel.Stopwatch) && !Tools.IsShowing(PetToolPanel.Todos);

    private void ObservePunch(Point? pointer, bool buttonDown, long now)
    {
        if (pointer is { } away && !IsCursorNearPet(away, 20)) _punchedThisVisit = false;
        if (pointer is not { } point || !IsCursorNearPet(point, 8) || !CanPunch(buttonDown))
        {
            _hoverSince = null;
            _punchArmed = false;
            return;
        }
        if (_animationName is not (Idle or Working) || _punchedThisVisit)
        {
            _hoverSince = null;
            return;
        }
        _hoverSince ??= now;
        if (now - _hoverSince < 2500 || _punchPoses.Length == 0) return;

        _hoverSince = null;
        _punchedThisVisit = _punchArmed = true;
        _punchFacing.ScaleX = point.X < ClientSize.Width / 2 ? -1 : 1;
        Play(++_punchCount % 4 == 0 ? "pistol_practice" : "pistol_hit");
    }

    private void StrikeCursor()
    {
        var pointer = ReadPointer(out bool buttonDown, out var origin);
        if (ResolvePunch(pointer, buttonDown) is not { } target || target == origin || UsesWayland) return;
        HideTools();
        StartCursorPush(origin, target, Environment.TickCount64);
    }

    private void StartCursorPush(PixelPoint from, PixelPoint to, long now)
    {
        _cursorPush = (from, to, from, now);
        _lookTimer.Interval = TimeSpan.FromMilliseconds(15);
    }

    private void StopCursorPush()
    {
        if (_cursorPush == null) return;
        _cursorPush = null;
        _lookTimer.Interval = LookInterval;
    }

    private PixelPoint? StepCursorPush(PixelPoint? actual, bool buttonDown, long now)
    {
        if (_cursorPush is not { } push) return null;
        if (actual != push.Last || buttonDown || (!IsKeyboardControlled && !CanPunch(false)))
        {
            StopCursorPush();
            return null;
        }

        // Accelerate for 70 ms, then brake at one third the rate for 210 ms.
        double t = Math.Clamp((now - push.Start) / 280d, 0, 1);
        double distance = t < 0.25 ? 4 * t * t : 1 - (1 - t) * (1 - t) / 0.75;
        var next = new PixelPoint(
            push.From.X + (int)Math.Round((push.To.X - push.From.X) * distance),
            push.From.Y + (int)Math.Round((push.To.Y - push.From.Y) * distance));
        if (next == push.To) StopCursorPush();
        else _cursorPush = (push.From, push.To, next, push.Start);
        return next == actual ? null : next;
    }

    private void MoveCursor(PixelPoint target)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!SetCursorPos(target.X, target.Y)) StopCursorPush();
        }
        else if (_x11Display != 0 && !UsesWayland)
        {
            XWarpPointer(_x11Display, 0, _x11Root, 0, 0, 0, 0, target.X, target.Y);
            XFlush(_x11Display);
        }
    }

    private PixelPoint? ResolvePunch(Point? pointer, bool buttonDown)
    {
        if (!_punchArmed) return null;
        _punchArmed = false;
        if (pointer is not { } point || !IsCursorNearPet(point, 8) || !CanPunch(buttonDown)) return null;

        var size = ClientSize;
        double x = _punchFacing.ScaleX < 0 ? size.Width - point.X : point.X;
        if (x < size.Width / 2 - 4) return null;
        double y = point.Y - (_feetAligned ? _movementOffset.Y : 0);
        // Pick the closest illustrated contact pose without reshaping the arm or moving the window.
        var aim = new Point(256 * x / size.Width, 256 * y / size.Height);
        _contactPose = _punchPoses.MinBy(p => ((Vector)(p.Fist - aim)).Length).Image;

        return PunchDestination(point);
    }

    private PixelPoint? PunchDestination(Point point)
    {
        var size = ClientSize;
        var cursor = this.PointToScreen(point);
        if (Screens.ScreenFromPoint(cursor) is not { } screen) return null;
        var bounds = screen.Bounds;
        var direction = new Vector(point.X - size.Width / 2, point.Y - size.Height / 2);
        if (direction.Length < 4) direction = new Vector(_punchFacing.ScaleX, 0);
        if (!IsCursorNearPet(point, LookExitDistance + 4))
        {
            var nudge = direction * (64 * RenderScaling / direction.Length);
            return new PixelPoint(
                (int)Math.Round(Math.Clamp(cursor.X + nudge.X, bounds.X, bounds.Right - 1)),
                (int)Math.Round(Math.Clamp(cursor.Y + nudge.Y, bounds.Y, bounds.Bottom - 1)));
        }

        var topLeft = this.PointToScreen(default);
        var bottomRight = this.PointToScreen(new Point(size.Width, size.Height));
        int clearance = (int)Math.Ceiling((LookExitDistance + 4) * RenderScaling);
        int left = topLeft.X - clearance, right = bottomRight.X + clearance;
        int top = topLeft.Y - clearance, bottom = bottomRight.Y + clearance;
        double travel = double.PositiveInfinity;
        int nearest = int.MaxValue;
        PixelPoint? fallback = null;
        CheckExit(new PixelPoint(left, cursor.Y), cursor.X - left, -direction.X);
        CheckExit(new PixelPoint(right, cursor.Y), right - cursor.X, direction.X);
        CheckExit(new PixelPoint(cursor.X, top), cursor.Y - top, -direction.Y);
        CheckExit(new PixelPoint(cursor.X, bottom), bottom - cursor.Y, direction.Y);
        if (!double.IsFinite(travel)) return fallback;

        return new PixelPoint(
            (int)Math.Round(Math.Clamp(cursor.X + travel * direction.X, bounds.X, bounds.Right - 1)),
            (int)Math.Round(Math.Clamp(cursor.Y + travel * direction.Y, bounds.Y, bounds.Bottom - 1)));

        void CheckExit(PixelPoint exit, int distance, double outward)
        {
            if (exit.X < bounds.X || exit.X >= bounds.Right || exit.Y < bounds.Y || exit.Y >= bounds.Bottom) return;
            if (outward > 0) travel = Math.Min(travel, distance / outward);
            // If the punch is aimed off-screen, use the closest exit on the same monitor.
            if (distance >= nearest) return;
            nearest = distance;
            fallback = exit;
        }
    }

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("libX11.so.6")]
    private static extern int XWarpPointer(nint display, nuint from, nuint to, int x, int y, uint width, uint height, int destX, int destY);

    [DllImport("libX11.so.6")]
    private static extern int XFlush(nint display);
}
