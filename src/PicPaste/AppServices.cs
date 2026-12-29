using System.Windows.Threading;
using PicPaste.Library;
using PicPaste.Paste;
using PicPaste.Settings;
using PicPaste.Theme;
using PicPaste.Thumbnails;

namespace PicPaste;

/// <summary>App-level actions the windows can trigger (implemented by App).</summary>
public interface IAppCommands
{
    /// <summary>Opens the wheel editor; <paramref name="selectSlice"/> picks the slice to edit (-1 = keep).</summary>
    void OpenWheelEditor(int selectSlice = -1);
    void OpenSettings();
    void OpenLibraryFolder();
    void ShowInFolder(string path);
    void Notify(string message);
}

/// <summary>The app's long-lived services, created once at startup and handed to each window.</summary>
public sealed class AppServices
{
    public required Dispatcher Ui { get; init; }
    public required SettingsService Settings { get; init; }
    public required UsageStore Usage { get; init; }
    public required WheelStore Wheel { get; init; }
    public required LibraryService Library { get; init; }
    public required ThumbnailService Thumbs { get; init; }
    public required PasteService Paste { get; init; }
    public required ThemeService Theme { get; init; }
    public required IAppCommands Commands { get; init; }
}
