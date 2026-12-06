namespace StopwatchOverlay.Desktop.Views;

internal sealed partial class DesktopPetMovement
{
    internal double[] TumbleFrameEnds { get; set; } = [];
    private double _fallStartY;
    private double _tumbleTime = -1;
    private int _tumbleFrame;

    private void StartTumbleOnImpact(double landing)
    {
        // Measure the drop from the last support, so jumping in place cannot manufacture a hard fall.
        if (TumbleFrameEnds.Length == 0 || !Walking ||
            landing - _fallStartY < 144 * _scale || _velocityY < 600 * _scale) return;
        _tumbleTime = 0;
        _tumbleFrame = 0;
        _landing = 0;
    }

    private double StepTumble(double dt, double walkSpeed)
    {
        double before = _tumbleTime;
        _tumbleTime += dt;
        double distance = TumbleDistance(_tumbleTime, walkSpeed) - TumbleDistance(before, walkSpeed);
        while (_tumbleFrame < TumbleFrameEnds.Length && _tumbleTime >= TumbleFrameEnds[_tumbleFrame])
            _tumbleFrame++;
        if (_tumbleFrame == TumbleFrameEnds.Length)
        {
            _tumbleTime = -1;
            _stride = .125; // The airborne finishing stride comes down under the hips.
        }
        return FacingRight ? distance : -distance;
    }

    private double TumbleDistance(double time, double walkSpeed)
    {
        double crouchEnd = TumbleFrameEnds[1], rollEnd = TumbleFrameEnds[^2];
        double crouch = Math.Min(time, crouchEnd) * walkSpeed * .3;
        // The tucked body travels about its own diameter as the shoulder rolls over.
        double roll = Math.Clamp((time - crouchEnd) / (rollEnd - crouchEnd), 0, 1) * (2 * _radius);
        return crouch + roll + Math.Max(0, time - rollEnd) * walkSpeed;
    }
}
