namespace PicPaste.Core.Wheel;

/// <summary>What to do when the hotkey is released.</summary>
public enum ReleaseAction
{
    /// <summary>Quick tap: keep the wheel open for click / keyboard use.</summary>
    StayOpen,
    /// <summary>Held, and a slice is highlighted: paste its current image.</summary>
    Paste,
    /// <summary>Held, released in the dead zone (or on an empty slice): close without pasting.</summary>
    Cancel,
}

/// <summary>
/// Hold vs. tap logic, kept free of UI so it can be unit-tested.
/// Hold: keep the hotkey down, flick, release to paste. Tap: press+release under 250 ms keeps the wheel open.
/// </summary>
public sealed class WheelInteraction
{
    public static readonly TimeSpan TapThreshold = TimeSpan.FromMilliseconds(250);

    private DateTime _pressedAt;

    public bool IsTapMode { get; private set; }

    public void Start(DateTime pressedAt)
    {
        _pressedAt = pressedAt;
        IsTapMode = false;
    }

    /// <param name="highlightedSliceHasImage">True when a slice is highlighted and has an image to paste.</param>
    public ReleaseAction OnHotkeyReleased(DateTime releasedAt, bool highlightedSliceHasImage)
    {
        if (IsTapMode) return ReleaseAction.StayOpen;   // already open in tap mode; ignore
        if (releasedAt - _pressedAt < TapThreshold)
        {
            IsTapMode = true;
            return ReleaseAction.StayOpen;
        }
        return highlightedSliceHasImage ? ReleaseAction.Paste : ReleaseAction.Cancel;
    }
}
