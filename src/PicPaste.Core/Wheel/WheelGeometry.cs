namespace PicPaste.Core.Wheel;

/// <summary>
/// Wheel math. Slice 0 is centred at 12 o'clock and slices go clockwise.
/// Coordinates are screen-style: +x right, +y DOWN.
/// </summary>
public static class WheelGeometry
{
    /// <summary>
    /// Angle of the vector (dx, dy) in degrees, 0 = straight up, increasing clockwise, range [0, 360).
    /// </summary>
    public static double AngleDegrees(double dx, double dy)
    {
        // atan2(dx, -dy): up (0,-1) -> 0, right (1,0) -> 90, down -> 180, left -> 270.
        var deg = Math.Atan2(dx, -dy) * 180.0 / Math.PI;
        if (deg < 0) deg += 360.0;
        return deg >= 360.0 ? 0 : deg;
    }

    /// <summary>
    /// Which slice the mouse points at, measured from the wheel centre.
    /// Returns -1 inside the dead zone (nothing selected).
    /// </summary>
    public static int SliceAt(double dx, double dy, int sliceCount, double deadZoneRadius)
    {
        if (sliceCount <= 0) return -1;
        if (dx * dx + dy * dy < deadZoneRadius * deadZoneRadius) return -1;
        return SliceForAngle(AngleDegrees(dx, dy), sliceCount);
    }

    /// <summary>Slice for an angle (0 = up, clockwise). Each slice spans 360/n degrees centred on its axis.</summary>
    public static int SliceForAngle(double angleDegrees, int sliceCount)
    {
        var span = 360.0 / sliceCount;
        var a = ((angleDegrees + span / 2.0) % 360.0 + 360.0) % 360.0;
        var i = (int)Math.Floor(a / span);
        return Math.Clamp(i, 0, sliceCount - 1);
    }

    /// <summary>Centre angle of a slice in degrees (0 = up, clockwise).</summary>
    public static double SliceCenterAngle(int index, int sliceCount) => index * 360.0 / sliceCount;

    /// <summary>Point at a given radius along a slice's centre line, relative to the wheel centre.</summary>
    public static (double X, double Y) PointOnAxis(int index, int sliceCount, double radius)
    {
        var rad = SliceCenterAngle(index, sliceCount) * Math.PI / 180.0;
        return (Math.Sin(rad) * radius, -Math.Cos(rad) * radius);
    }

    /// <summary>Converts an angle (0 = up, clockwise) and radius to x/y relative to the centre.</summary>
    public static (double X, double Y) Polar(double angleDegrees, double radius)
    {
        var rad = angleDegrees * Math.PI / 180.0;
        return (Math.Sin(rad) * radius, -Math.Cos(rad) * radius);
    }

    /// <summary>↑/↓ stepping: ↓ goes clockwise, ↑ counter-clockwise, wrapping. From "none" (-1) it starts at 0 / last.</summary>
    public static int Step(int current, int delta, int sliceCount)
    {
        if (sliceCount <= 0) return -1;
        if (current < 0) return delta >= 0 ? 0 : sliceCount - 1;
        return ((current + delta) % sliceCount + sliceCount) % sliceCount;
    }

    /// <summary>Cycles an image index within a slice, wrapping around.</summary>
    public static int Cycle(int current, int delta, int count)
    {
        if (count <= 0) return 0;
        return ((current + delta) % count + count) % count;
    }
}
