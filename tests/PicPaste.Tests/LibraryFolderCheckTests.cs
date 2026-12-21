using PicPaste.Core.Library;

namespace PicPaste.Tests;

public class LibraryFolderCheckTests
{
    static readonly string[] Broad = { @"C:\Users\pat", @"C:\Windows", @"C:\Program Files" };

    static FolderCheckResult Check(string folder, string[] top, string[] files, bool exists = true) =>
        LibraryFolderCheck.Check(folder, exists, top, files, Broad);

    [Fact]
    public void FolderWithImagesIsOk()
    {
        var r = Check(@"C:\Users\pat\Pictures\PicPaste", new[] { "reactions" }, new[] { @"reactions\yes.PNG" });
        Assert.True(r.IsOk);
    }

    [Fact]
    public void ProjectFolderIsFlaggedEvenWithImagesInside()
    {
        // The first PC ended up with the PicPaste source folder as its library.
        var r = Check(@"C:\Users\pat\Downloads\PicPaste", new[] { ".git", "src", "PicPaste.slnx" }, new[] { @"assets\icon.png" });
        Assert.Equal(FolderVerdict.LooksLikeProject, r.Verdict);
        Assert.Contains("PicPaste", r.Message);
    }

    [Theory]
    [InlineData("package.json")]
    [InlineData("App.csproj")]
    [InlineData("Directory.Build.props")]
    public void OtherProjectMarkersAreRecognised(string marker) =>
        Assert.Equal(FolderVerdict.LooksLikeProject, Check(@"D:\Code\thing", new[] { marker }, new[] { "a.png" }).Verdict);

    [Fact]
    public void FolderWithoutImagesIsFlagged()
    {
        var r = Check(@"C:\Users\pat\Documents\Reports", new[] { "q1.docx" }, new[] { "q1.docx", @"old\notes.txt" });
        Assert.Equal(FolderVerdict.NoImages, r.Verdict);
        Assert.Contains("Reports", r.Message);
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"D:\")]
    [InlineData(@"C:\Users\pat")]
    [InlineData(@"C:\Users\pat\")]
    [InlineData(@"c:\windows")]
    public void DrivesAndBigSystemFoldersAreTooBroad(string folder) =>
        Assert.Equal(FolderVerdict.TooBroad, Check(folder, new[] { "x" }, new[] { "a.png" }).Verdict);

    [Fact]
    public void MissingFolderIsReported() =>
        Assert.Equal(FolderVerdict.Missing, Check(@"\\server\gone", Array.Empty<string>(), Array.Empty<string>(), exists: false).Verdict);

    [Fact]
    public void StopsLookingAfterTheScanLimit()
    {
        // An image after the limit isn't found: the dialog never hangs on a huge folder.
        var files = Enumerable.Repeat("doc.txt", LibraryFolderCheck.MaxFilesToScan).Append("late.png");
        var r = LibraryFolderCheck.Check(@"D:\Big", true, new[] { "doc.txt" }, files, Broad);
        Assert.Equal(FolderVerdict.NoImages, r.Verdict);
    }
}
