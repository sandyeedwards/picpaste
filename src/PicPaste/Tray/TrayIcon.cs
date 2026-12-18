using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using PicPaste.Interop;
using PicPaste.Logging;

namespace PicPaste.Tray;

/// <summary>
/// The system tray icon, implemented directly with Shell_NotifyIcon (no WinForms dependency).
/// Right-click (or left-click) shows a WPF context menu, so it follows the light/dark theme like the rest of the app.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const uint CallbackMessage = 0x8000 + 0x50;   // WM_APP + 0x50
    private readonly MessageWindow _window;
    private readonly uint _taskbarCreated;
    private readonly Window _menuHost;
    private IntPtr _icon;
    private bool _added;

    public TrayIcon(MessageWindow window)
    {
        _window = window;
        _taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
        _window.AddHandler(OnMessage);

        // A tiny invisible window that owns the menu: it must be the foreground window for the menu
        // to close when the person clicks elsewhere.
        _menuHost = new Window
        {
            Width = 1, Height = 1, Left = -100, Top = -100,
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, AllowsTransparency = true,
            Background = System.Windows.Media.Brushes.Transparent, Topmost = true, ShowActivated = true,
        };
    }

    /// <summary>Builds a fresh menu each time it opens (so items like "Edit wheel…" follow the current settings).</summary>
    public Func<ContextMenu>? MenuFactory { get; set; }

    public void Show()
    {
        LoadIcon();
        var data = NewData();
        data.uFlags = Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP | Native.NIF_SHOWTIP;
        data.uCallbackMessage = CallbackMessage;
        data.hIcon = _icon;
        data.szTip = "PicPaste";
        _added = Native.Shell_NotifyIcon(Native.NIM_ADD, ref data);
        data.uVersion = Native.NOTIFYICON_VERSION_4;
        Native.Shell_NotifyIcon(Native.NIM_SETVERSION, ref data);
        if (!_added) Log.Warn("Could not add tray icon");
        else Log.Info("Tray icon added");
    }

    /// <summary>A short notification from the tray icon (no sound).</summary>
    public void Balloon(string text, string title = "PicPaste")
    {
        if (!_added) return;
        var data = NewData();
        data.uFlags = Native.NIF_INFO;
        data.szInfo = text;
        data.szInfoTitle = title;
        data.dwInfoFlags = Native.NIIF_INFO | Native.NIIF_NOSOUND;
        Native.Shell_NotifyIcon(Native.NIM_MODIFY, ref data);
    }

    private Native.NOTIFYICONDATA NewData() => new()
    {
        cbSize = Marshal.SizeOf<Native.NOTIFYICONDATA>(),
        hWnd = _window.Handle,
        uID = 1,
        szTip = "", szInfo = "", szInfoTitle = "",
    };

    private void LoadIcon()
    {
        if (_icon != IntPtr.Zero) Native.DestroyIcon(_icon);
        // Small-icon size for the current DPI, taken from the exe's own icon resource.
        uint dpi = Native.GetDpiForWindow(_window.Handle);
        if (dpi == 0) dpi = 96;
        int size = Native.GetSystemMetricsForDpi(Native.SM_CXSMICON, dpi);
        var icons = new IntPtr[1];
        try { Native.PrivateExtractIcons(AppPaths.ExePath, 0, size, size, icons, null, 1, 0); } catch { }
        _icon = icons[0];

        // Fallback: the icon embedded as a WPF resource, written to a file and loaded from there.
        // (Without an icon handle Windows shows an invisible, blank tray slot.)
        if (_icon == IntPtr.Zero)
        {
            try
            {
                var file = System.IO.Path.Combine(AppPaths.ThumbFolder, "..", "PicPaste.ico");
                using (var res = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/PicPaste.ico")).Stream)
                using (var fs = System.IO.File.Create(file))
                    res.CopyTo(fs);
                _icon = Native.LoadImage(IntPtr.Zero, System.IO.Path.GetFullPath(file), Native.IMAGE_ICON, size, size, Native.LR_LOADFROMFILE);
            }
            catch (Exception ex) { Log.Warn("Tray icon fallback failed: " + ex.Message); }
        }
        if (_icon == IntPtr.Zero) Log.Warn("No tray icon image could be loaded");
    }

    private bool OnMessage(int msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == _taskbarCreated)   // Explorer restarted: add the icon again
        {
            _added = false;
            Show();
            return true;
        }
        if (msg != CallbackMessage) return false;
        int evt = (int)(lParam.ToInt64() & 0xFFFF);   // NOTIFYICON_VERSION_4: event in LOWORD
        // Version 4 sends NIN_SELECT for a left click and WM_CONTEXTMENU for a right click (and keyboard).
        if (evt is Native.WM_CONTEXTMENU or Native.NIN_SELECT or Native.NIN_KEYSELECT)
            ShowMenu();
        return true;
    }

    private void ShowMenu()
    {
        if (MenuFactory is null) return;
        var menu = MenuFactory();
        menu.Placement = PlacementMode.MousePoint;
        menu.PlacementTarget = _menuHost;
        _menuHost.Show();
        _menuHost.Activate();
        menu.Closed += (_, _) => _menuHost.Hide();
        menu.IsOpen = true;
    }

    public void Dispose()
    {
        if (_added)
        {
            var data = NewData();
            Native.Shell_NotifyIcon(Native.NIM_DELETE, ref data);
            _added = false;
        }
        if (_icon != IntPtr.Zero) Native.DestroyIcon(_icon);
        _icon = IntPtr.Zero;
    }
}
