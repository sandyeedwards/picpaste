namespace PicPaste.Core.Settings;

/// <summary>Modifier flags. Values match the Win32 RegisterHotKey MOD_* constants.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 0x1,
    Ctrl = 0x2,
    Shift = 0x4,
    Win = 0x8,
}

/// <summary>
/// A global hotkey: modifiers plus one Windows virtual-key code.
/// Text form is "Ctrl+Alt+Space" (order of modifiers on output is always Ctrl, Alt, Shift, Win).
/// </summary>
public readonly record struct HotkeySpec(HotkeyModifiers Modifiers, int VirtualKey)
{
    public const int VK_SPACE = 0x20;

    public const int VK_Z = 0x5A;

    /// <summary>
    /// The out-of-the-box hotkey: Ctrl+Alt+Z. Three neighbouring keys under the left hand, pressed at once.
    /// Chosen because common apps don't use it (unlike Ctrl+Shift+Z = Redo, Ctrl+Alt+V = Paste Special,
    /// Ctrl+Shift+V = paste as text); Ctrl+Alt+Space, the first default, is often taken by other tools.
    /// </summary>
    public static HotkeySpec Default { get; } = new(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, VK_Z);

    /// <summary>A usable hotkey needs at least one of Ctrl/Alt/Win (Shift alone would block typing).</summary>
    public bool IsValid =>
        VirtualKey != 0 &&
        (Modifiers & (HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Win)) != 0 &&
        !IsModifierKey(VirtualKey);

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(HotkeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        parts.Add(KeyName(VirtualKey));
        return string.Join("+", parts);
    }

    public static bool TryParse(string? text, out HotkeySpec spec)
    {
        spec = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var mods = HotkeyModifiers.None;
        int vk = 0;
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl": case "control": mods |= HotkeyModifiers.Ctrl; break;
                case "alt": mods |= HotkeyModifiers.Alt; break;
                case "shift": mods |= HotkeyModifiers.Shift; break;
                case "win": case "windows": mods |= HotkeyModifiers.Win; break;
                default:
                    if (vk != 0) return false;          // two non-modifier keys
                    vk = KeyFromName(raw);
                    if (vk == 0) return false;
                    break;
            }
        }
        spec = new HotkeySpec(mods, vk);
        return spec.IsValid;
    }

    public static bool IsModifierKey(int vk) =>
        vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;

    // ---- key name table (only keys that make sense in a hotkey) ----

    private static readonly Dictionary<int, string> Names = BuildNames();
    private static readonly Dictionary<string, int> Codes =
        Names.ToDictionary(kv => kv.Value.ToLowerInvariant(), kv => kv.Key);

    private static Dictionary<int, string> BuildNames()
    {
        var d = new Dictionary<int, string>
        {
            [0x20] = "Space", [0x0D] = "Enter", [0x09] = "Tab", [0x1B] = "Esc", [0x08] = "Backspace",
            [0x2D] = "Insert", [0x2E] = "Delete", [0x24] = "Home", [0x23] = "End",
            [0x21] = "PageUp", [0x22] = "PageDown", [0x25] = "Left", [0x26] = "Up", [0x27] = "Right", [0x28] = "Down",
            [0x13] = "Pause", [0x91] = "ScrollLock", [0x2C] = "PrintScreen",
            [0xC0] = "`", [0xBD] = "-", [0xBB] = "=", [0xDB] = "[", [0xDD] = "]", [0xDC] = "\\",
            [0xBA] = ";", [0xDE] = "'", [0xBC] = ",", [0xBE] = ".", [0xBF] = "/",
        };
        for (int c = 'A'; c <= 'Z'; c++) d[c] = ((char)c).ToString();
        for (int c = '0'; c <= '9'; c++) d[c] = ((char)c).ToString();
        for (int i = 1; i <= 24; i++) d[0x70 + i - 1] = "F" + i;
        for (int i = 0; i <= 9; i++) d[0x60 + i] = "Num" + i;
        return d;
    }

    public static string KeyName(int vk) => Names.TryGetValue(vk, out var n) ? n : $"Key{vk}";

    public static int KeyFromName(string name)
    {
        if (Codes.TryGetValue(name.ToLowerInvariant(), out var vk)) return vk;
        if (name.StartsWith("Key", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(name.AsSpan(3), out var n) && n is > 0 and < 256) return n;
        return 0;
    }
}
