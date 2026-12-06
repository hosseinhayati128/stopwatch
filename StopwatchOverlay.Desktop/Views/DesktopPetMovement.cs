using Avalonia;
using StopwatchOverlay.Desktop.Platform;

namespace StopwatchOverlay.Desktop.Views;

internal enum DesktopPetSurface { Air, Floor, Platform }

internal sealed partial class DesktopPetMovement
{
    private readonly double _radius, _left, _right, _top, _bottom, _scale;
    private double _x, _y, _velocityY;
    private bool _hasMoved, _launched, _sustainJump;
    private double _stride, _gather, _landing;
    private enum AirPose { Running, Vertical, Drop }
    private AirPose _airPose;
    private bool _nearLanding;
    private double _dropThrough = double.NegativeInfinity;

    internal DesktopPetMovement(PixelRect area, int side, double scale, PixelPoint start)
    {
        _radius = side / 2d;
        _scale = scale;
        _left = area.X + _radius;
        _right = Math.Max(_left, area.Right - _radius);
        _top = area.Y + _radius;
        _bottom = Math.Max(_top, area.Bottom - _radius);
        _x = Math.Clamp(start.X + _radius, _left, _right);
        _y = Math.Clamp(start.Y + _radius, _top, _bottom);
        _fallStartY = _y;
        Surface = _y == _bottom ? DesktopPetSurface.Floor : DesktopPetSurface.Air;
    }

    internal PixelPoint Position => new((int)Math.Round(_x - _radius), (int)Math.Round(_y - _radius));
    internal DesktopPetSurface Surface { get; private set; }
    internal bool Walking { get; private set; }
    internal bool FacingRight { get; private set; } = true;
    internal (string? Clip, int Frame) Pose
    {
        get
        {
            if (_grip != null) return ("control_grab_", _gripFrame);
            if (_tumbleTime >= 0) return ("control_tumble_", _tumbleFrame);
            if (_skidTime >= 0) return (_skidFar ? "control_skid_far_" : "control_skid_near_", _skidFrame);
            if (_gather > 0) return (_airPose switch {
                AirPose.Vertical => "control_vertical", AirPose.Drop => "control_drop", _ => "control_jump_"
            }, 0);
            if (Surface == DesktopPetSurface.Air)
            {
                double speed = _velocityY / _scale;
                if (_airPose == AirPose.Drop) return ("control_drop", _nearLanding ? 2 : 1);
                if (_airPose == AirPose.Vertical)
                {
                    if (speed < -510) return ("control_vertical", 1);
                    if (speed < 100) return ("control_vertical", 2);
                    return ("control_vertical", _nearLanding ? 4 : 3);
                }
                if (_launched)
                {
                    if (speed < -600) return ("control_jump_", 1);
                    if (speed < -195) return ("control_jump_", 2);
                    if (speed < 140) return ("control_jump_", 3);
                }
                return ("control_fall_", speed < 420 ? 0 : 1);
            }
            if (_landing > 0) return (_airPose == AirPose.Running ? "control_land_" : "control_settle", _landing > .065 ? 0 : 1);
            return Walking ? ("control_walk_", (int)(_stride * 8)) : (null, 0);
        }
    }

