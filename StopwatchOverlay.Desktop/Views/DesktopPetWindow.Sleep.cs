using System.Diagnostics;
using Avalonia;

namespace StopwatchOverlay.Desktop.Views;

internal sealed partial class DesktopPetWindow
{
    private sealed record IdleSleep(string Animation, int AfterMs, string? WakeAnimation = null);

    private readonly IdleSleep? _idleSleep;
    private long _lastActivityAt;
    private bool _isWaking;

    private bool IsSleeping => _animationName == _idleSleep?.Animation;

    private void RememberPetActivity() => _lastActivityAt = Stopwatch.GetTimestamp();

    private void WakePet(bool animate = false)
    {
        if (animate && IsSleeping && _idleSleep?.WakeAnimation is { } wake)
        {
            Play(wake);
            _isWaking = true;
        }
        else if (IsSleeping || (_isWaking && !animate))
        {
            Play(_restingAnimation);
        }
        else
        {
            RememberPetActivity();
        }
    }

    private void UpdateIdleSleep(Point? pointer)
    {
        if (_idleSleep is not { } sleep || !IsVisible || _restingAnimation != Idle) return;

        double distance = IsSleeping ? LookEnterDistance : LookExitDistance;
        bool interacting = _dragPress != null || _dragMoved || ContextMenu?.IsOpen == true;
        if (interacting || (pointer is { } point && IsCursorNearPet(point, distance)))
        {
            WakePet(animate: !interacting);
            return;
        }

        if (_animationName == Idle && Stopwatch.GetElapsedTime(_lastActivityAt).TotalMilliseconds >= sleep.AfterMs)
            Play(sleep.Animation);
    }
}
