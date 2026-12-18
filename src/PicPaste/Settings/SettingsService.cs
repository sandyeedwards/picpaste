using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PicPaste.Core.Settings;
using PicPaste.Logging;

namespace PicPaste.Settings;

/// <summary>
/// Owns settings.json and the optional office defaults file.
/// All changes go through <see cref="Update"/>, which saves at once and raises <see cref="Changed"/>
/// so the rest of the app can react live (no restart needed for anything).
/// </summary>
public sealed class SettingsService
{
    public SettingsService()
    {
        OfficeDefaults = JsonStore.TryRead<OfficeDefaults>(AppPaths.OfficeDefaultsFile) ?? OfficeDefaults.Empty;
        if (JsonStore.LastError is { } err) Log.Warn("Office defaults file could not be read: " + err);
        else if (File.Exists(AppPaths.OfficeDefaultsFile)) Log.Info("Loaded office defaults from " + AppPaths.OfficeDefaultsFile);

        var loaded = JsonStore.TryRead<AppSettings>(AppPaths.SettingsFile);
        if (loaded is null)
        {
            if (JsonStore.LastError is { } e) Log.Warn("settings.json unreadable, using defaults: " + e);
            IsFirstRun = !File.Exists(AppPaths.SettingsFile);
            loaded = new AppSettings();
            if (IsFirstRun) OfficeDefaults.ApplyTo(loaded);
        }
        if (loaded.LibraryFolders.Count == 0) loaded.LibraryFolders.Add(AppPaths.DefaultLibrary);
        if (!HotkeySpec.TryParse(loaded.Hotkey, out _)) loaded.Hotkey = HotkeySpec.Default.ToString();
        Current = loaded;
        Save();
    }

    public AppSettings Current { get; private set; }
    public OfficeDefaults OfficeDefaults { get; }

    /// <summary>True when there was no settings.json at startup.</summary>
    public bool IsFirstRun { get; }

    /// <summary>Raised on the UI thread after a change is saved: (old, new).</summary>
    public event Action<AppSettings, AppSettings>? Changed;

    public HotkeySpec Hotkey => HotkeySpec.TryParse(Current.Hotkey, out var h) ? h : HotkeySpec.Default;

    public IReadOnlyList<string> LibraryFolders =>
        Current.LibraryFolders.Select(Environment.ExpandEnvironmentVariables).ToList();

    public void Update(Action<AppSettings> change)
    {
        var old = Current.Clone();
        var next = Current.Clone();
        change(next);
        Current = next;
        Save();
        Changed?.Invoke(old, next);
    }

    private void Save()
    {
        try { JsonStore.Write(AppPaths.SettingsFile, Current); }
        catch (Exception ex) { Log.Error("Could not save settings", ex); }
    }
}
