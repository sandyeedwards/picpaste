using PicPaste.Core.Library;
using PicPaste.Core.Wheel;

namespace PicPaste.Tests;

public class WheelLoadingTests
{
    private static string Json(string path) => System.Text.Json.JsonSerializer.Serialize(path);

    [Fact]
    public void LoadsWheelWithMissingFilesWithoutCrashing()
    {
        var lib = TestData.Library("reactions/yes.png");
        var json = $$"""
        {
          "sliceCount": 4,
          "slices": [
            { "label": "Mixed", "type": "Manual", "images": [
                { "path": {{Json(TestData.P("reactions", "yes.png"))}}, "name": "yes.png", "size": 100 },
                { "path": {{Json(TestData.P("gone.png"))}}, "name": "gone.png", "size": 5 } ] }
          ]
        }
        """;
        var layout = WheelFile.Parse(json);
        Assert.NotNull(layout);
        Assert.Equal(4, layout!.Slices.Count);       // padded to the slice count

        var slices = WheelResolver.Resolve(layout, lib, new UsageData(), _ => false);
        var mixed = slices[0];
        Assert.Equal(2, mixed.AllImages.Count);      // editor shows both…
        Assert.True(mixed.AllImages[1].Missing);     // …the missing one greyed out
        Assert.Single(mixed.Images);                 // the picker skips it
        Assert.Equal("yes.png", mixed.Cover!.Name);
    }

    [Fact]
    public void MovedFileIsRelinkedByNameAndSize()
    {
        var lib = TestData.Library("new-folder/cat.gif");   // size 100
        var layout = new WheelLayout { SliceCount = 4 };
        layout.Slices.Add(new Slice { Images = { new ImageRef(TestData.P("old-folder", "cat.gif"), "cat.gif", 100) } });
        layout.Normalize();

        var slices = WheelResolver.Resolve(layout, lib, new UsageData(), _ => false);
        Assert.False(slices[0].AllImages[0].Missing);
        Assert.Equal(TestData.P("new-folder", "cat.gif"), slices[0].AllImages[0].Path);

        Assert.True(WheelResolver.Relink(layout, lib));   // saved paths get fixed
        Assert.Equal(TestData.P("new-folder", "cat.gif"), layout.Slices[0].Images[0].Path);
    }

