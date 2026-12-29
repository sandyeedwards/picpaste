using System.Text.Json.Serialization;

namespace PicPaste.Core.Settings;

/// <summary>Which picker the hotkey opens. Only one is ever used at a time.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PickerStyle>))]
public enum PickerStyle
{
    Wheel,
    Search,
}

/// <summary>Search grid thumbnail size: Small / Medium / Large = 5 / 4 / 3 columns.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ThumbnailSize>))]
public enum ThumbnailSize
{
    Small,
    Medium,
    Large,
}

/// <summary>
/// Per-user settings, stored in %APPDATA%\PicPaste\settings.json.
/// Every property has a safe default so an old or partial file still loads.
/// </summary>
public sealed class AppSettings
{
    public PickerStyle PickerStyle { get; set; } = PickerStyle.Wheel;

    /// <summary>Hotkey in text form, e.g. "Ctrl+Alt+Z". Parsed with <see cref="HotkeySpec.TryParse"/>.</summary>
    public string Hotkey { get; set; } = HotkeySpec.Default.ToString();

    /// <summary>Library folders. Empty means "just the default folder".</summary>
    public List<string> LibraryFolders { get; set; } = new();

    public ThumbnailSize ThumbnailSize { get; set; } = ThumbnailSize.Medium;

    public bool RestorePreviousClipboard { get; set; } = true;

    /// <summary>True once the welcome screen has been shown (it never shows again).</summary>
    public bool WelcomeShown { get; set; }

    /// <summary>True once the one-time "That's PicPaste" note after the very first paste has been shown.</summary>
    public bool FirstPasteNoted { get; set; }

    /// <summary>Last time we looked for an update (UTC).</summary>
    public DateTime? LastUpdateCheckUtc { get; set; }

    public static int ColumnsFor(ThumbnailSize size) => size switch
    {
        ThumbnailSize.Small => 5,
        ThumbnailSize.Large => 3,
        _ => 4,
    };

    public AppSettings Clone() => new()
    {
        PickerStyle = PickerStyle,
        Hotkey = Hotkey,
        LibraryFolders = new List<string>(LibraryFolders),
        ThumbnailSize = ThumbnailSize,
        RestorePreviousClipboard = RestorePreviousClipboard,
        WelcomeShown = WelcomeShown,
        FirstPasteNoted = FirstPasteNoted,
        LastUpdateCheckUtc = LastUpdateCheckUtc,
    };
}
