using System;
using System.Windows;
using System.Windows.Interop;
using PicPaste.Core.Layout;

namespace PicPaste.Interop;

/// <summary>
/// Positions popups in physical pixels on the monitor under the cursor. This avoids WPF's device-independent
/// coordinates, which get confusing on mixed-DPI multi-monitor setups.
/// </summary>
internal static class WindowPlacer
{
    public readonly record struct MonitorInfo(PixelRect WorkArea, double Scale);

    public static Native.POINT Cursor()
    {
        Native.GetCursorPos(out var p);
        return p;
    }

    public static MonitorInfo MonitorAt(Native.POINT p)
    {
        var mon = Native.MonitorFromPoint(p, Native.MONITOR_DEFAULTTONEAREST);
        var info = new Native.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(mon, ref info);
        var w = info.rcWork;
        double scale = 1.0;
        if (Native.GetDpiForMonitor(mon, 0 /* MDT_EFFECTIVE_DPI */, out uint dpiX, out _) == 0 && dpiX > 0) scale = dpiX / 96.0;
        return new MonitorInfo(new PixelRect(w.Left, w.Top, w.Right - w.Left, w.Bottom - w.Top), scale);
    }

    /// <summary>
    /// Moves the (hidden) window to the given physical rectangle. Done twice: the first move may cross onto a
    /// monitor with a different DPI, which makes WPF rescale the window; the second move then lands it exactly.
    /// </summary>
    public static void MoveTo(Window window, PixelRect r)
    {
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        const uint flags = Native.SWP_NOACTIVATE | Native.SWP_NOZORDER;
        Native.SetWindowPos(hwnd, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, flags);
        Native.SetWindowPos(hwnd, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, flags);
    }

    /// <summary>Restricts the cursor to the window's rectangle (used while the wheel is held).</summary>
    public static void ClipCursorTo(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (Native.GetWindowRect(hwnd, out var rect)) Native.ClipCursor(ref rect);
    }

    public static void ReleaseCursor() => Native.ClipCursorNone(IntPtr.Zero);

    /// <summary>Physical-pixel centre of a window.</summary>
    public static (int X, int Y) CenterOf(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        Native.GetWindowRect(hwnd, out var r);
        return ((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
    }

    public static double ScaleOf(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var dpi = hwnd == IntPtr.Zero ? 96u : Native.GetDpiForWindow(hwnd);
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }
}
