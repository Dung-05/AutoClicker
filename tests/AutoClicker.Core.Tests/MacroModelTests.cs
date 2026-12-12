using AutoClicker.Core.Automation;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Macros;

namespace AutoClicker.Core.Tests;

public sealed class MacroModelTests
{
    private static MacroDocument Sample() => new()
    {
        Name = "sample",
        Actions =
        [
            new MacroAction { Type = MacroActionType.MouseMove, Position = new ScreenPoint(-10, 20), DelayBefore = TimeSpan.FromMilliseconds(15) },
            new MacroAction { Type = MacroActionType.MouseClick, Position = new ScreenPoint(1, 2), Button = MouseButton.Right, Duration = TimeSpan.FromMilliseconds(40) },
            new MacroAction { Type = MacroActionType.KeyDown, VirtualKey = 0x41, Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Shift, IsExtendedKey = true },
            new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromSeconds(1) }
        ]
    };

    [Fact]
    public void Round_trip_preserves_every_field_and_order()
    {
        var restored = MacroSerializer.Deserialize(MacroSerializer.Serialize(Sample()));

        Assert.Equal(MacroDocument.CurrentVersion, restored.Version);
        Assert.Equal("sample", restored.Name);
        Assert.Equal(Sample().Actions, restored.Actions);
    }

    [Fact]
    public void Document_is_versioned_and_unknown_versions_are_rejected()
    {
        var json = MacroSerializer.Serialize(Sample());
        Assert.Contains("\"Version\": 1", json);

        var future = json.Replace("\"Version\": 1", "\"Version\": 99");
        Assert.Throws<MacroFormatException>(() => MacroSerializer.Deserialize(future));
        Assert.Throws<MacroFormatException>(() => MacroSerializer.Deserialize("not json"));
    }

    [Fact]
    public void Validation_reports_each_problem()
    {
        var bad = new MacroDocument
        {
            Actions =
            [
                new MacroAction { Type = MacroActionType.MouseMove },
                new MacroAction { Type = MacroActionType.MouseDown },
                new MacroAction { Type = MacroActionType.KeyDown, VirtualKey = 0 },
                new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(-1) }
            ]
        };

        var codes = bad.Validate().Select(i => i.Code).ToArray();

        Assert.Contains("MissingPosition", codes);
        Assert.Contains("MissingButton", codes);
        Assert.Contains("InvalidKey", codes);
        Assert.Contains("NegativeDelay", codes);
        Assert.Contains("Empty", new MacroDocument().Validate().Select(i => i.Code));
        Assert.Empty(Sample().Validate());
    }

    [Fact]
    public void Total_duration_includes_delays_and_click_holds()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(15 + 40 + 1000), Sample().TotalDuration);
    }
}
