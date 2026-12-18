using PicPaste.Core.Settings;
using PicPaste.Core.Wheel;

namespace PicPaste.Tests;

public class OfficeDefaultsFileTests
{
    /// <summary>The sample shipped in the repo must stay valid (comments are allowed).</summary>
    [Fact]
    public void SampleDefaultsFileParses()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "picpaste.defaults.sample.json")))
            dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);

        var d = JsonStore.TryRead<OfficeDefaults>(Path.Combine(dir!, "picpaste.defaults.sample.json"));
        Assert.NotNull(d);
        Assert.Equal(PickerStyle.Wheel, d!.PickerStyle);
        Assert.Equal(2, d.LibraryFolders!.Count);
        Assert.NotNull(d.UpdateFolder);
        Assert.Equal(6, d.Wheel!.Normalize().SliceCount);
        Assert.Equal(SliceType.Folder, d.Wheel.Slices[0].Type);
    }
}
