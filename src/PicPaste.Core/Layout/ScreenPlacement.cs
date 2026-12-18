namespace PicPaste.Core.Layout;

/// <summary>A rectangle in physical screen pixels.</summary>
public readonly record struct PixelRect(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;
    public bool Contains(PixelRect r) => r.Left >= Left && r.Top >= Top && r.Right <= Right && r.Bottom <= Bottom;
}

/// <summary>Where to put popups so they stay fully on the monitor's work area.</summary>
public static class ScreenPlacement
{
    /// <summary>Centres a window of the given size on the cursor, then shifts it to stay inside the work area.</summary>
    public static PixelRect CenterOn(int cursorX, int cursorY, int width, int height, PixelRect workArea) =>
        Clamp(new PixelRect(cursorX - width / 2, cursorY - height / 2, width, height), workArea);

    /// <summary>
    /// Puts a window next to the cursor (below-right by default). If it would go off the right or bottom
    /// edge it flips to the other side of the cursor, then it is clamped inside the work area.
    /// </summary>
    public static PixelRect BesideCursor(int cursorX, int cursorY, int width, int height, PixelRect workArea, int gap = 12)
    {
        int x = cursorX + gap;
        int y = cursorY + gap;
        if (x + width > workArea.Right) x = cursorX - gap - width;
        if (y + height > workArea.Bottom) y = cursorY - gap - height;
        return Clamp(new PixelRect(x, y, width, height), workArea);
    }

    /// <summary>Moves (never resizes, unless bigger than the area) a rectangle so it lies inside the area.</summary>
    public static PixelRect Clamp(PixelRect r, PixelRect area)
    {
        int w = Math.Min(r.Width, area.Width);
        int h = Math.Min(r.Height, area.Height);
        int x = Math.Clamp(r.Left, area.Left, area.Right - w);
        int y = Math.Clamp(r.Top, area.Top, area.Bottom - h);
        return new PixelRect(x, y, w, h);
    }
}
