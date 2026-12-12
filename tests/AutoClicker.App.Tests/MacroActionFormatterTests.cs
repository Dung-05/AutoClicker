using AutoClicker.App.ViewModels;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Enums;
using AutoClicker.Core.Macros;

namespace AutoClicker.App.Tests;

public sealed class MacroActionFormatterTests
{
    [Fact]
    public void Describe_formats_all_seven_action_types_with_english_resources()
    {
        var loc = new LocalizationService();
        loc.SetLanguage(AppLanguage.English);

        Assert.Equal(
            "Move to (-100, 250)",
            MacroActionFormatter.Describe(new MacroAction { Type = MacroActionType.MouseMove, Position = new ScreenPoint(-100, 250) }, loc));
        Assert.Equal(
            "Left button down at (10, 20)",
            MacroActionFormatter.Describe(new MacroAction { Type = MacroActionType.MouseDown, Button = MouseButton.Left, Position = new ScreenPoint(10, 20) }, loc));
        Assert.Equal(
            "Right button up at (30, 40)",
            MacroActionFormatter.Describe(new MacroAction { Type = MacroActionType.MouseUp, Button = MouseButton.Right, Position = new ScreenPoint(30, 40) }, loc));
        Assert.Equal(
            "Middle click at (50, 60)",
            MacroActionFormatter.Describe(new MacroAction { Type = MacroActionType.MouseClick, Button = MouseButton.Middle, Position = new ScreenPoint(50, 60) }, loc));
        Assert.Equal(
            "Key down (code 65)",
            MacroActionFormatter.Describe(new MacroAction { Type = MacroActionType.KeyDown, VirtualKey = 65 }, loc));
        Assert.Equal(
            "Key up (code 13)",
            MacroActionFormatter.Describe(new MacroAction { Type = MacroActionType.KeyUp, VirtualKey = 13 }, loc));
        Assert.Equal(
            "Wait 250 ms",
            MacroActionFormatter.Describe(new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(250) }, loc));
    }

    [Fact]
    public void Describe_preserves_distinct_null_position_fallbacks_for_recorder_and_timeline()
    {
        var loc = new LocalizationService();
        loc.SetLanguage(AppLanguage.English);

        var clickAtCursor = new MacroAction { Type = MacroActionType.MouseClick, Button = MouseButton.Left, Position = null };

        var recorderText = MacroActionFormatter.Describe(clickAtCursor, loc, "-");
        var timelineText = MacroActionFormatter.Describe(clickAtCursor, loc, loc.GetString("Position.CurrentCursor"));

        Assert.Equal("Left click at -", recorderText);
        Assert.Equal("Left click at Current cursor position", timelineText);
    }

    [Fact]
    public void Describe_respects_vietnamese_localization()
    {
        var loc = new LocalizationService();
        loc.SetLanguage(AppLanguage.Vietnamese);

        var click = new MacroAction { Type = MacroActionType.MouseClick, Button = MouseButton.Left, Position = null };
        var delay = new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(150) };

        Assert.Equal(
            $"Bấm nút {loc.GetString("Mouse.Left")} tại {loc.GetString("Position.CurrentCursor")}",
            MacroActionFormatter.Describe(click, loc, loc.GetString("Position.CurrentCursor")));
        Assert.Equal("Chờ 150 ms", MacroActionFormatter.Describe(delay, loc));
    }

    [Fact]
    public void Describe_handles_null_virtual_key_and_null_button_edge_cases()
    {
        var loc = new LocalizationService();
        loc.SetLanguage(AppLanguage.English);

        Assert.Equal(
            "Key down (code 0)",
            MacroActionFormatter.Describe(new MacroAction { Type = MacroActionType.KeyDown, VirtualKey = null }, loc));
        Assert.Equal(
            " click at -",
            MacroActionFormatter.Describe(new MacroAction { Type = MacroActionType.MouseClick, Button = null, Position = null }, loc, "-"));
    }
}
