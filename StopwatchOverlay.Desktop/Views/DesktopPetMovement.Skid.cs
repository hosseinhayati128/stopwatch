namespace StopwatchOverlay.Desktop.Views;

internal sealed partial class DesktopPetMovement
{
    // Cumulative end times shared by the two foot variants and both directions.
    internal double[] SkidFrameEnds { get; set; } = [];
    private double _runDistance, _lastRunPhase, _neutralTime;
    private double _skidTime = -1;
    private int _skidFrame;
    private bool _skidFar;

    private void RememberGroundStride(int direction, double distance, double dt)
    {
        if (direction == 0)
        {
            // A normal key change often has a few neutral ticks between releases and presses.
            _neutralTime += dt;
            if (_neutralTime > .09) _runDistance = 0;
            return;
        }
        _neutralTime = 0;
        if (Math.Sign(_runDistance) != direction || distance == 0) _runDistance = 0;
        _runDistance += distance;
        _lastRunPhase = _stride;
    }

    private double StepTurn(double dt, int direction, bool interrupt, double speed)
    {
        double ordinary = direction * speed * dt;
        if (interrupt || SkidFrameEnds.Length == 0)
        {
            _skidTime = -1;
            _runDistance = 0;
            return ordinary;
        }
        if (_skidTime >= 0 && (direction == 0 || (direction > 0) != FacingRight))
            _skidTime = -1;
        if (_skidTime < 0)
        {
            if (direction * _runDistance > -2 * _radius * 1.3) return ordinary;
            _skidTime = 0;
            _skidFrame = 0;
            _skidFar = _lastRunPhase >= .5;
            _runDistance = 0;
        }

        double before = _skidTime;
        _skidTime += dt;
        double travel = SkidTravel(_skidTime) - SkidTravel(before);
        while (_skidFrame < SkidFrameEnds.Length && _skidTime >= SkidFrameEnds[_skidFrame]) _skidFrame++;
        if (_skidFrame == SkidFrameEnds.Length)
        {
            _skidTime = -1;
            _stride = 0;
        }
        return direction * speed * travel;
    }

    // Area under the velocity curve. Brake in the old direction, plant, then push out.
    private double SkidTravel(double time)
    {
        double brake = SkidFrameEnds[0];
        double t = Math.Min(time, brake);
        double backward = t * (1 - .5 * t / brake);
        double push = SkidFrameEnds[^1] - SkidFrameEnds[^2];
        double forward = Math.Clamp(time - SkidFrameEnds[^2], 0, push);
        return -backward + .5 * forward * forward / push + Math.Max(0, time - SkidFrameEnds[^1]);
    }
}
