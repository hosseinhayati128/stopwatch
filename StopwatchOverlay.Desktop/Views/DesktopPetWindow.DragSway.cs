using System;
using System.Diagnostics;
using Avalonia.Media;
using Avalonia.Threading;

namespace StopwatchOverlay.Desktop.Views;

internal sealed partial class DesktopPetWindow
{
    private readonly double _dragSwayDegrees;
    private readonly RotateTransform _dragRotation = new();
    private readonly DispatcherTimer _dragSwayTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private long _lastSwaySample;
    private int _lastSwayX;

    private void RefreshDragSway()
    {
        bool held = _dragSwayDegrees > 0 && _nativeDragOrigin.HasValue && _animationName == _dragAnimation;
        if (held == _dragSwayTimer.IsEnabled) return;

        _dragRotation.Angle = 0;
        if (held)
        {
            _sprite.RenderTransform = _dragRotation;
            _lastSwaySample = 0;
            SampleDragSway();
            _dragSwayTimer.Start();
        }
        else
        {
            _dragSwayTimer.Stop();
            _sprite.RenderTransform = null;
        }
    }

    private void SampleDragSway()
    {
        if (!_pinNativeDrag) UpdateDragSway(Position.X, Stopwatch.GetTimestamp());
        else if (GetCursorPos(out var cursor)) UpdateDragSway(cursor.X, Stopwatch.GetTimestamp());
    }

    private void UpdateDragSway(int cursorX, long now)
    {
        if (_lastSwaySample != 0 && now > _lastSwaySample)
        {
            double seconds = Stopwatch.GetElapsedTime(_lastSwaySample, now).TotalSeconds;
            double speed = (cursorX - (double)_lastSwayX) / (RenderScaling * seconds);
            // Positive screen rotation moves the dangling feet left as the grip moves right.
            double target = _dragSwayDegrees * Math.Clamp(speed / 650, -1, 1);
            double angle = target + (_dragRotation.Angle - target) * Math.Exp(-seconds / 0.09);
            _dragRotation.Angle = Math.Abs(angle) < 0.02 ? 0 : angle;
        }
        _lastSwayX = cursorX;
        _lastSwaySample = now;
    }
}
