using System.Text.Json.Serialization;
using PicPaste.Core.Library;

namespace PicPaste.Core.Wheel;

[JsonConverter(typeof(JsonStringEnumConverter<SliceType>))]
public enum SliceType
{
    /// <summary>Hand-picked, ordered list.</summary>
    Manual,
    /// <summary>Filled automatically from a library subfolder.</summary>
    Folder,
    /// <summary>The last 10 images used.</summary>
    Recent,
    /// <summary>Images pinned from Search or the wheel editor.</summary>
    Pinned,
}

[JsonConverter(typeof(JsonStringEnumConverter<FolderSort>))]
public enum FolderSort
{
    Name,
    RecentlyUsed,
}

/// <summary>
/// A reference to an image file. Path is the main key; Name + Size let us re-link a file
/// that was moved within the library (or that lives at a different path on a coworker's PC).
/// </summary>
public sealed record ImageRef(string Path, string Name, long Size)
{
    public static ImageRef From(LibraryItem item) => new(item.FullPath, item.FileName, item.Size);

    public bool SameFileAs(ImageRef other) =>
        Path.Equals(other.Path, StringComparison.OrdinalIgnoreCase);
}

/// <summary>One wheel slice.</summary>
public sealed class Slice
{
    public string Label { get; set; } = "";
    public SliceType Type { get; set; } = SliceType.Manual;

    /// <summary>Folder slices: library subfolder relative to a root, e.g. "reactions".</summary>
    public string? Folder { get; set; }

    public FolderSort Sort { get; set; } = FolderSort.Name;

    /// <summary>Cover image. Null = use the first image.</summary>
    public ImageRef? Cover { get; set; }

    /// <summary>Manual slices: the ordered image list.</summary>
    public List<ImageRef> Images { get; set; } = new();

    public Slice Clone() => new()
    {
        Label = Label,
        Type = Type,
        Folder = Folder,
        Sort = Sort,
        Cover = Cover,
        Images = Images.ToList(),
    };
}

/// <summary>
/// The wheel, as saved in %APPDATA%\PicPaste\wheel.json.
/// Slices holds up to 8 entries; only the first SliceCount are shown. Lowering the count
/// therefore never throws away a slice's contents.
/// </summary>
public sealed class WheelLayout
{
    public const int MinSlices = 4;
    public const int MaxSlices = 8;
    public const int DefaultSlices = 8;

    public int Version { get; set; } = 1;
    public int SliceCount { get; set; } = DefaultSlices;
    public List<Slice> Slices { get; set; } = new();

    /// <summary>Clamps the count and makes sure there is a Slice object for every visible position.</summary>
    public WheelLayout Normalize()
    {
        SliceCount = Math.Clamp(SliceCount, MinSlices, MaxSlices);
        Slices ??= new List<Slice>();
        Slices.RemoveAll(s => s is null);
        while (Slices.Count < SliceCount) Slices.Add(new Slice());
        if (Slices.Count > MaxSlices) Slices.RemoveRange(MaxSlices, Slices.Count - MaxSlices);
        foreach (var s in Slices)
        {
            s.Images ??= new List<ImageRef>();
            s.Images.RemoveAll(i => i is null || string.IsNullOrWhiteSpace(i.Path));
            s.Label ??= "";
        }
        return this;
    }

    public IEnumerable<Slice> VisibleSlices => Slices.Take(SliceCount);

    public WheelLayout Clone() => new()
    {
        Version = Version,
        SliceCount = SliceCount,
        Slices = Slices.Select(s => s.Clone()).ToList(),
    };
}
