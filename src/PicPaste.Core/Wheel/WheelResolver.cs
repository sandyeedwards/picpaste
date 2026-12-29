using PicPaste.Core.Library;

namespace PicPaste.Core.Wheel;

/// <summary>An image ready to show on the wheel. Missing = the file can't be found (shown greyed, never pasted).</summary>
public sealed record ResolvedImage(string Path, string Name, bool Missing, LibraryItem? Item);

/// <summary>A slice with its image list worked out from the library and usage data.</summary>
public sealed class ResolvedSlice
{
    public required int Index { get; init; }
    public required Slice Source { get; init; }
    public required string Label { get; init; }

    /// <summary>All images including missing ones (for the editor).</summary>
    public required IReadOnlyList<ResolvedImage> AllImages { get; init; }

    /// <summary>Only images that exist (for the picker).</summary>
    public IReadOnlyList<ResolvedImage> Images => AllImages.Where(i => !i.Missing).ToList();

    /// <summary>Cover image, or null for an empty slice.</summary>
    public ResolvedImage? Cover { get; init; }

    /// <summary>Index into <see cref="Images"/> of the cover (where cycling starts).</summary>
    public int CoverIndex { get; init; }

    public bool IsEmpty => !AllImages.Any(i => !i.Missing);
}

/// <summary>
/// Turns the saved wheel layout into concrete image lists.
/// Never throws for missing files: they are re-linked by name + size when possible, otherwise marked Missing.
/// </summary>
public static class WheelResolver
{
    public const int RecentSliceSize = 10;

    /// <param name="fileExists">Checks files outside the library index (defaults to File.Exists).</param>
    public static IReadOnlyList<ResolvedSlice> Resolve(
        WheelLayout layout, LibrarySnapshot library, UsageData usage, Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        var result = new List<ResolvedSlice>();
        int index = 0;
        foreach (var slice in layout.VisibleSlices)
        {
            var images = slice.Type switch
            {
                SliceType.Folder => FolderImages(slice, library, usage),
                SliceType.Recent => usage.Recent.Select(r => ResolveRef(r, library, fileExists))
                                        .Where(r => !r.Missing).Take(RecentSliceSize).ToList(),
                SliceType.Pinned => usage.Pinned.Select(r => ResolveRef(r, library, fileExists)).ToList(),
                _ => slice.Images.Select(r => ResolveRef(r, library, fileExists)).ToList(),
            };

            var present = images.Where(i => !i.Missing).ToList();
            ResolvedImage? cover = null;
            int coverIndex = 0;
            if (slice.Cover is not null)
            {
                var c = ResolveRef(slice.Cover, library, fileExists);
                var found = present.FindIndex(p => p.Path.Equals(c.Path, StringComparison.OrdinalIgnoreCase));
                if (found >= 0) { cover = present[found]; coverIndex = found; }
                else if (!c.Missing) cover = c;   // cover may be an image that isn't in the list
            }
            cover ??= present.FirstOrDefault();

            result.Add(new ResolvedSlice
            {
                Index = index++,
                Source = slice,
                // A hand-picked slice nobody named still needs a name on the wheel ("Slice 3").
                Label = DisplayLabel(slice) is { Length: > 0 } label ? label
                      : present.Count > 0 ? $"Slice {index}" : "",
                AllImages = images,
                Cover = cover,
                CoverIndex = coverIndex,
            });
        }
        return result;
    }

    public static string DisplayLabel(Slice slice)
    {
        if (!string.IsNullOrWhiteSpace(slice.Label)) return slice.Label.Trim();
        return slice.Type switch
        {
            SliceType.Recent => "Recent",
            SliceType.Pinned => "Pinned",
            SliceType.Folder when !string.IsNullOrEmpty(slice.Folder) =>
                slice.Folder.Replace('\\', '/').TrimEnd('/').Split('/').Last(),
            _ => "",
        };
    }

    private static List<ResolvedImage> FolderImages(Slice slice, LibrarySnapshot library, UsageData usage)
    {
        if (string.IsNullOrWhiteSpace(slice.Folder)) return new();
        var items = library.InFolder(slice.Folder);
        items = slice.Sort == FolderSort.RecentlyUsed
            ? items.OrderByDescending(i => usage.LastUsed(i.FullPath))
                   .ThenBy(i => i.FileName, StringComparer.OrdinalIgnoreCase)
            : items.OrderBy(i => i.FileName, StringComparer.OrdinalIgnoreCase);
        return items.Select(i => new ResolvedImage(i.FullPath, i.FileName, false, i)).ToList();
    }

    /// <summary>
    /// Finds the file for a reference: exact path in the library, then by name + size in the library
    /// (file moved within the library), then on disk (file outside the library), else Missing.
    /// </summary>
    public static ResolvedImage ResolveRef(ImageRef r, LibrarySnapshot library, Func<string, bool> fileExists)
    {
        var item = library.Find(r.Path);
        if (item is not null) return new ResolvedImage(item.FullPath, item.FileName, false, item);

        if (!string.IsNullOrEmpty(r.Name))
        {
            var moved = library.FindByNameAndSize(r.Name, r.Size);
            if (moved is not null) return new ResolvedImage(moved.FullPath, moved.FileName, false, moved);
        }

        bool exists;
        try { exists = fileExists(r.Path); } catch { exists = false; }
        var name = string.IsNullOrEmpty(r.Name) ? Path.GetFileName(r.Path) : r.Name;
        return new ResolvedImage(r.Path, name, !exists, null);
    }

    /// <summary>
    /// Rewrites references in the layout to their re-linked paths so the next load is direct.
    /// Returns true if anything changed (caller saves).
    /// </summary>
    public static bool Relink(WheelLayout layout, LibrarySnapshot library)
    {
        bool changed = false;
        foreach (var slice in layout.Slices)
        {
            for (int i = 0; i < slice.Images.Count; i++)
            {
                var fixedRef = RelinkOne(slice.Images[i], library);
                if (fixedRef is not null) { slice.Images[i] = fixedRef; changed = true; }
            }
            if (slice.Cover is not null && RelinkOne(slice.Cover, library) is { } c) { slice.Cover = c; changed = true; }
        }
        return changed;
    }

    public static bool Relink(List<ImageRef> refs, LibrarySnapshot library)
    {
        bool changed = false;
        for (int i = 0; i < refs.Count; i++)
        {
            var fixedRef = RelinkOne(refs[i], library);
            if (fixedRef is not null) { refs[i] = fixedRef; changed = true; }
        }
        return changed;
    }

    private static ImageRef? RelinkOne(ImageRef r, LibrarySnapshot library)
    {
        if (library.Find(r.Path) is not null) return null;
        var moved = library.FindByNameAndSize(r.Name, r.Size);
        return moved is null ? null : ImageRef.From(moved);
    }
}
