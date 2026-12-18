using System;
using PicPaste.Core.Settings;
using PicPaste.Interop;
using PicPaste.Logging;

namespace PicPaste.Hotkey;

/// <summary>
/// Registers the global hotkey with RegisterHotKey (no keyboard hooks). Raises <see cref="Pressed"/> with the
/// window that was in front at that moment, captured BEFORE any of our UI appears.
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private const int HotkeyId = 0x5050;   // "PP"
    private readonly MessageWindow _window;
    private bool _registered;

    public HotkeyManager(MessageWindow window)
    {
        _window = window;
        _window.AddHandler((msg, wParam, _) =>
        {
            if (msg != Native.WM_HOTKEY || wParam.ToInt32() != HotkeyId) return false;
            var foreground = Native.GetForegroundWindow();   // first thing: remember where to paste
            Pressed?.Invoke(foreground, DateTime.UtcNow);
            return true;
        });
    }

    /// <summary>(foreground window before our UI, time pressed)</summary>
    public event Action<IntPtr, DateTime>? Pressed;

    public HotkeySpec? Current { get; private set; }

    /// <summary>Registers the hotkey, replacing the previous one. Returns false if another app already uses it.</summary>
    public bool Register(HotkeySpec hotkey)
    {
        Unregister();
        uint mods = (uint)hotkey.Modifiers | Native.MOD_NOREPEAT;
        _registered = Native.RegisterHotKey(_window.Handle, HotkeyId, mods, (uint)hotkey.VirtualKey);
        if (_registered)
        {
            Current = hotkey;
            Log.Info($"Hotkey registered: {hotkey}");
        }
        else
        {
            Log.Warn($"Hotkey {hotkey} is already used by another app (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
        }
        return _registered;
    }

    /// <summary>Temporarily releases the hotkey (e.g. while the person types a new one in Settings).</summary>
    public void Unregister()
    {
        if (!_registered) return;
        Native.UnregisterHotKey(_window.Handle, HotkeyId);
        _registered = false;
    }

    public bool IsRegistered => _registered;

    public void Dispose() => Unregister();
}
