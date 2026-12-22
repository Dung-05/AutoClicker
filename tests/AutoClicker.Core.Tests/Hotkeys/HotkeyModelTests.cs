using AutoClicker.Core.Hotkeys;

namespace AutoClicker.Core.Tests.Hotkeys;

public sealed class HotkeyModelTests
{
    private const int F5 = 0x74;
    private const int A = 0x41;

    [Fact]
    public void Defaults_AreExpectedForAllActions()
    {
        var emergency = HotkeyDefaults.For(HotkeyAction.EmergencyStop);
        Assert.Equal(new HotkeyBinding(HotkeyModifiers.None, HotkeyDefaults.VkOemPlus), HotkeyDefaults.For(HotkeyAction.StartStop));
        Assert.Equal(new HotkeyBinding(HotkeyModifiers.None, HotkeyDefaults.VkF9), emergency);
        Assert.NotEqual(new HotkeyBinding(HotkeyModifiers.None, HotkeyDefaults.VkF12), emergency);
        Assert.Null(HotkeyDefaults.For(HotkeyAction.PauseResume));
        Assert.Equal(new HotkeyBinding(HotkeyModifiers.Control | HotkeyModifiers.Alt, HotkeyDefaults.VkP), HotkeyDefaults.For(HotkeyAction.MacroPlaybackStartStop));
        Assert.Equal(new HotkeyBinding(HotkeyModifiers.Control | HotkeyModifiers.Alt, HotkeyDefaults.VkSpace), HotkeyDefaults.For(HotkeyAction.MacroPlaybackPauseResume));
        Assert.Equal(new HotkeyBinding(HotkeyModifiers.Control | HotkeyModifiers.Alt, HotkeyDefaults.VkR), HotkeyDefaults.For(HotkeyAction.MacroRecordingToggle));
        Assert.Equal(new HotkeyBinding(HotkeyModifiers.Control | HotkeyModifiers.Alt, HotkeyDefaults.VkO), HotkeyDefaults.For(HotkeyAction.OverlayShowHide));
    }

    [Fact]
    public void EmergencyStop_CannotBeDisabled() => Assert.False(HotkeyDefaults.CanBeDisabled(HotkeyAction.EmergencyStop));

    [Theory]
    [InlineData(HotkeyModifiers.None, F5, HotkeyValidationIssue.None)]
    [InlineData(HotkeyModifiers.Control, A, HotkeyValidationIssue.None)]
    [InlineData(HotkeyModifiers.Alt, A, HotkeyValidationIssue.None)]
    [InlineData(HotkeyModifiers.Shift, F5, HotkeyValidationIssue.None)]
    [InlineData(HotkeyModifiers.Windows, A, HotkeyValidationIssue.None)]
    [InlineData(HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift, F5, HotkeyValidationIssue.None)]
    [InlineData(HotkeyModifiers.None, 0, HotkeyValidationIssue.NoKey)]
    [InlineData(HotkeyModifiers.Control, 0x11, HotkeyValidationIssue.ModifierOnly)]
    [InlineData(HotkeyModifiers.None, 0x20, HotkeyValidationIssue.NeedsModifier)]
    [InlineData(HotkeyModifiers.Alt, 0x73, HotkeyValidationIssue.ReservedByWindows)]
    [InlineData(HotkeyModifiers.None, 0x07, HotkeyValidationIssue.UnsupportedKey)]
    public void Validate_ClassifiesCombinations(HotkeyModifiers modifiers, int key, HotkeyValidationIssue expected) =>
        Assert.Equal(expected, HotkeyKeys.Validate(new HotkeyBinding(modifiers, key)));

    [Fact]
    public void Format_ListsModifiersInStableOrder() =>
        Assert.Equal("Ctrl + Alt + F5", HotkeyKeys.Format(new HotkeyBinding(HotkeyModifiers.Alt | HotkeyModifiers.Control, F5)));

    [Fact]
    public void Format_ShowsEqualsKeyByName() => Assert.Equal("=", HotkeyKeys.Format(HotkeyDefaults.For(HotkeyAction.StartStop)!.Value));

    [Fact]
    public void TypingKeys_ProduceWarning() => Assert.True(HotkeyKeys.HasTypingWarning(new HotkeyBinding(HotkeyModifiers.None, A)));

    [Fact]
    public void Capture_ModifierOnly_IsPreview()
    {
        var result = HotkeyCapture.Process(0x11, HotkeyModifiers.None);
        Assert.Equal(HotkeyCaptureKind.Preview, result.Kind);
        Assert.Contains("Ctrl", result.PreviewText);
    }

    [Fact]
    public void Capture_KeyWithModifiers_IsCaptured()
    {
        var result = HotkeyCapture.Process(F5, HotkeyModifiers.Control | HotkeyModifiers.Shift);
        Assert.Equal(HotkeyCaptureKind.Captured, result.Kind);
        Assert.Equal(new HotkeyBinding(HotkeyModifiers.Control | HotkeyModifiers.Shift, F5), result.Binding);
    }

    [Fact]
    public void Capture_PlainEscape_Cancels() => Assert.Equal(HotkeyCaptureKind.Cancelled, HotkeyCapture.Process(0x1B, HotkeyModifiers.None).Kind);

    [Fact]
    public void Capture_InvalidCombination_IsRejectedWithReason()
    {
        var result = HotkeyCapture.Process(0x73, HotkeyModifiers.Alt);
        Assert.Equal(HotkeyCaptureKind.Rejected, result.Kind);
        Assert.Equal(HotkeyValidationIssue.ReservedByWindows, result.Issue);
    }

    [Fact]
    public void Capture_SpaceWithoutModifier_IsRejected() =>
        Assert.Equal(HotkeyValidationIssue.NeedsModifier, HotkeyCapture.Process(0x20, HotkeyModifiers.None).Issue);
}
