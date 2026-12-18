using System;
using System.Collections.Generic;
using System.Windows.Interop;

namespace PicPaste.Interop;

/// <summary>
/// One invisible top-level window that receives WM_HOTKEY, tray icon callbacks, and owns the clipboard.
/// (A real top-level window rather than a message-only one, because the "TaskbarCreated" broadcast that tells us
/// to re-add the tray icon after Explorer restarts isn't sent to message-only windows.)
/// </summary>
public sealed class MessageWindow : IDisposable
{
    private readonly HwndSource _source;
    private readonly List<Func<int, IntPtr, IntPtr, bool>> _handlers = new();

    public MessageWindow()
    {
        var p = new HwndSourceParameters("PicPasteMessageWindow")
        {
            Width = 0,
            Height = 0,
            PositionX = -32000,
            PositionY = -32000,
            WindowStyle = unchecked((int)0x80000000),   // WS_POPUP, not visible
            ExtendedWindowStyle = 0x00000080,           // WS_EX_TOOLWINDOW: never in taskbar / Alt+Tab
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
    }

    public IntPtr Handle => _source.Handle;

    /// <summary>Adds a handler; return true from it to mark the message handled.</summary>
    public void AddHandler(Func<int, IntPtr, IntPtr, bool> handler) => _handlers.Add(handler);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        foreach (var h in _handlers)
            if (h(msg, wParam, lParam)) { handled = true; break; }
        return IntPtr.Zero;
    }

    public void Dispose() => _source.Dispose();
}
