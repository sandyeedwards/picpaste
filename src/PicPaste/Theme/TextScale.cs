using System;
using System.Windows;
using System.Windows.Media;
using PicPaste.Logging;

namespace PicPaste.Theme;

/// <summary>
/// Follows Windows' Settings > Accessibility > Text size (100%-225%). WPF doesn't apply it by itself, so
/// PicPaste's windows scale their content by this factor: forms (Settings, editor, welcome) grow with it, and
/// the popups grow too, capped so the wheel still fits on screen.
/// </summary>
public static class TextScale
{
    private static readonly Windows.UI.ViewManagement.UISettings? Settings = TryCreate();

    /// <summary>The Windows text-size factor: 1.0 = 100%.</summary>
    public static double Factor
    {
        get
        {
            try { return Math.Clamp(Settings?.TextScaleFactor ?? 1.0, 1.0, 2.25); }
            catch { return 1.0; }
        }
    }

    /// <summary>Raised (on a background thread) when the user changes the text size.</summary>
    public static event Action? Changed;

    /// <summary>Scales a form window's content and keeps it scaled when the setting changes.</summary>
    public static void Apply(Window window)
    {
        void Update()
        {
            if (window.Content is FrameworkElement root)
                root.LayoutTransform = Factor > 1.0 ? new ScaleTransform(Factor, Factor) : Transform.Identity;
        }
        Update();
        Action handler = () => window.Dispatcher.BeginInvoke(Update);
        Changed += handler;
        window.Closed += (_, _) => Changed -= handler;
    }

    private static Windows.UI.ViewManagement.UISettings? TryCreate()
    {
        try
        {
            var s = new Windows.UI.ViewManagement.UISettings();
            s.TextScaleFactorChanged += (_, _) => Changed?.Invoke();
            return s;
        }
        catch (Exception ex)
        {
            Log.Warn("Text size setting unavailable: " + ex.Message);
            return null;
        }
    }
}
