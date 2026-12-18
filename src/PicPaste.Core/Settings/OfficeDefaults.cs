using PicPaste.Core.Wheel;

namespace PicPaste.Core.Settings;

/// <summary>
/// Optional "picpaste.defaults.json" placed next to the exe by whoever shares the app.
/// Pre-fills a new user's settings on first run. updateFolder is read on every start.
/// Example:
/// {
///   "libraryFolders": [ "\\\\server\\share\\PicPaste" ],
///   "hotkey": "Ctrl+Alt+Space",
///   "pickerStyle": "Wheel",
///   "updateFolder": "\\\\server\\share\\PicPaste\\app",   (or "updateUrl": "https://…")
///   "wheel": { ...same shape as wheel.json... }
/// }
/// </summary>
public sealed class OfficeDefaults
{
    public List<string>? LibraryFolders { get; set; }
    public string? Hotkey { get; set; }
    public PickerStyle? PickerStyle { get; set; }
    public string? UpdateFolder { get; set; }

    /// <summary>Web address holding version.txt and PicPaste.exe (e.g. a GitHub "releases/latest/download" URL).
    /// Overrides the address built into the exe.</summary>
    public string? UpdateUrl { get; set; }
    public WheelLayout? Wheel { get; set; }

    public static OfficeDefaults Empty { get; } = new();

    /// <summary>Copies the office choices into brand-new settings (first run only).</summary>
    public void ApplyTo(AppSettings settings)
    {
        if (LibraryFolders is { Count: > 0 })
            settings.LibraryFolders = LibraryFolders
                .Select(f => Environment.ExpandEnvironmentVariables(f))
                .ToList();
        if (HotkeySpec.TryParse(Hotkey, out var hk))
            settings.Hotkey = hk.ToString();
        if (PickerStyle is { } style)
            settings.PickerStyle = style;
    }
}
