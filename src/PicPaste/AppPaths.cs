using System;
using System.IO;

namespace PicPaste;

/// <summary>Every folder and file location the app uses, in one place.</summary>
public static class AppPaths
{
    private static readonly string Roaming =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PicPaste");
    private static readonly string Local =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PicPaste");

    /// <summary>%APPDATA%\PicPaste\settings.json</summary>
    public static string SettingsFile => Path.Combine(Roaming, "settings.json");
    /// <summary>%APPDATA%\PicPaste\wheel.json</summary>
    public static string WheelFile => Path.Combine(Roaming, "wheel.json");
    /// <summary>%APPDATA%\PicPaste\usage.json (Pinned + Recent)</summary>
    public static string UsageFile => Path.Combine(Roaming, "usage.json");

    public static string TempFolder => Path.Combine(Local, "temp");
    public static string ThumbFolder => Path.Combine(Local, "thumbs");
    public static string LogFolder => Path.Combine(Local, "logs");

    /// <summary>%USERPROFILE%\Pictures\PicPaste</summary>
    public static string DefaultLibrary =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures", "PicPaste");

    /// <summary>The running exe (for single-file publish this is the real .exe path).</summary>
    public static string ExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "PicPaste.exe");
    public static string ExeFolder => Path.GetDirectoryName(ExePath) ?? AppContext.BaseDirectory;

    /// <summary>Optional office defaults file next to the exe.</summary>
    public static string OfficeDefaultsFile => Path.Combine(ExeFolder, "picpaste.defaults.json");

    public static void EnsureFolders()
    {
        Directory.CreateDirectory(Roaming);
        Directory.CreateDirectory(TempFolder);
        Directory.CreateDirectory(ThumbFolder);
        Directory.CreateDirectory(LogFolder);
    }

    /// <summary>Deletes leftover temporary files from earlier runs (called at startup).</summary>
    public static void CleanTemp()
    {
        try
        {
            if (!Directory.Exists(TempFolder)) return;
            foreach (var d in Directory.EnumerateDirectories(TempFolder))
                try { Directory.Delete(d, true); } catch { /* in use: try next time */ }
            foreach (var f in Directory.EnumerateFiles(TempFolder))
                try { File.Delete(f); } catch { }
        }
        catch { }
    }
}
