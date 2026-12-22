namespace AutoClicker.Core.Hotkeys;

/// <summary>Modifier keys of a global hotkey. Values match the Win32 <c>MOD_*</c> flags.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 0x1,
    Control = 0x2,
    Shift = 0x4,
    Windows = 0x8
}

/// <summary>Application-level actions that can be bound to a global hotkey.</summary>
public enum HotkeyAction
{
    StartStop,
    PauseResume,
    EmergencyStop,
    MacroPlaybackStartStop,
    MacroPlaybackPauseResume,
    MacroRecordingToggle,
    OverlayShowHide
}

/// <summary>A hotkey as a set of modifiers plus one Windows virtual-key code.</summary>
public readonly record struct HotkeyBinding(HotkeyModifiers Modifiers, int VirtualKey)
{
    public override string ToString() => HotkeyKeys.Format(this);
}

public static class HotkeyDefaults
{
    public const int VkSpace = 0x20;
    public const int VkO = 0x4F;
    public const int VkP = 0x50;
    public const int VkR = 0x52;
    public const int VkOemPlus = 0xBB;
    public const int VkF9 = 0x78;
    public const int VkF12 = 0x7B;

    public static HotkeyBinding? For(HotkeyAction action) => action switch
    {
        HotkeyAction.StartStop => new HotkeyBinding(HotkeyModifiers.None, VkOemPlus),
        HotkeyAction.EmergencyStop => new HotkeyBinding(HotkeyModifiers.None, VkF9),
        HotkeyAction.MacroPlaybackStartStop => new HotkeyBinding(HotkeyModifiers.Control | HotkeyModifiers.Alt, VkP),
        HotkeyAction.MacroPlaybackPauseResume => new HotkeyBinding(HotkeyModifiers.Control | HotkeyModifiers.Alt, VkSpace),
        HotkeyAction.MacroRecordingToggle => new HotkeyBinding(HotkeyModifiers.Control | HotkeyModifiers.Alt, VkR),
        HotkeyAction.OverlayShowHide => new HotkeyBinding(HotkeyModifiers.Control | HotkeyModifiers.Alt, VkO),
        _ => null
    };

    /// <summary>The emergency stop must always stay bound and enabled, so it can be changed but not cleared or disabled.</summary>
    public static bool CanBeDisabled(HotkeyAction action) => action != HotkeyAction.EmergencyStop;
}