    [Fact]
    public void SameNameDifferentSizeIsNotRelinked()
    {
        var lib = TestData.Library("cat.gif");   // size 100
        var r = WheelResolver.ResolveRef(new ImageRef(TestData.P("x", "cat.gif"), "cat.gif", 999), lib, _ => false);
        Assert.True(r.Missing);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ not json")]
    [InlineData("null")]
    public void CorruptFileGivesNullNotAnException(string json) => Assert.Null(WheelFile.Parse(json));

    [Fact]
    public void MissingFileOnDiskGivesNull() =>
        Assert.Null(WheelFile.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json")));

    [Fact]
    public void SliceCountIsClampedAndHiddenSlicesAreKept()
    {
        var layout = WheelFile.Parse("""{ "sliceCount": 12, "slices": [] }""")!;
        Assert.Equal(8, layout.SliceCount);

        layout.Slices[7].Label = "keep me";
        layout.SliceCount = 4;
        layout.Normalize();
        Assert.Equal("keep me", layout.Slices[7].Label);   // lowering the count doesn't lose data
        Assert.Equal(4, layout.VisibleSlices.Count());
    }

    [Fact]
    public void FolderRecentAndPinnedSlicesFillAutomatically()
    {
        var lib = TestData.Library("reactions/b.png", "reactions/a.png", "reactions/sub/c.png", "work/x.png");
        var usage = new UsageData();
        usage.RecordUse(ImageRef.From(lib.Items.First(i => i.FileName == "x.png")), DateTime.UtcNow);
        usage.Pin(ImageRef.From(lib.Items.First(i => i.FileName == "b.png")));

        var layout = new WheelLayout
        {
            SliceCount = 4,
            Slices =
            {
                new Slice { Type = SliceType.Folder, Folder = "reactions" },
                new Slice { Type = SliceType.Recent },
                new Slice { Type = SliceType.Pinned },
            },
        }.Normalize();

        var s = WheelResolver.Resolve(layout, lib, usage, _ => false);
        Assert.Equal(new[] { "a.png", "b.png", "c.png" }, s[0].Images.Select(i => i.Name));
        Assert.Equal("reactions", s[0].Label);
        Assert.Equal("x.png", s[1].Images.Single().Name);
        Assert.Equal("b.png", s[2].Images.Single().Name);
        Assert.True(s[3].IsEmpty);
    }

    [Fact]
    public void FolderSortByRecentlyUsed()
    {
        var lib = TestData.Library("r/a.png", "r/b.png");
        var usage = new UsageData();
        usage.RecordUse(ImageRef.From(lib.Items[1]), DateTime.UtcNow);
        var layout = new WheelLayout
        {
            Slices = { new Slice { Type = SliceType.Folder, Folder = "r", Sort = FolderSort.RecentlyUsed } },
        }.Normalize();
        Assert.Equal("b.png", WheelResolver.Resolve(layout, lib, usage, _ => false)[0].Images[0].Name);
    }

    [Fact]
    public void CoverStartsCyclingAtItsPosition()
    {
        var lib = TestData.Library("a.png", "b.png", "c.png");
        var slice = new Slice { Images = lib.Items.Select(ImageRef.From).ToList(), Cover = ImageRef.From(lib.Items[2]) };
        var layout = new WheelLayout { Slices = { slice } }.Normalize();
        var r = WheelResolver.Resolve(layout, lib, new UsageData(), _ => false)[0];
        Assert.Equal(2, r.CoverIndex);
        Assert.Equal("c.png", r.Cover!.Name);
    }

    [Fact]
    public void FirstRunWheelHasFolderSlicesThenRecent()
    {
        var lib = TestData.Library("reactions/a.png", "memes/b.png", "root.png");
        var w = DefaultWheelFactory.Create(lib);
        Assert.Equal(4, w.SliceCount);   // 2 folders + Recent + Pinned; no empty placeholders shown
        Assert.Equal(SliceType.Folder, w.Slices[0].Type);
        Assert.Equal("memes", w.Slices[0].Folder);
        Assert.Equal("reactions", w.Slices[1].Folder);
        Assert.Equal(SliceType.Recent, w.Slices[2].Type);
        Assert.Equal(SliceType.Pinned, w.Slices[3].Type);
        Assert.Equal(SliceType.Manual, w.Slices[7].Type);
    }

    [Fact]
    public void FirstRunWheelCapsFolderSlicesAtSeven()
    {
        var lib = TestData.Library(Enumerable.Range(0, 10).Select(i => $"f{i}/x.png").ToArray());
        var w = DefaultWheelFactory.Create(lib);
        Assert.Equal(7, w.Slices.Count(s => s.Type == SliceType.Folder));
        Assert.Equal(SliceType.Recent, w.Slices[7].Type);
        Assert.Equal(8, w.SliceCount);
    }

    [Fact]
    public void EmptyLibraryGivesPlaceholderSlices()
    {
        var w = DefaultWheelFactory.Create(LibrarySnapshot.Empty);
        Assert.Equal(4, w.SliceCount);   // Recent, Pinned and two "Add images" slices
        var r = WheelResolver.Resolve(w, LibrarySnapshot.Empty, new UsageData(), _ => false);
        Assert.All(r, s => Assert.True(s.IsEmpty));
    }

    [Fact]
    public void UnnamedHandPickedSliceGetsANumberedLabel()
    {
        var lib = TestData.Library("a.png");
        var layout = new WheelLayout { Slices = { new Slice { Type = SliceType.Manual, Images = { ImageRef.From(lib.Items[0]) } } } }.Normalize();
        var r = WheelResolver.Resolve(layout, lib, new UsageData(), _ => false);
        Assert.Equal("Slice 1", r[0].Label);
        Assert.Equal("", r[1].Label);   // empty placeholder keeps no label ("Add images" is drawn)
    }
}
