using PicPaste.Core.Library;

namespace PicPaste.Core.Wheel;

/// <summary>Builds the first-run wheel.</summary>
public static class DefaultWheelFactory
{
    public const int MaxFolderSlices = 7;

    /// <summary>
    /// One Folder slice per top-level library subfolder (up to 7), then a Recent slice,
    /// then a Pinned slice if there's room, then empty Manual placeholder slices ("Add images").
    /// Always 8 slices (the default count).
    /// </summary>
    public static WheelLayout Create(LibrarySnapshot library)
    {
        var layout = new WheelLayout { SliceCount = WheelLayout.DefaultSlices };

        foreach (var folder in library.TopFolders.Take(MaxFolderSlices))
            layout.Slices.Add(new Slice { Type = SliceType.Folder, Folder = folder, Label = folder });

        layout.Slices.Add(new Slice { Type = SliceType.Recent, Label = "Recent" });
        if (layout.Slices.Count < WheelLayout.MaxSlices)
            layout.Slices.Add(new Slice { Type = SliceType.Pinned, Label = "Pinned" });

        while (layout.Slices.Count < WheelLayout.MaxSlices)
            layout.Slices.Add(new Slice { Type = SliceType.Manual });

        return layout.Normalize();
    }
}
