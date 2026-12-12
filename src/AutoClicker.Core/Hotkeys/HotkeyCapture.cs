namespace AutoClicker.Core.Hotkeys;

public enum HotkeyCaptureKind
{
    /// <summary>Only modifiers are held so far; <see cref="HotkeyCaptureResult.PreviewText"/> shows them.</summary>
    Preview,

    /// <summary>A valid shortcut was captured.</summary>
    Captured,

    /// <summary>The user pressed Esc on its own to abandon the capture.</summary>
    Cancelled,

    /// <summary>A key was pressed but the combination cannot be used.</summary>
    Rejected
}

public sealed record HotkeyCaptureResult(
    HotkeyCaptureKind Kind,
    string PreviewText,
    HotkeyBinding? Binding = null,
    HotkeyValidationIssue Issue = HotkeyValidationIssue.None);

/// <summary>Interprets key presses while the user records a new shortcut. Kept free of UI types so it can be tested.</summary>
public static class HotkeyCapture
{
    /// <param name="virtualKey">The key that was just pressed.</param>
    /// <param name="heldModifiers">Modifier keys held at that moment.</param>
    public static HotkeyCaptureResult Process(int virtualKey, HotkeyModifiers heldModifiers)
    {
        var modifiers = heldModifiers | HotkeyKeys.ModifierFor(virtualKey);
        if (HotkeyKeys.IsModifierKey(virtualKey))
        {
            return new HotkeyCaptureResult(HotkeyCaptureKind.Preview, HotkeyKeys.Format(modifiers, null) + " + …");
        }

        if (virtualKey == 0x1B && modifiers == HotkeyModifiers.None)
        {
            return new HotkeyCaptureResult(HotkeyCaptureKind.Cancelled, string.Empty);
        }

        var binding = new HotkeyBinding(modifiers, virtualKey);
        var issue = HotkeyKeys.Validate(binding);
        return issue == HotkeyValidationIssue.None
            ? new HotkeyCaptureResult(HotkeyCaptureKind.Captured, HotkeyKeys.Format(binding), binding)
            : new HotkeyCaptureResult(HotkeyCaptureKind.Rejected, HotkeyKeys.Format(binding), binding, issue);
    }
}
