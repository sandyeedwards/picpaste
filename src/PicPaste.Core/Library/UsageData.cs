using PicPaste.Core.Wheel;

namespace PicPaste.Core.Library;

/// <summary>
/// Pinned and Recent images, shared by both picker styles.
/// Stored in %APPDATA%\PicPaste\usage.json.
/// </summary>
public sealed class UsageData
{
    public const int MaxRecent = 50;

    /// <summary>Most recently used first.</summary>
    public List<ImageRef> Recent { get; set; } = new();

    /// <summary>Newest pin first ("Pin to top").</summary>
    public List<ImageRef> Pinned { get; set; } = new();

    /// <summary>Last time each file was pasted (key = full path, lower-case). Used for "most recently used" sort.</summary>
    public Dictionary<string, DateTime> LastUsedUtc { get; set; } = new();

    public void RecordUse(ImageRef image, DateTime nowUtc)
    {
        Recent.RemoveAll(r => r.SameFileAs(image));
        Recent.Insert(0, image);
        if (Recent.Count > MaxRecent) Recent.RemoveRange(MaxRecent, Recent.Count - MaxRecent);
        LastUsedUtc[image.Path.ToLowerInvariant()] = nowUtc;
    }

    public bool IsPinned(string path) => Pinned.Any(p => p.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    public void Pin(ImageRef image)
    {
        Pinned.RemoveAll(p => p.SameFileAs(image));
        Pinned.Insert(0, image);
    }

    public void Unpin(string path) =>
        Pinned.RemoveAll(p => p.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    public DateTime LastUsed(string path) =>
        LastUsedUtc.TryGetValue(path.ToLowerInvariant(), out var t) ? t : DateTime.MinValue;

    public UsageData Clone() => new()
    {
        Recent = Recent.ToList(),
        Pinned = Pinned.ToList(),
        LastUsedUtc = new Dictionary<string, DateTime>(LastUsedUtc),
    };
}
