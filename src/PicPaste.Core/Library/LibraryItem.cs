namespace PicPaste.Core.Library;

/// <summary>One image file found in a library folder. Immutable.</summary>
public sealed class LibraryItem
{
    public static readonly string[] SupportedExtensions = { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp" };

    public LibraryItem(string fullPath, string rootPath, long size, DateTime modifiedUtc, bool isCloudOnly = false)
    {
        FullPath = fullPath;
        RootPath = rootPath;
        Size = size;
        ModifiedUtc = modifiedUtc;
        IsCloudOnly = isCloudOnly;

        FileName = Path.GetFileName(fullPath);
        NameWithoutExtension = Path.GetFileNameWithoutExtension(fullPath);
        Extension = Path.GetExtension(fullPath).ToLowerInvariant();

        // Folder path relative to the library root, using "/" as separator: "reactions/cats" or "".
        var dir = Path.GetDirectoryName(fullPath) ?? "";
        var rel = Path.GetRelativePath(rootPath, dir);
        RelativeFolder = rel == "." ? "" : rel.Replace('\\', '/');
        Tags = RelativeFolder.Length == 0
            ? Array.Empty<string>()
            : RelativeFolder.Split('/', StringSplitOptions.RemoveEmptyEntries);
        TopFolder = Tags.Length > 0 ? Tags[0] : "";
        SearchText = (string.Join(' ', Tags) + " " + NameWithoutExtension).Trim();
    }

    public string FullPath { get; }
    public string RootPath { get; }
    public string FileName { get; }
    public string NameWithoutExtension { get; }
    public string Extension { get; }
    public long Size { get; }
    public DateTime ModifiedUtc { get; }

    /// <summary>True for OneDrive "Files On-Demand" placeholders that aren't downloaded yet.</summary>
    public bool IsCloudOnly { get; }

    /// <summary>Folder path relative to its library root ("reactions/cats"), "" for the root itself.</summary>
    public string RelativeFolder { get; }

    /// <summary>Folder names, used as search tags.</summary>
    public string[] Tags { get; }

    /// <summary>First folder below the root ("reactions"), or "".</summary>
    public string TopFolder { get; }

    /// <summary>Folder names + file name: what fuzzy search matches against.</summary>
    public string SearchText { get; }

    public bool IsGif => Extension == ".gif";

    public static bool IsSupported(string path) =>
        SupportedExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    public override string ToString() => FullPath;
}

/// <summary>An immutable snapshot of the whole library. Replaced as a whole when the library changes.</summary>
public sealed class LibrarySnapshot
{
    private readonly Dictionary<string, LibraryItem> _byPath;
    private readonly ILookup<(string, long), LibraryItem> _byNameAndSize;

    public LibrarySnapshot(IEnumerable<LibraryItem> items, DateTime createdUtc)
    {
        Items = items
            .GroupBy(i => i.FullPath, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(i => i.RelativeFolder, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        CreatedUtc = createdUtc;
        _byPath = Items.ToDictionary(i => i.FullPath, StringComparer.OrdinalIgnoreCase);
        _byNameAndSize = Items.ToLookup(i => (i.FileName.ToLowerInvariant(), i.Size));
        TopFolders = Items
            .Select(i => i.TopFolder)
            .Where(f => f.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
        AllFolders = Items
            .Select(i => i.RelativeFolder)
            .Where(f => f.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static LibrarySnapshot Empty { get; } = new(Array.Empty<LibraryItem>(), DateTime.MinValue);

    public IReadOnlyList<LibraryItem> Items { get; }
    public DateTime CreatedUtc { get; }

    /// <summary>Top-level subfolder names across all roots (used for the first-run wheel).</summary>
    public IReadOnlyList<string> TopFolders { get; }

    /// <summary>Every subfolder (relative path) across all roots (choices for Folder slices).</summary>
    public IReadOnlyList<string> AllFolders { get; }

    public LibraryItem? Find(string path) => _byPath.GetValueOrDefault(path);

    /// <summary>Finds a file that was moved inside the library: same file name and same size.</summary>
    public LibraryItem? FindByNameAndSize(string fileName, long size)
    {
        var matches = _byNameAndSize[(fileName.ToLowerInvariant(), size)];
        return matches.FirstOrDefault();
    }

    /// <summary>Items in a folder (relative path, e.g. "reactions") and all its subfolders.</summary>
    public IEnumerable<LibraryItem> InFolder(string relativeFolder)
    {
        var f = relativeFolder.Replace('\\', '/').Trim('/');
        return Items.Where(i =>
            i.RelativeFolder.Equals(f, StringComparison.OrdinalIgnoreCase) ||
            i.RelativeFolder.StartsWith(f + "/", StringComparison.OrdinalIgnoreCase));
    }
}
