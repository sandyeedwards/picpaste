using System;
using System.IO;
using PicPaste.Core.Library;
using PicPaste.Core.Settings;
using PicPaste.Core.Wheel;
using PicPaste.Logging;

namespace PicPaste.Settings;

/// <summary>
/// Owns wheel.json. Every change saves immediately (there is no Save button) and raises <see cref="Changed"/>.
/// </summary>
public sealed class WheelStore
{
    private readonly OfficeDefaults _office;

    public WheelStore(OfficeDefaults office)
    {
        _office = office;
        var loaded = WheelFile.Load(AppPaths.WheelFile);
        if (loaded is null && File.Exists(AppPaths.WheelFile))
            Log.Warn("wheel.json unreadable, will rebuild default: " + JsonStore.LastError);
        Layout = loaded ?? new WheelLayout().Normalize();
        Exists = loaded is not null;
    }

    public WheelLayout Layout { get; private set; }

    /// <summary>False until wheel.json has been written once (first run).</summary>
    public bool Exists { get; private set; }

    public event Action? Changed;

    /// <summary>Replaces the layout, saves, and notifies.</summary>
    public void Set(WheelLayout layout)
    {
        Layout = layout.Normalize();
        Save();
        Changed?.Invoke();
    }

    /// <summary>Applies a change to a copy of the layout and stores it.</summary>
    public void Edit(Action<WheelLayout> change)
    {
        var copy = Layout.Clone();
        change(copy);
        Set(copy);
    }

    /// <summary>
    /// First run: build the default wheel once the library has been scanned.
    /// Uses the office default wheel if the defaults file has one.
    /// </summary>
    public void EnsureCreated(LibrarySnapshot library)
    {
        if (Exists) return;
        Set(OfficeOrGeneratedDefault(library));
        Log.Info("Created first-run wheel");
    }

    public WheelLayout OfficeOrGeneratedDefault(LibrarySnapshot library)
    {
        if (_office.Wheel is { } office)
        {
            // Round-trip through JSON for a deep copy, then fix paths that differ on this PC.
            var copy = WheelFile.Parse(JsonStore.Serialize(office)) ?? DefaultWheelFactory.Create(library);
            WheelResolver.Relink(copy, library);
            return copy;
        }
        return DefaultWheelFactory.Create(library);
    }

    public bool HasOfficeDefault => _office.Wheel is not null;

    /// <summary>After a rescan: re-link files that moved within the library, and save the fixed paths.</summary>
    public void Relink(LibrarySnapshot library)
    {
        var copy = Layout.Clone();
        if (WheelResolver.Relink(copy, library)) Set(copy);
    }

    public void Export(string path) => WheelFile.Save(path, Layout);

    /// <summary>Imports a shared wheel file. Returns false if the file isn't a valid wheel.</summary>
    public bool Import(string path, LibrarySnapshot library)
    {
        var layout = WheelFile.Load(path);
        if (layout is null) return false;
        WheelResolver.Relink(layout, library);
        Set(layout);
        return true;
    }

    private void Save()
    {
        try
        {
            WheelFile.Save(AppPaths.WheelFile, Layout);
            Exists = true;
        }
        catch (Exception ex) { Log.Error("Could not save wheel.json", ex); }
    }
}
