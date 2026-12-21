using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PicPaste.Core.Library;

namespace PicPaste.Library;

/// <summary>
/// Runs <see cref="LibraryFolderCheck"/> against the real disk. Reads names and attributes only:
/// it never opens files, so OneDrive cloud-only files are not downloaded.
/// </summary>
public static class LibraryFolderProbe
{
    /// <summary>Checks a folder off the UI thread (network folders can be slow).</summary>
    public static Task<FolderCheckResult> CheckAsync(string folder) => Task.Run(() => Check(folder));

    public static FolderCheckResult Check(string folder)
    {
        try
        {
            bool exists = Directory.Exists(folder);
            return LibraryFolderCheck.Check(folder, exists,
                exists ? TopLevelNames(folder) : Array.Empty<string>(),
                exists ? AllFiles(folder) : Array.Empty<string>(),
                BroadFolders());
        }
        catch (Exception)
        {
            // Can't tell (permissions, network hiccup): don't stand in the way.
            return new FolderCheckResult(FolderVerdict.Ok, "");
        }
    }

    static IEnumerable<string> TopLevelNames(string folder) =>
        Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).OfType<string>().ToList();

    static IEnumerable<string> AllFiles(string folder) =>
        Directory.EnumerateFiles(folder, "*", new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.System,
        });

    static IEnumerable<string> BroadFolders() => new[]
    {
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
    }.Where(p => !string.IsNullOrEmpty(p));
}
