using System.Diagnostics;
using Avalonia;

namespace StopwatchOverlay.Desktop.Views;

internal sealed partial class DesktopPetWindow
{
    private sealed record IdleSleep(string Animation, int AfterMs);

    private readonly IdleSleep? _idleSleep;
    private long _lastActivityAt;

    private bool IsSleeping => _animationName == _idleSleep?.Animation;

    private void RememberPetActivity() => _lastActivityAt = Stopwatch.GetTimestamp();

    private void WakePet()
    {
        if (IsSleeping) Play(_restingAnimation);
        else RememberPetActivity();
    }

    private void UpdateIdleSleep(Point? pointer)
    {
        if (_idleSleep is not { } sleep || !IsVisible || _restingAnimation != Idle) return;

        double distance = IsSleeping ? LookEnterDistance : LookExitDistance;
        if ((pointer is { } point && IsCursorNearPet(point, distance))
            || _dragPress != null || _dragMoved || ContextMenu?.IsOpen == true)
        {
            WakePet();
            return;
        }

        if (_animationName == Idle && Stopwatch.GetElapsedTime(_lastActivityAt).TotalMilliseconds >= sleep.AfterMs)
            Play(sleep.Animation);
    }
}
