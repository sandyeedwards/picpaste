using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using PicPaste.Logging;

namespace PicPaste.Theme;

/// <summary>
/// Follows the Windows light/dark setting and high-contrast mode, live.
/// Standard controls use WPF's built-in Fluent theme (Application.ThemeMode = System).
/// Our own popups (wheel, search) use the "PP.*" brushes below via DynamicResource, which update in place.
/// </summary>
public sealed class ThemeService
{
    private readonly Application _app;

    public ThemeService(Application app)
    {
        _app = app;
        try { _app.ThemeMode = ThemeMode.System; }
        catch (Exception ex) { Log.Warn("Fluent theme unavailable: " + ex.Message); }
        Apply();
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Accessibility or UserPreferenceCategory.VisualStyle)
                _app.Dispatcher.BeginInvoke(Apply);
        };
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast)) _app.Dispatcher.BeginInvoke(Apply);
        };
    }

    public bool IsDark { get; private set; }
    public bool IsHighContrast => SystemParameters.HighContrast;
    public Color Accent { get; private set; }

    public event Action? Changed;

    /// <summary>
    /// True when PicPaste may animate: Windows "Animation effects" is on and high contrast is off.
    /// Every animation in the app checks this, so both settings turn all motion off together.
    /// </summary>
    public static bool AnimationsEnabled => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

    public void Apply()
    {
        IsDark = ReadAppsUseDark();
        Accent = ReadAccent();
        var r = _app.Resources;

        if (IsHighContrast)
        {
            // High contrast: solid system colours, no translucency or glow.
            r["PP.Surface"] = SystemColors.WindowBrush;
            r["PP.SurfaceTranslucent"] = SystemColors.WindowBrush;
            r["PP.SliceFill"] = SystemColors.WindowBrush;
            r["PP.SliceHover"] = SystemColors.HighlightBrush;
            r["PP.SliceHoverText"] = SystemColors.HighlightTextBrush;   // readable on the Highlight fill
            r["PP.Text"] = SystemColors.WindowTextBrush;
            r["PP.SubText"] = SystemColors.WindowTextBrush;
            r["PP.Border"] = SystemColors.WindowTextBrush;
            r["PP.Accent"] = SystemColors.HighlightBrush;
            r["PP.AccentColor"] = SystemColors.HighlightColor;
            r["PP.SelectedFill"] = SystemColors.HighlightBrush;
            r["PP.HoverFill"] = SystemColors.ControlBrush;
            r["PP.WarningFill"] = SystemColors.WindowBrush;
            r["PP.WarningBorder"] = SystemColors.WindowTextBrush;
        }
        else if (IsDark)
        {
            r["PP.Surface"] = Brush(0xFF, 0x20, 0x20, 0x24);
            r["PP.SurfaceTranslucent"] = Brush(0xE0, 0x1C, 0x1C, 0x21);
            r["PP.SliceFill"] = Brush(0x40, 0x3A, 0x3A, 0x44);
            r["PP.SliceHover"] = new SolidColorBrush(Color.FromArgb(0x55, Accent.R, Accent.G, Accent.B)).Frozen();
            r["PP.Text"] = Brush(0xFF, 0xF2, 0xF2, 0xF5);
            r["PP.SliceHoverText"] = Brush(0xFF, 0xF2, 0xF2, 0xF5);
            r["PP.SubText"] = Brush(0xFF, 0xA8, 0xA8, 0xB3);
            r["PP.Border"] = Brush(0x50, 0xFF, 0xFF, 0xFF);
            r["PP.Accent"] = new SolidColorBrush(Accent).Frozen();
            r["PP.AccentColor"] = Accent;
            r["PP.SelectedFill"] = new SolidColorBrush(Color.FromArgb(0x66, Accent.R, Accent.G, Accent.B)).Frozen();
            r["PP.HoverFill"] = Brush(0x30, 0xFF, 0xFF, 0xFF);
            r["PP.WarningFill"] = Brush(0xFF, 0x43, 0x35, 0x19);
            r["PP.WarningBorder"] = Brush(0xFF, 0x9D, 0x7A, 0x1F);
        }
        else
        {
            r["PP.Surface"] = Brush(0xFF, 0xF9, 0xF9, 0xFB);
            r["PP.SurfaceTranslucent"] = Brush(0xE6, 0xF7, 0xF7, 0xFA);
            r["PP.SliceFill"] = Brush(0x50, 0xFF, 0xFF, 0xFF);
            r["PP.SliceHover"] = new SolidColorBrush(Color.FromArgb(0x45, Accent.R, Accent.G, Accent.B)).Frozen();
            r["PP.Text"] = Brush(0xFF, 0x1A, 0x1A, 0x1F);
            r["PP.SliceHoverText"] = Brush(0xFF, 0x1A, 0x1A, 0x1F);
            r["PP.SubText"] = Brush(0xFF, 0x5C, 0x5C, 0x66);
            r["PP.Border"] = Brush(0x30, 0x00, 0x00, 0x00);
            r["PP.Accent"] = new SolidColorBrush(Accent).Frozen();
            r["PP.AccentColor"] = Accent;
            r["PP.SelectedFill"] = new SolidColorBrush(Color.FromArgb(0x50, Accent.R, Accent.G, Accent.B)).Frozen();
            r["PP.HoverFill"] = Brush(0x18, 0x00, 0x00, 0x00);
            r["PP.WarningFill"] = Brush(0xFF, 0xFF, 0xF4, 0xCE);
            r["PP.WarningBorder"] = Brush(0xFF, 0xE0, 0xB0, 0x00);
        }
        Changed?.Invoke();
    }

    private static SolidColorBrush Brush(byte a, byte r, byte g, byte b) =>
        new SolidColorBrush(Color.FromArgb(a, r, g, b)).Frozen();

    private static bool ReadAppsUseDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    private static Color ReadAccent()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (key?.GetValue("AccentColor") is int abgr)
            {
                var c = Color.FromRgb((byte)(abgr & 0xFF), (byte)((abgr >> 8) & 0xFF), (byte)((abgr >> 16) & 0xFF));
                return c;
            }
        }
        catch { }
        return Color.FromRgb(0x00, 0x78, 0xD4);   // Windows default blue
    }
}

internal static class FreezeExtensions
{
    public static T Frozen<T>(this T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }
}
