using PicPaste.Core.Library;

namespace PicPaste.Core.Wheel;

/// <summary>Builds the first-run wheel.</summary>
public static class DefaultWheelFactory
{
    public const int MaxFolderSlices = 7;

    /// <summary>
    /// One Folder slice per top-level library subfolder (up to 7), then a Recent slice, then a Pinned slice if
    /// there's room. Only those slices are shown (at least 4), so a new wheel isn't a ring of empty
    /// "Add images" placeholders. Empty Manual slices fill the rest up to 8, hidden until the slice count
    /// is raised in the editor or Settings.
    /// </summary>
    public static WheelLayout Create(LibrarySnapshot library)
    {
        var layout = new WheelLayout();

        foreach (var folder in library.TopFolders.Take(MaxFolderSlices))
            layout.Slices.Add(new Slice { Type = SliceType.Folder, Folder = folder, Label = folder });

        layout.Slices.Add(new Slice { Type = SliceType.Recent, Label = "Recent" });
        if (layout.Slices.Count < WheelLayout.MaxSlices)
            layout.Slices.Add(new Slice { Type = SliceType.Pinned, Label = "Pinned" });

        layout.SliceCount = Math.Max(WheelLayout.MinSlices, layout.Slices.Count);
        while (layout.Slices.Count < WheelLayout.MaxSlices)
            layout.Slices.Add(new Slice { Type = SliceType.Manual });

        return layout.Normalize();
    }
}
