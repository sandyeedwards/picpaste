using PicPaste.Core.Wheel;

namespace PicPaste.Tests;

public class WheelGeometryTests
{
    // Screen coordinates: +y is DOWN.
    [Theory]
    [InlineData(0, -100, 0)]      // up
    [InlineData(100, 0, 90)]      // right
    [InlineData(0, 100, 180)]     // down
    [InlineData(-100, 0, 270)]    // left
    [InlineData(100, -100, 45)]   // up-right
    public void AngleIsClockwiseFromUp(double dx, double dy, double expected) =>
        Assert.Equal(expected, WheelGeometry.AngleDegrees(dx, dy), 6);

    [Theory]
    [InlineData(0, -100, 8, 0)]     // straight up -> slice 0
    [InlineData(100, 0, 8, 2)]      // right -> slice 2 of 8
    [InlineData(0, 100, 8, 4)]      // down
    [InlineData(-100, 0, 8, 6)]     // left
    [InlineData(100, -100, 8, 1)]   // 45°
    [InlineData(-5, -100, 8, 0)]    // just left of up still slice 0 (slices are centred on their axis)
    [InlineData(100, 0, 4, 1)]      // 4 slices: right is slice 1
    [InlineData(-100, -5, 4, 3)]    // 4 slices: left is slice 3
    public void SliceFromDirection(double dx, double dy, int count, int expected) =>
        Assert.Equal(expected, WheelGeometry.SliceAt(dx, dy, count, deadZoneRadius: 30));

    [Fact]
    public void DeadZoneSelectsNothing()
    {
        Assert.Equal(-1, WheelGeometry.SliceAt(10, 10, 8, 30));
        Assert.Equal(-1, WheelGeometry.SliceAt(0, 0, 8, 30));
        Assert.NotEqual(-1, WheelGeometry.SliceAt(0, -31, 8, 30));
    }

    [Theory]
    [InlineData(22.4, 8, 0)]
    [InlineData(22.6, 8, 1)]
    [InlineData(337.6, 8, 0)]
    [InlineData(337.4, 8, 7)]
    [InlineData(359.99, 6, 0)]
    [InlineData(30.1, 6, 1)]
    public void SliceBoundaries(double angle, int count, int expected) =>
        Assert.Equal(expected, WheelGeometry.SliceForAngle(angle, count));

    [Fact]
    public void EveryAngleMapsToAValidSliceForAllCounts()
    {
        for (int n = 4; n <= 8; n++)
            for (double a = 0; a < 360; a += 0.5)
                Assert.InRange(WheelGeometry.SliceForAngle(a, n), 0, n - 1);
    }

    [Fact]
    public void AxisPointRoundTripsToSameSlice()
    {
        for (int n = 4; n <= 8; n++)
            for (int i = 0; i < n; i++)
            {
                var (x, y) = WheelGeometry.PointOnAxis(i, n, 150);
                Assert.Equal(i, WheelGeometry.SliceAt(x, y, n, 30));
            }
    }

    [Theory]
    [InlineData(-1, 1, 8, 0)]
    [InlineData(-1, -1, 8, 7)]
    [InlineData(7, 1, 8, 0)]
    [InlineData(0, -1, 8, 7)]
    [InlineData(3, 1, 5, 4)]
    public void ArrowKeysStepAroundAndWrap(int current, int delta, int count, int expected) =>
        Assert.Equal(expected, WheelGeometry.Step(current, delta, count));

    [Theory]
    [InlineData(0, 1, 3, 1)]
    [InlineData(2, 1, 3, 0)]
    [InlineData(0, -1, 3, 2)]
    [InlineData(0, 1, 0, 0)]
    public void ScrollCyclesImages(int current, int delta, int count, int expected) =>
        Assert.Equal(expected, WheelGeometry.Cycle(current, delta, count));
}

public class WheelInteractionTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void QuickTapKeepsWheelOpen()
    {
        var w = new WheelInteraction();
        w.Start(T0);
        Assert.Equal(ReleaseAction.StayOpen, w.OnHotkeyReleased(T0.AddMilliseconds(120), true));
        Assert.True(w.IsTapMode);
    }

    [Fact]
    public void HoldThenReleaseOnSlicePastes()
    {
        var w = new WheelInteraction();
        w.Start(T0);
        Assert.Equal(ReleaseAction.Paste, w.OnHotkeyReleased(T0.AddMilliseconds(600), true));
    }

    [Fact]
    public void HoldThenReleaseInDeadZoneCancels()
    {
        var w = new WheelInteraction();
        w.Start(T0);
        Assert.Equal(ReleaseAction.Cancel, w.OnHotkeyReleased(T0.AddMilliseconds(600), false));
    }
}
