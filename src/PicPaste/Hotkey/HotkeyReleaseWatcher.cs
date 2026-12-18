using System;
using System.Windows.Threading;
using PicPaste.Core.Settings;
using PicPaste.Interop;

namespace PicPaste.Hotkey;

/// <summary>
/// RegisterHotKey only reports presses, so while the wheel is open we poll GetAsyncKeyState every ~15 ms
/// to notice when the hotkey is released. (Polling instead of a low-level keyboard hook, which antivirus
/// tools may flag.) "Released" = the chord is no longer fully held (any of its keys came up).
/// </summary>
public sealed class HotkeyReleaseWatcher
{
    private readonly DispatcherTimer _timer;
    private HotkeySpec _hotkey;

    public HotkeyReleaseWatcher(Dispatcher dispatcher)
    {
        _timer = new DispatcherTimer(DispatcherPriority.Input, dispatcher) { Interval = TimeSpan.FromMilliseconds(15) };
        _timer.Tick += (_, _) =>
        {
            if (IsHeld(_hotkey)) return;
            _timer.Stop();
            Released?.Invoke(DateTime.UtcNow);
        };
    }

    public event Action<DateTime>? Released;

    public void Start(HotkeySpec hotkey)
    {
        _hotkey = hotkey;
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    public static bool IsHeld(HotkeySpec hk)
    {
        if (!Native.IsKeyDown(hk.VirtualKey)) return false;
        if (hk.Modifiers.HasFlag(HotkeyModifiers.Ctrl) && !Native.IsKeyDown(Native.VK_CONTROL)) return false;
        if (hk.Modifiers.HasFlag(HotkeyModifiers.Alt) && !Native.IsKeyDown(Native.VK_MENU)) return false;
        if (hk.Modifiers.HasFlag(HotkeyModifiers.Shift) && !Native.IsKeyDown(Native.VK_SHIFT)) return false;
        if (hk.Modifiers.HasFlag(HotkeyModifiers.Win) && !Native.IsKeyDown(Native.VK_LWIN) && !Native.IsKeyDown(Native.VK_RWIN)) return false;
        return true;
    }
}
