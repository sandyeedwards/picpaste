using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PicPaste.Core.Library;
using PicPaste.Core.Paste;
using PicPaste.Core.Picker;
using PicPaste.Core.Settings;
using PicPaste.Interop;
using PicPaste.Logging;
using PicPaste.Settings;

namespace PicPaste.Paste;

/// <summary>
/// The paste sequence, used by both pickers:
///   1. Start building the clipboard data in the background.
///   2. Wait until the hotkey keys are physically released (so the target app gets Ctrl+V, not Ctrl+Alt+V).
///      The picker stays invisible-but-focused meanwhile, so those key-ups don't reach the target app.
///   3. Hide the picker, save the current clipboard, put the image on the clipboard (marked "not for history").
///   4. Focus the original window (with fallbacks) and check it worked, then send Ctrl+V.
///   5. ~1 s later restore the previous clipboard, but only if nobody changed the clipboard since.
/// If we can't paste (window gone, can't focus, or running as admin), the image stays on the clipboard
/// and one tray balloon says "Image copied - press Ctrl+V".
/// </summary>
public sealed class PasteService
{
    private static readonly TimeSpan RestoreDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan KeyReleaseTimeout = TimeSpan.FromMilliseconds(1500);

    private readonly ClipboardService _clipboard;
    private readonly SettingsService _settings;
    private readonly UsageStore _usage;
    private readonly Action<string> _notify;
    private bool _busy;

    public PasteService(ClipboardService clipboard, SettingsService settings, UsageStore usage, Action<string> notify)
    {
        _clipboard = clipboard;
        _settings = settings;
        _usage = usage;
        _notify = notify;
    }

    /// <summary>
    /// Once ever, right after someone's first real paste: one quiet tray note that names the two ways to use the
    /// wheel. People who already pasted with an earlier version (Recent has more than this one image) never see it.
    /// </summary>
    private void NoteFirstPaste()
    {
        if (_settings.Current.FirstPasteNoted) return;
        _settings.Update(s => s.FirstPasteNoted = true);
        if (_usage.Data.Recent.Count > 1) return;
        _notify($"That's PicPaste. Hold {_settings.Hotkey} and flick to a slice, or tap it and click.");
    }

    /// <param name="hideUi">Hides the picker. Called once the keys are released.</param>
    /// <param name="copyOnly">Shift+Enter / Shift+click: copy, don't paste (and don't restore the old clipboard).</param>
    public async Task PasteAsync(LibraryItem item, PickerContext ctx, Action hideUi, bool copyOnly = false)
    {
        if (_busy) { hideUi(); return; }
        _busy = true;
        try
        {
            var target = ctx.TargetWindow;
            var plan = ClipboardFormatPlan.For(item.Extension, FocusHelper.ProcessNameOf(target));
            var build = Task.Run(() => ClipboardPayloadBuilder.Build(item, plan));

            await WaitForHotkeyReleaseAsync(_settings.Hotkey);
            hideUi();

            List<ClipboardEntry> entries;
            try { entries = await build; }
            catch (Exception ex)
            {
                Log.Error($"Can't read {item.FullPath}", ex);
                _notify($"Couldn't read \"{item.FileName}\"");
                return;
            }
            _usage.RecordUse(item);

            if (copyOnly)
            {
                if (_clipboard.Write(entries, temporary: false) == 0) _notify("The clipboard is busy - try again");
                FocusHelper.Focus(target);
                return;
            }

            bool canPaste = target != IntPtr.Zero && Native.IsWindow(target)
                            && !FocusHelper.IsShellWindow(target)
                            && !FocusHelper.IsElevatedAndWeAreNot(target);

            var snapshot = canPaste && _settings.Current.RestorePreviousClipboard ? _clipboard.Snapshot() : null;
            uint seq = _clipboard.Write(entries, temporary: canPaste);
            if (seq == 0) { _notify("The clipboard is busy - try again"); return; }

            if (!canPaste || !FocusHelper.Focus(target))
            {
                Log.Info(canPaste ? "Could not focus the target window" : "Target window can't receive a paste (gone or admin)");
                _clipboard.Write(entries, temporary: false);   // the person will paste it themselves: allow history
                _notify("Image copied - press Ctrl+V");
                return;
            }

            await Task.Delay(30);   // let the target finish activating
            SendCtrlV();
            Log.Info($"Pasted {item.FileName}");
            NoteFirstPaste();

            if (snapshot is not null)
            {
                // Apps read the clipboard asynchronously after Ctrl+V, so wait before putting the old content back.
                await Task.Delay(RestoreDelay);
                if (ClipboardService.SequenceNumber == seq)
                    _clipboard.Write(snapshot, temporary: true);   // temporary: avoid a duplicate history entry
                else
                    Log.Info("Clipboard changed after paste; not restoring");
            }
        }
        catch (Exception ex)
        {
            Log.Error("Paste failed", ex);
            hideUi();
        }
        finally { _busy = false; }
    }

    /// <summary>
    /// Waits until the hotkey's keys are up. If they're still held after 1.5 s, synthesises the key-ups
    /// (preceded by a harmless unassigned key so a lone Alt/Win release doesn't open a menu or Start).
    /// </summary>
    private static async Task WaitForHotkeyReleaseAsync(HotkeySpec hotkey)
    {
        var keys = KeysOf(hotkey);
        var deadline = DateTime.UtcNow + KeyReleaseTimeout;
        while (keys.Any(Native.IsKeyDown))
        {
            if (DateTime.UtcNow > deadline)
            {
                var stillDown = keys.Where(Native.IsKeyDown).ToList();
                var inputs = new List<Native.INPUT> { Native.Key(Native.VK_NONE, false), Native.Key(Native.VK_NONE, true) };
                inputs.AddRange(stillDown.Select(k => Native.Key(k, true)));
                Native.Send(inputs.ToArray());
                Log.Info("Hotkey keys still held; sent key-up for them");
                await Task.Delay(20);
                return;
            }
            await Task.Delay(10);
        }
    }

    private static List<int> KeysOf(HotkeySpec hk)
    {
        var keys = new List<int> { hk.VirtualKey };
        if (hk.Modifiers.HasFlag(HotkeyModifiers.Ctrl)) keys.Add(Native.VK_CONTROL);
        if (hk.Modifiers.HasFlag(HotkeyModifiers.Alt)) keys.Add(Native.VK_MENU);
        if (hk.Modifiers.HasFlag(HotkeyModifiers.Shift)) keys.Add(Native.VK_SHIFT);
        if (hk.Modifiers.HasFlag(HotkeyModifiers.Win)) { keys.Add(Native.VK_LWIN); keys.Add(Native.VK_RWIN); }
        return keys;
    }

    private static void SendCtrlV()
    {
        // Shift may still be held from Shift+click etc.; release it first so the app sees plain Ctrl+V.
        var inputs = new List<Native.INPUT>();
        if (Native.IsKeyDown(Native.VK_SHIFT)) inputs.Add(Native.Key(Native.VK_SHIFT, true));
        inputs.Add(Native.Key(Native.VK_CONTROL, false));
        inputs.Add(Native.Key(Native.VK_V, false));
        inputs.Add(Native.Key(Native.VK_V, true));
        inputs.Add(Native.Key(Native.VK_CONTROL, true));
        if (Native.Send(inputs.ToArray()) == 0) Log.Warn("SendInput was blocked");
    }
}
