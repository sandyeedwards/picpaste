using PicPaste.Core.Layout;
using PicPaste.Core.Paste;
using PicPaste.Core.Thumbnails;
using PicPaste.Core.Update;

namespace PicPaste.Tests;

public class ScreenPlacementTests
{
    private static readonly PixelRect Work = new(0, 0, 1920, 1040);

    [Fact]
    public void CentresOnCursorWhenThereIsRoom()
    {
        var r = ScreenPlacement.CenterOn(960, 500, 440, 440, Work);
        Assert.Equal(new PixelRect(740, 280, 440, 440), r);
    }

    [Theory]
    [InlineData(5, 5)]            // top-left corner
    [InlineData(1915, 1035)]      // bottom-right corner
    [InlineData(1900, 20)]
    [InlineData(10, 1030)]
    public void StaysFullyOnScreenNearEdges(int x, int y)
    {
        var r = ScreenPlacement.CenterOn(x, y, 440, 440, Work);
        Assert.True(Work.Contains(r), r.ToString());
        Assert.Equal(440, r.Width);
    }

    [Fact]
    public void WorksOnASecondMonitorWithNegativeCoordinates()
    {
        var left = new PixelRect(-2560, -200, 2560, 1400);
        var r = ScreenPlacement.CenterOn(-2555, -190, 660, 660, left);   // 150% DPI wheel
        Assert.True(left.Contains(r));
    }

    [Fact]
    public void SearchPopupGoesBelowRightOfCursor()
    {
        var r = ScreenPlacement.BesideCursor(100, 100, 420, 480, Work, gap: 12);
        Assert.Equal(new PixelRect(112, 112, 420, 480), r);
    }

    [Fact]
    public void SearchPopupFlipsNearBottomRight()
    {
        var r = ScreenPlacement.BesideCursor(1900, 1000, 420, 480, Work, gap: 12);
        Assert.Equal(1900 - 12 - 420, r.Left);
        Assert.Equal(1000 - 12 - 480, r.Top);
        Assert.True(Work.Contains(r));
    }

    [Fact]
    public void WindowBiggerThanScreenIsShrunkToFit()
    {
        var tiny = new PixelRect(0, 0, 300, 300);
        var r = ScreenPlacement.CenterOn(150, 150, 440, 440, tiny);
        Assert.Equal(tiny, r);
    }
}

public class ThumbnailCacheKeyTests
{
    private static readonly DateTime T = new(2026, 5, 1, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void SameFileSameKey_PathCaseIgnored()
    {
        var a = new ThumbnailCacheKey(@"C:\Pics\A.png", T, 100, 256);
        var b = new ThumbnailCacheKey(@"c:\pics\a.PNG", T, 100, 256);
        Assert.Equal(a.MemoryKey, b.MemoryKey);
        Assert.Equal(a.FileName, b.FileName);
    }

    [Fact]
    public void ChangedFileGetsNewKey()
    {
        var a = new ThumbnailCacheKey(@"C:\Pics\A.png", T, 100, 256);
        Assert.NotEqual(a.FileName, (a with { ModifiedUtc = T.AddSeconds(1) }).FileName);
        Assert.NotEqual(a.FileName, (a with { Size = 101 }).FileName);
        Assert.NotEqual(a.FileName, (a with { PixelSize = 128 }).FileName);
        Assert.NotEqual(a.FileName, (a with { Path = @"C:\Pics\B.png" }).FileName);
    }

    [Fact]
    public void FileNameIsSafe()
    {
        var name = new ThumbnailCacheKey(@"\\server\share\weird:name?.png", T, 1, 256).FileName;
        Assert.Matches("^[0-9a-f]{40}\\.png$", name);
    }
}

public class ClipboardPlanTests
{
    [Fact]
    public void PngGetsBitmapPngAndOriginalFile()
    {
        var p = ClipboardFormatPlan.For(".png", "slack");
        Assert.True(p.Dib && p.Png && p.FileDrop);
        Assert.False(p.FileDropAsTempPng);
    }

    [Theory]
    [InlineData(".webp")]
    [InlineData(".bmp")]
    public void WebpAndBmpDropATempPng(string ext) =>
        Assert.True(ClipboardFormatPlan.For(ext, "ms-teams").FileDropAsTempPng);

    [Fact]
    public void GifKeepsFileForAnimationPlusFirstFrame()
    {
        var p = ClipboardFormatPlan.For(".GIF", "chrome.exe");
        Assert.True(p.FileDrop && p.Dib && p.StillIsFirstFrame);
    }

    [Theory]
    [InlineData("OUTLOOK.EXE")]
    [InlineData("olk")]
    [InlineData("winword")]
    public void OfficeAppsGetInlineImagesNotAttachments(string app) =>
        Assert.False(ClipboardFormatPlan.For(".png", app).FileDrop);
}

public class UpdateInfoTests
{
    [Theory]
    [InlineData("1.2.0", "1.1.9", true)]
    [InlineData("v1.2", "1.2.0", false)]
    [InlineData("1.2.0\nnotes here", "1.1.0", true)]
    [InlineData("garbage", "1.0.0", false)]
    [InlineData("1.0.0.1", "1.0.0", true)]
    public void ComparesVersions(string text, string current, bool newer) =>
        Assert.Equal(newer, UpdateInfo.IsNewer(UpdateInfo.ParseVersionText(text), Version.Parse(current)));

    [Fact]
    public void ReadsChecksumLine()
    {
        var hash = new string('A', 64);
        var text = $"1.2.0\r\nsha256={hash}\r\n";
        Assert.Equal(new Version(1, 2, 0, 0), UpdateInfo.ParseVersionText(text));
        Assert.Equal(new string('a', 64), UpdateInfo.ParseSha256(text));
        Assert.Null(UpdateInfo.ParseSha256("1.2.0"));
        Assert.Null(UpdateInfo.ParseSha256("1.2.0\nsha256=xyz"));
    }
}
