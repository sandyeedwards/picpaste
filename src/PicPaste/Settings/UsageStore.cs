using System;
using PicPaste.Core.Library;
using PicPaste.Core.Settings;
using PicPaste.Core.Wheel;
using PicPaste.Logging;

namespace PicPaste.Settings;

/// <summary>
/// Pinned + Recent images (usage.json). Shared by the wheel and search, so pinning in Search fills
/// the wheel's Pinned slice and pastes from either picker count toward Recent.
/// Use from the UI thread.
/// </summary>
public sealed class UsageStore
{
    public UsageStore()
    {
        Data = JsonStore.TryRead<UsageData>(AppPaths.UsageFile) ?? new UsageData();
    }

    public UsageData Data { get; private set; }

    public event Action? Changed;

    public void RecordUse(LibraryItem item) => Mutate(d => d.RecordUse(ImageRef.From(item), DateTime.UtcNow));
    public void Pin(LibraryItem item) => Mutate(d => d.Pin(ImageRef.From(item)));
    public void Unpin(string path) => Mutate(d => d.Unpin(path));
    public bool IsPinned(string path) => Data.IsPinned(path);

    /// <summary>Replaces everything (used by the wheel editor's undo).</summary>
    public void Replace(UsageData data) => Mutate(_ => Data = data);

    /// <summary>Re-links moved files after a library rescan.</summary>
    public void Relink(LibrarySnapshot library)
    {
        bool a = WheelResolver.Relink(Data.Pinned, library);
        bool b = WheelResolver.Relink(Data.Recent, library);
        if (a || b) Mutate(_ => { });
    }

    private void Mutate(Action<UsageData> change)
    {
        change(Data);
        try { JsonStore.Write(AppPaths.UsageFile, Data); }
        catch (Exception ex) { Log.Error("Could not save usage.json", ex); }
        Changed?.Invoke();
    }
}
