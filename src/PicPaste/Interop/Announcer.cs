using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace PicPaste.Interop;

/// <summary>
/// Tells screen readers (Narrator, NVDA, JAWS) about changes they can't see for themselves, such as which slice
/// is highlighted on the wheel or which thumbnail is selected in a grid. It uses a "live region": an invisible
/// text element whose changes are read out politely, without moving keyboard focus.
/// </summary>
public static class Announcer
{
    /// <summary>Makes an invisible live-region text block to add to a window or control.</summary>
    public static TextBlock CreateLiveRegion()
    {
        var t = new TextBlock { Width = 1, Height = 1, Opacity = 0, IsHitTestVisible = false, Focusable = false };
        AutomationProperties.SetLiveSetting(t, AutomationLiveSetting.Polite);
        return t;
    }

    /// <summary>Sets the text and asks screen readers to read it (only when it actually changed).</summary>
    public static void Announce(TextBlock liveRegion, string text)
    {
        if (liveRegion.Text == text) return;
        liveRegion.Text = text;
        AutomationProperties.SetName(liveRegion, text);
        if (!AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) return;   // no screen reader running
        var peer = UIElementAutomationPeer.FromElement(liveRegion) ?? UIElementAutomationPeer.CreatePeerForElement(liveRegion);
        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
