namespace PicPaste.Core.Wheel;

/// <summary>
/// Smoothing for the wheel's "flick light" (the soft accent light that follows the mouse around the ring).
/// Exponential approach: each frame moves a fixed fraction of the remaining distance, so the light keeps up with a
/// quick flick, decelerates as it arrives and never overshoots (no bounce).
/// </summary>
public static class WheelMotion
{
    /// <summary>Time constant in seconds: after this long, about 63% of the way there; after 3x, 95%.</summary>
    public const double LightTau = 0.035;

    /// <summary>Moves <paramref name="current"/> toward <paramref name="target"/> after <paramref name="dt"/> seconds.</summary>
    public static double Approach(double current, double target, double dt, double tau = LightTau)
    {
        if (dt <= 0) return current;
        double k = 1 - Math.Exp(-dt / tau);
        return current + (target - current) * k;
    }

    /// <summary>
    /// Like <see cref="Approach"/> for angles in degrees: always turns the short way round
    /// (350° to 10° goes forward 20°, not back 340°). The result is in [0, 360).
    /// </summary>
    public static double ApproachAngle(double current, double target, double dt, double tau = LightTau)
    {
        double next = current + ShortestDelta(current, target) * (dt <= 0 ? 0 : 1 - Math.Exp(-dt / tau));
        return ((next % 360) + 360) % 360;
    }

    /// <summary>Signed difference from <paramref name="from"/> to <paramref name="to"/>, in (-180, 180].</summary>
    public static double ShortestDelta(double from, double to)
    {
        double d = ((to - from) % 360 + 360) % 360;
        return d > 180 ? d - 360 : d;
    }
}
