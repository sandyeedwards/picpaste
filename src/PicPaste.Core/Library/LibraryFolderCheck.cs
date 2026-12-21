namespace PicPaste.Core.Library;

/// <summary>What <see cref="LibraryFolderCheck"/> thinks of a folder someone wants to add to the library.</summary>
public enum FolderVerdict
{
    /// <summary>Has images; add it.</summary>
    Ok,
    /// <summary>Can't be reached (offline network share, deleted folder).</summary>
    Missing,
    /// <summary>A whole drive, the user folder or a Windows folder: far too much to scan.</summary>
    TooBroad,
    /// <summary>Looks like a code project (.git, .sln, .csproj, package.json…), not an image folder.</summary>
    LooksLikeProject,
    /// <summary>No PNG/JPG/GIF/WEBP/BMP files anywhere inside it.</summary>
    NoImages,
}

public sealed record FolderCheckResult(FolderVerdict Verdict, string Message)
{
    public bool IsOk => Verdict == FolderVerdict.Ok;
}

/// <summary>
/// Sanity check before a folder is added to the library, so a wrong pick in the folder dialog
/// (the project folder, C:\, Downloads with no images…) doesn't leave the wheel empty or make
/// PicPaste scan a whole drive. The caller asks "Add it anyway?" when the verdict isn't Ok.
/// The file system is passed in, so this is unit-testable.
/// </summary>
public static class LibraryFolderCheck
{
    /// <summary>Stop looking for images after this many files (a huge folder shouldn't hang the dialog).</summary>
    public const int MaxFilesToScan = 20_000;

    static readonly string[] ProjectMarkers = { ".git", "package.json", "Directory.Build.props", "pyproject.toml" };
    static readonly string[] ProjectExtensions = { ".sln", ".slnx", ".csproj", ".vbproj", ".vcxproj" };

    /// <param name="folder">The folder that was picked.</param>
    /// <param name="exists">Whether the folder exists.</param>
    /// <param name="topLevelNames">File and folder names directly inside it.</param>
    /// <param name="allFiles">Every file inside it, subfolders included (read lazily, stops early).</param>
    /// <param name="broadFolders">Folders too big to use: the user folder, Windows, Program Files.</param>
    public static FolderCheckResult Check(string folder, bool exists, IEnumerable<string> topLevelNames,
        IEnumerable<string> allFiles, IEnumerable<string> broadFolders)
    {
        string name = DisplayName(folder);
        if (!exists)
            return new(FolderVerdict.Missing, $"PicPaste can't reach \"{name}\" right now.");

        string trimmed = Trim(folder);
        bool isDriveRoot = string.Equals(trimmed, Trim(Path.GetPathRoot(folder) ?? ""), StringComparison.OrdinalIgnoreCase);
        if (isDriveRoot || broadFolders.Any(b => string.Equals(Trim(b), trimmed, StringComparison.OrdinalIgnoreCase)))
            return new(FolderVerdict.TooBroad,
                $"\"{name}\" is a very large folder. PicPaste would look through everything in it, which is slow, " +
                "and the wheel would fill with unrelated pictures. Pick a folder that holds just your paste images.");

        var top = topLevelNames.ToList();
        if (top.Any(t => ProjectMarkers.Contains(t, StringComparer.OrdinalIgnoreCase) ||
                         ProjectExtensions.Contains(Path.GetExtension(t), StringComparer.OrdinalIgnoreCase)))
            return new(FolderVerdict.LooksLikeProject,
                $"\"{name}\" looks like a program's project folder, not an image folder.");

        if (!allFiles.Take(MaxFilesToScan).Any(LibraryItem.IsSupported))
            return new(FolderVerdict.NoImages,
                $"There are no images (PNG, JPG, GIF, WEBP or BMP) in \"{name}\", so it would add nothing to the wheel.");

        return new(FolderVerdict.Ok, "");
    }

    static string Trim(string path) => path.TrimEnd('\\', '/');

    static string DisplayName(string folder)
    {
        string trimmed = Trim(folder);
        string last = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(last) ? folder : last;
    }
}
