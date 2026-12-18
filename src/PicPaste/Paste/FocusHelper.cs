using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using PicPaste.Interop;

namespace PicPaste.Paste;

/// <summary>Brings the original window back to the front, and checks whether we're allowed to type into it.</summary>
public static class FocusHelper
{
    /// <summary>
    /// Focuses the window and verifies it really became the foreground window.
    /// Pressing our hotkey gives us the right to change the foreground window; if Windows still refuses,
    /// try AttachThreadInput, then the "send a harmless key first" trick.
    /// </summary>
    public static bool Focus(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd)) return false;
        if (Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, Native.SW_RESTORE);

        // 1) Plain SetForegroundWindow.
        Native.SetForegroundWindow(hwnd);
        if (WaitForForeground(hwnd)) return true;

        // 2) Attach our input queue to the current foreground thread and the target's thread.
        uint me = Native.GetCurrentThreadId();
        uint fgThread = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out _);
        uint targetThread = Native.GetWindowThreadProcessId(hwnd, out _);
        bool a1 = fgThread != me && Native.AttachThreadInput(me, fgThread, true);
        bool a2 = targetThread != me && targetThread != fgThread && Native.AttachThreadInput(me, targetThread, true);
        try
        {
            Native.BringWindowToTop(hwnd);
            Native.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (a2) Native.AttachThreadInput(me, targetThread, false);
            if (a1) Native.AttachThreadInput(me, fgThread, false);
        }
        if (WaitForForeground(hwnd)) return true;

        // 3) The classic trick: Windows lets the process that received the last input event change the foreground.
        //    Send a key press nobody listens to (unassigned VK 0xE8) — unlike a bare Alt tap it won't open menus.
        Native.Send(Native.Key(Native.VK_NONE, false), Native.Key(Native.VK_NONE, true));
        Native.SetForegroundWindow(hwnd);
        return WaitForForeground(hwnd);
    }

    private static bool WaitForForeground(IntPtr hwnd)
    {
        var root = Native.GetAncestor(hwnd, Native.GA_ROOTOWNER);
        for (int i = 0; i < 10; i++)
        {
            var fg = Native.GetForegroundWindow();
            if (fg == hwnd || (fg != IntPtr.Zero && Native.GetAncestor(fg, Native.GA_ROOTOWNER) == root)) return true;
            Thread.Sleep(10);
        }
        return false;
    }

    /// <summary>
    /// True if the window belongs to a process running as administrator while we are not.
    /// Windows silently blocks SendInput to such windows (UIPI), so we can't paste into them.
    /// If we can't even read the process token, we assume it's elevated (that's the usual reason).
    /// </summary>
    public static bool IsElevatedAndWeAreNot(IntPtr hwnd)
    {
        if (IsCurrentProcessElevated()) return false;
        Native.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return false;
        var proc = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (proc == IntPtr.Zero) return true;
        try
        {
            if (!Native.OpenProcessToken(proc, Native.TOKEN_QUERY, out var token)) return true;
            try
            {
                return Native.GetTokenInformation(token, Native.TokenElevation, out int elevated, 4, out _) && elevated != 0;
            }
            finally { Native.CloseHandle(token); }
        }
        finally { Native.CloseHandle(proc); }
    }

    private static bool? _selfElevated;
    private static bool IsCurrentProcessElevated()
    {
        if (_selfElevated is { } v) return v;
        using var p = Process.GetCurrentProcess();
        if (!Native.OpenProcessToken(p.Handle, Native.TOKEN_QUERY, out var token)) return (_selfElevated = false).Value;
        try
        {
            _selfElevated = Native.GetTokenInformation(token, Native.TokenElevation, out int e, 4, out _) && e != 0;
            return _selfElevated.Value;
        }
        finally { Native.CloseHandle(token); }
    }

    /// <summary>Process file name without extension (e.g. "outlook") for per-app clipboard tweaks.</summary>
    public static string? ProcessNameOf(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;
        Native.GetWindowThreadProcessId(hwnd, out uint pid);
        var proc = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (proc == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return Native.QueryFullProcessImageName(proc, 0, sb, ref size)
                ? Path.GetFileNameWithoutExtension(sb.ToString())
                : null;
        }
        finally { Native.CloseHandle(proc); }
    }

    /// <summary>True for "no real target" windows such as the desktop or the taskbar.</summary>
    public static bool IsShellWindow(IntPtr hwnd)
    {
        var sb = new StringBuilder(64);
        Native.GetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }
}
