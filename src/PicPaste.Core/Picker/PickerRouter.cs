using PicPaste.Core.Settings;

namespace PicPaste.Core.Picker;

/// <summary>What a picker needs to know when the hotkey fires.</summary>
/// <param name="TargetWindow">The window that was in front before the hotkey (HWND), captured before any UI shows.</param>
/// <param name="PressedAtUtc">When the hotkey was pressed (for hold vs. tap).</param>
public sealed record PickerContext(nint TargetWindow, DateTime PressedAtUtc);

/// <summary>A popup picker (the wheel or the search popup).</summary>
public interface IPicker
{
    bool IsOpen { get; }
    void Open(PickerContext context);
    void Close();
}

/// <summary>
/// Sends the hotkey to whichever picker the settings choose. The style is read at every press,
/// so changing it in Settings takes effect immediately with no restart.
/// </summary>
public sealed class PickerRouter
{
    private readonly Func<PickerStyle> _style;
    private readonly IPicker _wheel;
    private readonly IPicker _search;

    public PickerRouter(Func<PickerStyle> style, IPicker wheel, IPicker search)
    {
        _style = style;
        _wheel = wheel;
        _search = search;
    }

    public IPicker Current => _style() == PickerStyle.Search ? _search : _wheel;
    private IPicker Other => _style() == PickerStyle.Search ? _wheel : _search;

    /// <summary>Hotkey pressed: close the other style if it's somehow open, then open the chosen one.</summary>
    public void OnHotkey(PickerContext context)
    {
        if (Other.IsOpen) Other.Close();
        var current = Current;
        if (current.IsOpen) current.Close();     // pressing again while open = close
        else current.Open(context);
    }

    /// <summary>Called when the style setting changes: close anything open.</summary>
    public void OnStyleChanged()
    {
        if (_wheel.IsOpen) _wheel.Close();
        if (_search.IsOpen) _search.Close();
    }
}

/// <summary>Which wheel-only UI is visible for a style.</summary>
public static class PickerUiRules
{
    /// <summary>"Edit wheel…", the wheel editor, "Add to wheel slice", and wheel settings only show for the Wheel style.</summary>
    public static bool ShowWheelUi(PickerStyle style) => style == PickerStyle.Wheel;
}
