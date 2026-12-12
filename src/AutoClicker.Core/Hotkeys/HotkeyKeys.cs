using System.Globalization;

namespace AutoClicker.Core.Hotkeys;

/// <summary>Names, classification and validation rules for Windows virtual-key codes used by hotkeys.</summary>
public static class HotkeyKeys
{
    private static readonly Dictionary<int, string> Names = BuildNames();

    // Keys that would make normal editing or navigation unusable if they were global without a modifier.
    private static readonly HashSet<int> NeedsModifier =
    [
        0x08, 0x09, 0x0D, 0x1B, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x14, 0x90
    ];

    public static bool IsModifierKey(int virtualKey) =>
        virtualKey is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or >= 0xA0 and <= 0xA5;

    public static HotkeyModifiers ModifierFor(int virtualKey) => virtualKey switch
    {
        0x10 or 0xA0 or 0xA1 => HotkeyModifiers.Shift,
        0x11 or 0xA2 or 0xA3 => HotkeyModifiers.Control,
        0x12 or 0xA4 or 0xA5 => HotkeyModifiers.Alt,
        0x5B or 0x5C => HotkeyModifiers.Windows,
        _ => HotkeyModifiers.None
    };

    public static bool IsSupportedKey(int virtualKey) => Names.ContainsKey(virtualKey);

    /// <summary>True for keys that type text (letters, digits, punctuation): bound without a modifier they stop typing everywhere.</summary>
    public static bool IsTypingKey(int virtualKey) =>
        virtualKey is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or >= 0xBA and <= 0xC0 or >= 0xDB and <= 0xDF
        || virtualKey is >= 0x60 and <= 0x6F;

    public static string Format(HotkeyBinding binding) => Format(binding.Modifiers, binding.VirtualKey);

    public static string Format(HotkeyModifiers modifiers, int? virtualKey)
    {
        var parts = new List<string>(5);
        if (modifiers.HasFlag(HotkeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }

        if (modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        if (modifiers.HasFlag(HotkeyModifiers.Windows))
        {
            parts.Add("Win");
        }

        if (virtualKey is { } key)
        {
            parts.Add(Names.TryGetValue(key, out var name) ? name : string.Create(CultureInfo.InvariantCulture, $"0x{key:X2}"));
        }

        return string.Join(" + ", parts);
    }

    public static HotkeyValidationIssue Validate(HotkeyBinding binding)
    {
        if (binding.VirtualKey <= 0)
        {
            return HotkeyValidationIssue.NoKey;
        }

        if (IsModifierKey(binding.VirtualKey))
        {
            return HotkeyValidationIssue.ModifierOnly;
        }

        const HotkeyModifiers known = HotkeyModifiers.Alt | HotkeyModifiers.Control | HotkeyModifiers.Shift | HotkeyModifiers.Windows;
        if (!IsSupportedKey(binding.VirtualKey) || (binding.Modifiers & ~known) != 0)
        {
            return HotkeyValidationIssue.UnsupportedKey;
        }

        if (binding.Modifiers == HotkeyModifiers.None && NeedsModifier.Contains(binding.VirtualKey))
        {
            return HotkeyValidationIssue.NeedsModifier;
        }

        return IsReservedByWindows(binding) ? HotkeyValidationIssue.ReservedByWindows : HotkeyValidationIssue.None;
    }

    /// <summary>A non-blocking warning: the shortcut is valid but is a plain typing key that stops typing everywhere.</summary>
    public static bool HasTypingWarning(HotkeyBinding binding) =>
        binding.Modifiers == HotkeyModifiers.None && IsTypingKey(binding.VirtualKey);

    // Combinations Windows handles itself and never delivers to RegisterHotKey.
    private static bool IsReservedByWindows(HotkeyBinding binding) => (binding.Modifiers, binding.VirtualKey) switch
    {
        (HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x2E) => true,
        (HotkeyModifiers.Alt, 0x73) => true,
        (HotkeyModifiers.Alt, 0x09) => true,
        (HotkeyModifiers.Alt, 0x1B) => true,
        (HotkeyModifiers.Control, 0x1B) => true,
        (HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x1B) => true,
        (HotkeyModifiers.Windows, 0x4C) => true,
        (HotkeyModifiers.Windows, 0x09) => true,
        _ => false
    };

    private static Dictionary<int, string> BuildNames()
    {
        var names = new Dictionary<int, string>
        {
            [0x08] = "Backspace", [0x09] = "Tab", [0x0D] = "Enter", [0x13] = "Pause", [0x14] = "Caps Lock",
            [0x1B] = "Esc", [0x20] = "Space", [0x21] = "Page Up", [0x22] = "Page Down", [0x23] = "End",
            [0x24] = "Home", [0x25] = "Left", [0x26] = "Up", [0x27] = "Right", [0x28] = "Down",
            [0x2C] = "Print Screen", [0x2D] = "Insert", [0x2E] = "Delete", [0x90] = "Num Lock", [0x91] = "Scroll Lock",
            [0x6A] = "Num *", [0x6B] = "Num +", [0x6C] = "Num Separator", [0x6D] = "Num -", [0x6E] = "Num .", [0x6F] = "Num /",
            [0xBA] = ";", [0xBB] = "=", [0xBC] = ",", [0xBD] = "-", [0xBE] = ".", [0xBF] = "/", [0xC0] = "`",
            [0xDB] = "[", [0xDC] = "\\", [0xDD] = "]", [0xDE] = "'"
        };

        for (var key = 0x30; key <= 0x39; key++)
        {
            names[key] = ((char)key).ToString();
        }

        for (var key = 0x41; key <= 0x5A; key++)
        {
            names[key] = ((char)key).ToString();
        }

        for (var key = 0x60; key <= 0x69; key++)
        {
            names[key] = string.Create(CultureInfo.InvariantCulture, $"Num {key - 0x60}");
        }

        for (var key = 0x70; key <= 0x87; key++)
        {
            names[key] = string.Create(CultureInfo.InvariantCulture, $"F{key - 0x6F}");
        }

        return names;
    }
}

public enum HotkeyValidationIssue
{
    None,
    NoKey,
    ModifierOnly,
    UnsupportedKey,
    NeedsModifier,
    ReservedByWindows
}
