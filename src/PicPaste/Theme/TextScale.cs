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

    /// <summary>
    /// Scales a form window's content and keeps it scaled when the setting changes. The window grows wider with the
    /// text (so the content isn't squeezed into the same width) and is never taller than the screen's work area;
    /// windows whose content sits in a ScrollViewer scroll instead of running off the screen.
    /// </summary>
    public static void Apply(Window window)
    {
        double baseWidth = window.Width, baseMinWidth = window.MinWidth;
        void Update()
        {
            double f = Factor;
            var work = SystemParameters.WorkArea;
            // Scale what's inside a ScrollViewer, not the ScrollViewer itself, so the scroll bar keeps its size.
            var target = window.Content is System.Windows.Controls.ScrollViewer { Content: FrameworkElement inner } ? inner : window.Content as FrameworkElement;
            if (target is not null) target.LayoutTransform = f > 1.0 ? new ScaleTransform(f, f) : Transform.Identity;
            if (!double.IsNaN(baseWidth)) window.Width = Math.Min(baseWidth * f, work.Width * 0.95);
            if (baseMinWidth > 0) window.MinWidth = Math.Min(baseMinWidth * f, work.Width * 0.95);
            window.MaxHeight = work.Height * 0.95;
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