    internal void Step(double dt, int horizontal, bool jump, bool jumpHeld, bool drop,
        IReadOnlyList<DesktopPetPlatform> platforms)
    {
        const double walk = 255, takeoff = 790, gravity = 1450, maxFall = 900;
        dt = Math.Clamp(dt, 0, .05);
        if (_grip != null)
        {
            StepLedgeGrab(dt, drop, platforms);
            return;
        }
        // A new press in midair also means the original press was released between ticks.
        if (!jumpHeld || jump) _sustainJump = false;
        double oldX = _x;
        bool wasPlaced = !_hasMoved;
        _hasMoved = true;

        bool interruptTurn = jump || _gather > 0 || _landing > 0 || Surface == DesktopPetSurface.Air ||
            (drop && Surface == DesktopPetSurface.Platform);
        if (jump || (drop && Surface == DesktopPetSurface.Platform) || horizontal == 0 || (horizontal > 0) != FacingRight)
            _tumbleTime = -1;
        double travel = _tumbleTime >= 0 ? StepTumble(dt, walk * _scale) : StepTurn(dt, horizontal, interruptTurn, walk * _scale);
        _x = Math.Clamp(_x + travel, _left, _right);
        if (horizontal != 0) FacingRight = horizontal > 0;
        bool wasWalking = Walking;
        Walking = _x != oldX;
        if (!Walking) _tumbleTime = -1;
        _landing = Math.Max(0, _landing - dt * (Walking ? 1.4 : 1));

        if (wasPlaced && Surface == DesktopPetSurface.Air &&
            platforms.Any(p => p.Top == _y + _radius && p.Contains(oldX))) Surface = DesktopPetSurface.Platform;

        if (Surface != DesktopPetSurface.Air)
        {
            _fallStartY = _y;
            bool supported = Surface == DesktopPetSurface.Floor ||
                platforms.Any(p => p.Top == _y + _radius && p.Contains(_x));
            bool requestDrop = Surface == DesktopPetSurface.Platform && drop;
            if (supported && (jump || requestDrop || _gather > 0))
            {
                // Keep the sandals planted for the brief knee bend, even after the jump key is released.
                _landing = 0;
                if (_gather <= 0)
                {
                    _airPose = requestDrop && !jump ? AirPose.Drop : Walking ? AirPose.Running : AirPose.Vertical;
                    _gather = _airPose == AirPose.Drop ? .085 : .055;
                    _sustainJump = jumpHeld;
                }
                _gather = Math.Max(0, _gather - dt);
                if (_gather > 0) return;
                _launched = _airPose != AirPose.Drop;
                _velocityY = (_launched ? -takeoff : 72) * _scale;
                // Pass the two strokes of this border without moving the feet ahead of the drawing.
                if (!_launched) _dropThrough = _y + 6 * _scale;
            }
            else if (supported)
            {
                if (_skidTime >= 0 || _tumbleTime >= 0) return;
                // In the drawings the planted sandal sweeps about 84 of 256 source pixels
                // over a quarter cycle. Scale that stride with the displayed pet.
                if (!Walking || _landing > 0) _stride = .125;
                else
                {
                    if (!wasWalking) _stride = .125; // Start from the foot underneath the hips.
                    _stride = (_stride + Math.Abs(_x - oldX) / (2 * _radius * 1.3)) % 1;
                }
                if (_landing <= 0) RememberGroundStride(horizontal, _x - oldX, dt);
                return;
            }
            else _airPose = Walking ? AirPose.Running : AirPose.Vertical;
        }
        else if (wasPlaced && jump)
        {
            _velocityY = -takeoff * _scale;
            _launched = true;
            _airPose = Walking ? AirPose.Running : AirPose.Vertical;
            _sustainJump = jumpHeld;
        }
        else if (drop)
        {
            _airPose = AirPose.Drop;
            _launched = false;
            _velocityY = Math.Max(_velocityY, 180 * _scale);
        }

        _skidTime = -1;
        _tumbleTime = -1;
        _runDistance = 0;
        _gather = 0;
        _stride = 0;
        Surface = DesktopPetSurface.Air;
        if (_launched && !_sustainJump && _velocityY < 0)
            _velocityY = Math.Min(0, _velocityY + 4 * gravity * _scale * dt);
        else
            _velocityY = Math.Min(maxFall * _scale, _velocityY + gravity * _scale * dt);
        double nextY = _y + _velocityY * dt;
        _nearLanding = false;
        if (_velocityY < 0 && nextY <= _top)
        {
            _y = _top;
            _velocityY = 0;
            _launched = false;
            return;
        }

        if (nextY > _y)
        {
            if (TryGrabLedge(horizontal, drop, nextY, platforms)) return;
            double landing = _bottom;
            double reach = _airPose == AirPose.Running ? 0 : Math.Max(0, _velocityY * .13);
            foreach (var platform in platforms)
            {
                double height = platform.Top - _radius;
                if (height < _top || height < _y || height <= _dropThrough || height >= landing || height > nextY + reach) continue;
                double crossingX = oldX + (_x - oldX) * Math.Min(1, (height - _y) / (nextY - _y));
                if (platform.Contains(crossingX) && platform.Contains(_x)) landing = height;
            }
            _nearLanding = landing - nextY <= reach;
            if (nextY > _dropThrough) _dropThrough = double.NegativeInfinity;
            if (nextY >= landing)
            {
                _y = landing;
                Surface = landing == _bottom ? DesktopPetSurface.Floor : DesktopPetSurface.Platform;
                _landing = _velocityY >= 130 * _scale ? (_airPose == AirPose.Running ? .125 : .165) : 0;
                StartTumbleOnImpact(landing);
                _dropThrough = double.NegativeInfinity;
                _launched = false;
                _velocityY = 0;
                return;
            }
        }

        _y = Math.Clamp(nextY, _top, _bottom);
    }
}
