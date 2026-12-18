using PicPaste.Core.Library;

namespace PicPaste.Tests;

/// <summary>Helpers to build fake libraries without touching the disk.</summary>
internal static class TestData
{
    public static readonly string Root = Path.Combine(Path.GetTempPath(), "picpaste-test-lib");

    public static string P(params string[] parts) => Path.Combine(new[] { Root }.Concat(parts).ToArray());

    public static LibraryItem Item(string relPath, long size = 100) =>
        new(P(relPath.Split('/')), Root, size, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

    public static LibrarySnapshot Library(params string[] relPaths) =>
        new(relPaths.Select(p => Item(p)), DateTime.UtcNow);
}
