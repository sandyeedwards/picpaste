using PicPaste.Core.Picker;
using PicPaste.Core.Settings;

namespace PicPaste.Tests;

public class PickerStyleTests
{
    private sealed class FakePicker : IPicker
    {
        public int Opens;
        public bool IsOpen { get; private set; }
        public void Open(PickerContext context) { Opens++; IsOpen = true; }
        public void Close() => IsOpen = false;
    }

    private static readonly PickerContext Ctx = new(42, DateTime.UtcNow);

    [Fact]
    public void HotkeyOpensOnlyTheChosenStyle()
    {
        var settings = new AppSettings();   // default = Wheel
        var wheel = new FakePicker();
        var search = new FakePicker();
        var router = new PickerRouter(() => settings.PickerStyle, wheel, search);

        router.OnHotkey(Ctx);
        Assert.True(wheel.IsOpen);
        Assert.False(search.IsOpen);
    }

    [Fact]
    public void ChangingTheSettingTakesEffectOnTheNextPressWithoutRestart()
    {
        var settings = new AppSettings();
        var wheel = new FakePicker();
        var search = new FakePicker();
        var router = new PickerRouter(() => settings.PickerStyle, wheel, search);

        router.OnHotkey(Ctx);
        Assert.True(wheel.IsOpen);

        settings.PickerStyle = PickerStyle.Search;
        router.OnStyleChanged();
        Assert.False(wheel.IsOpen);           // anything open is closed on change

        router.OnHotkey(Ctx);
        Assert.True(search.IsOpen);
        Assert.False(wheel.IsOpen);
        Assert.Equal(1, wheel.Opens);
        Assert.Equal(1, search.Opens);
    }

    [Fact]
    public void PressingTheHotkeyAgainClosesTheOpenPicker()
    {
        var wheel = new FakePicker();
        var router = new PickerRouter(() => PickerStyle.Wheel, wheel, new FakePicker());
        router.OnHotkey(Ctx);
        router.OnHotkey(Ctx);
        Assert.False(wheel.IsOpen);
    }

    [Fact]
    public void WheelOnlyUiIsHiddenForSearch()
    {
        Assert.True(PickerUiRules.ShowWheelUi(PickerStyle.Wheel));
        Assert.False(PickerUiRules.ShowWheelUi(PickerStyle.Search));
    }

    [Fact]
    public void OfficeDefaultsSetTheStyleButUsersCanChangeIt()
    {
        var defaults = new OfficeDefaults { PickerStyle = PickerStyle.Search, Hotkey = "ctrl+shift+p" };
        var s = new AppSettings();
        defaults.ApplyTo(s);
        Assert.Equal(PickerStyle.Search, s.PickerStyle);
        Assert.Equal("Ctrl+Shift+P", s.Hotkey);

        s.PickerStyle = PickerStyle.Wheel;    // a person's own choice wins afterwards
        Assert.Equal(PickerStyle.Wheel, s.PickerStyle);
    }

    [Fact]
    public void StyleRoundTripsThroughJsonAsText()
    {
        var json = JsonStore.Serialize(new AppSettings { PickerStyle = PickerStyle.Search });
        Assert.Contains("\"Search\"", json);
        Assert.Equal(PickerStyle.Search, JsonStore.Deserialize<AppSettings>(json)!.PickerStyle);
    }
}

public class HotkeyTests
{
    [Fact]
    public void DefaultIsCtrlAltZ()
    {
        Assert.Equal("Ctrl+Alt+Z", HotkeySpec.Default.ToString());
        Assert.Equal("Ctrl+Alt+Z", new AppSettings().Hotkey);
    }

    [Theory]
    [InlineData("Ctrl+Alt+Space", "Ctrl+Alt+Space")]
    [InlineData("alt + ctrl + space", "Ctrl+Alt+Space")]
    [InlineData("Win+Shift+F9", "Shift+Win+F9")]
    [InlineData("Ctrl+P", "Ctrl+P")]
    [InlineData("shift+ctrl+z", "Ctrl+Shift+Z")]
    public void ParsesAndFormats(string input, string expected)
    {
        Assert.True(HotkeySpec.TryParse(input, out var hk));
        Assert.Equal(expected, hk.ToString());
    }

    [Theory]
    [InlineData("Space")]            // no modifier
    [InlineData("Shift+A")]          // shift alone blocks typing
    [InlineData("Ctrl+Alt")]         // no key
    [InlineData("Ctrl+A+B")]         // two keys
    [InlineData("Ctrl+Banana")]
    [InlineData("")]
    public void RejectsInvalid(string input) => Assert.False(HotkeySpec.TryParse(input, out _));
}
