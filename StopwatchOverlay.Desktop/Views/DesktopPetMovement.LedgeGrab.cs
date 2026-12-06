using Avalonia;
using StopwatchOverlay.Desktop.Platform;

namespace StopwatchOverlay.Desktop.Views;

internal sealed partial class DesktopPetMovement
{
    internal readonly record struct LedgePose(Point Anchor, double HoldSeconds);
    internal IReadOnlyList<LedgePose> LedgePoses { get; set; } = [];
    internal bool IsGrabbing => _grip != null;

    private readonly record struct Grip(int X, int Top, int Direction);
    private Grip? _grip;
    private int _gripFrame;
    private double _gripRemaining;

    private Point GripPosition(Grip grip, LedgePose pose)
    {
        double x = grip.Direction > 0 ? pose.Anchor.X : 1 - pose.Anchor.X;
        return new Point(grip.X + (.5 - x) * 2 * _radius, grip.Top + (.5 - pose.Anchor.Y) * 2 * _radius);
    }

    private bool TryGrabLedge(int horizontal, bool drop, double nextY, IReadOnlyList<DesktopPetPlatform> platforms)
    {
        if (LedgePoses.Count == 0 || !_launched || drop || horizontal == 0) return false;
        double reach = Math.Min(9 * _scale, _radius * .23);
        Grip? closest = null;
        double distance = double.PositiveInfinity;
        foreach (var platform in platforms)
        {
            // Only catch the near end of a horizontal surface, from outside and below.
            if (horizontal > 0 ? !platform.LeftCorner : !platform.RightCorner) continue;
            int edge = horizontal > 0 ? platform.Left : platform.Right;
            if ((edge - _x) * horizontal <= 0) continue;
            var grip = new Grip(edge, platform.Top, horizontal);
            var catchAt = GripPosition(grip, LedgePoses[0]);
            if (Math.Abs(catchAt.X - _x) > reach || catchAt.Y < _y - reach || catchAt.Y > nextY + reach)
                continue;
            var feetAt = GripPosition(grip, LedgePoses[^1]);
            if (!platform.Contains(feetAt.X) || !platform.Contains(edge + horizontal * _radius * .55) ||
                !LedgePoses.All(pose =>
            {
                var at = GripPosition(grip, pose);
                return at.X >= _left && at.X <= _right && at.Y >= _top && at.Y <= _bottom;
            })) continue;
            double gap = Math.Abs(catchAt.X - _x) + Math.Abs(catchAt.Y - nextY);
            if (gap >= distance) continue;
            distance = gap;
            closest = grip;
        }
        if (closest is not { } target) return false;

        _grip = target;
        _gripFrame = 0;
        _gripRemaining = LedgePoses[0].HoldSeconds;
        _velocityY = 0;
        _launched = false;
        Walking = false;
        MoveToGripPose(target);
        return true;
    }

    private void StepLedgeGrab(double dt, bool drop, IReadOnlyList<DesktopPetPlatform> platforms)
    {
        var grip = _grip!.Value;
        double inside = GripPosition(grip, LedgePoses[^1]).X;
        if (drop || !platforms.Any(platform => platform.Top == grip.Top && platform.Contains(inside)))
        {
            _grip = null;
            _fallStartY = _y;
            _airPose = AirPose.Drop;
            _velocityY = 72 * _scale;
            _dropThrough = grip.Top - _radius + 6 * _scale;
            return;
        }
        _gripRemaining -= dt;
        if (_gripRemaining > 0) return;
        _gripFrame++;
        if (_gripFrame < LedgePoses.Count)
        {
            _gripRemaining += LedgePoses[_gripFrame].HoldSeconds;
            MoveToGripPose(grip);
            return;
        }
        _grip = null;
        _x = inside;
        _y = grip.Top - _radius;
        _dropThrough = double.NegativeInfinity;
        Surface = DesktopPetSurface.Platform;
    }

    private void MoveToGripPose(Grip grip)
    {
        var position = GripPosition(grip, LedgePoses[_gripFrame]);
        _x = position.X;
        _y = position.Y;
    }
}
