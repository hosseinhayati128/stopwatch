using Avalonia;
using StopwatchOverlay.Desktop.Platform;

namespace StopwatchOverlay.Desktop.Views;

internal enum DesktopPetSurface { Air, Floor, Platform }

internal sealed class DesktopPetMovement
{
    private readonly double _radius, _left, _right, _top, _bottom, _scale;
    private double _x, _y, _velocityY;
    private bool _hasMoved, _launched;
    private double _stride, _gather, _landing;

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
            if (_gather > 0) return ("control_jump_", 0);
            if (Surface == DesktopPetSurface.Air)
            {
                double speed = _velocityY / _scale;
                if (_launched)
                {
                    if (speed < -600) return ("control_jump_", 1);
                    if (speed < -195) return ("control_jump_", 2);
                    if (speed < 140) return ("control_jump_", 3);
                }
                return ("control_fall_", speed < 420 ? 0 : 1);
            }
            if (_landing > 0) return ("control_land_", _landing > .065 ? 0 : 1);
            return Walking ? ("control_walk_", (int)(_stride * 8)) : (null, 0);
        }
    }

    internal void Step(double dt, int horizontal, bool jump, bool drop,
        IReadOnlyList<DesktopPetPlatform> platforms)
    {
        const double walk = 255, takeoff = 790, gravity = 1450, maxFall = 900;
        dt = Math.Clamp(dt, 0, .05);
        double oldX = _x;
        bool wasPlaced = !_hasMoved;
        _hasMoved = true;

        _x = Math.Clamp(_x + horizontal * walk * _scale * dt, _left, _right);
        if (horizontal != 0) FacingRight = horizontal > 0;
        bool wasWalking = Walking;
        Walking = _x != oldX;
        _landing = Math.Max(0, _landing - dt * (Walking ? 1.4 : 1));

        if (wasPlaced && Surface == DesktopPetSurface.Air &&
            platforms.Any(p => p.Top == _y + _radius && p.Contains(oldX))) Surface = DesktopPetSurface.Platform;

        if (Surface != DesktopPetSurface.Air)
        {
            bool supported = Surface == DesktopPetSurface.Floor ||
                platforms.Any(p => p.Top == _y + _radius && p.Contains(_x));
            if (supported && (jump || _gather > 0))
            {
                // Keep the sandals planted for the brief knee bend, even after the jump key is released.
                _landing = 0;
                if (_gather <= 0) _gather = .055;
                _gather = Math.Max(0, _gather - dt);
                if (_gather > 0) return;
                _velocityY = -takeoff * _scale;
                _launched = true;
            }
            else if (Surface == DesktopPetSurface.Platform && drop)
            {
                // Clear both strokes of a thin border when dropping through it.
                _y = Math.Min(_bottom, _y + 6 * _scale);
                _velocityY = 180 * _scale;
            }
            else if (supported)
            {
                // In the drawings the planted sandal sweeps about 84 of 256 source pixels
                // over a quarter cycle. Scale that stride with the displayed pet.
                if (!Walking || _landing > 0) _stride = .125;
                else
                {
                    if (!wasWalking) _stride = .125; // Start from the foot underneath the hips.
                    _stride = (_stride + Math.Abs(_x - oldX) / (2 * _radius * 1.3)) % 1;
                }
                return;
            }
        }
        else if (wasPlaced && jump) { _velocityY = -takeoff * _scale; _launched = true; }
        else if (drop) _velocityY = Math.Max(_velocityY, 180 * _scale);

        _gather = 0;
        _stride = 0;
        Surface = DesktopPetSurface.Air;
        _velocityY = Math.Min(maxFall * _scale, _velocityY + gravity * _scale * dt);
        double nextY = _y + _velocityY * dt;
        if (_velocityY < 0 && nextY <= _top)
        {
            _y = _top;
            _velocityY = 0;
            _launched = false;
            return;
        }

        if (nextY > _y)
        {
            double landing = _bottom;
            foreach (var platform in platforms)
            {
                double height = platform.Top - _radius;
                if (height < _top || height < _y || height >= landing || height > nextY) continue;
                double crossingX = oldX + (_x - oldX) * ((height - _y) / (nextY - _y));
                if (platform.Contains(crossingX) && platform.Contains(_x)) landing = height;
            }
            if (nextY >= landing)
            {
                _y = landing;
                Surface = landing == _bottom ? DesktopPetSurface.Floor : DesktopPetSurface.Platform;
                _landing = _velocityY >= 130 * _scale ? .125 : 0;
                _launched = false;
                _velocityY = 0;
                return;
            }
        }

        _y = Math.Clamp(nextY, _top, _bottom);
    }
}
