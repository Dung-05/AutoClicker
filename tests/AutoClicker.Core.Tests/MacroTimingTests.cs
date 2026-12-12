using AutoClicker.Core.Automation;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Macros;

namespace AutoClicker.Core.Tests;

public sealed class MacroTimingTests
{
    [Fact]
    public void ComputeStartOffsets_and_timestamps_accumulate_delays_and_click_holds()
    {
        var actions = new[]
        {
            new MacroAction { Type = MacroActionType.MouseMove, Position = new ScreenPoint(10, 20), DelayBefore = TimeSpan.FromMilliseconds(100) },
            new MacroAction { Type = MacroActionType.MouseClick, Button = MouseButton.Left, DelayBefore = TimeSpan.FromMilliseconds(50), Duration = TimeSpan.FromMilliseconds(30) },
            new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(200) },
            new MacroAction { Type = MacroActionType.KeyDown, VirtualKey = 0x41, DelayBefore = TimeSpan.FromMilliseconds(10) }
        };

        var offsets = MacroTiming.ComputeStartOffsets(actions);
        var timestamps = MacroTiming.ComputeActionTimestamps(actions);

        Assert.Equal([TimeSpan.Zero, TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(180), TimeSpan.FromMilliseconds(380)], offsets);
        Assert.Equal([TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(150), TimeSpan.FromMilliseconds(380), TimeSpan.FromMilliseconds(390)], timestamps);
    }

    [Fact]
    public void Reordering_actions_preserves_total_duration_and_produces_no_negative_offsets()
    {
        var original = new MacroDocument
        {
            Name = "reorder",
            Actions =
            [
                new MacroAction { Type = MacroActionType.MouseMove, Position = new ScreenPoint(0, 0), DelayBefore = TimeSpan.FromMilliseconds(25) },
                new MacroAction { Type = MacroActionType.MouseClick, Button = MouseButton.Left, DelayBefore = TimeSpan.FromMilliseconds(50), Duration = TimeSpan.FromMilliseconds(40) },
                new MacroAction { Type = MacroActionType.KeyDown, VirtualKey = 0x42, DelayBefore = TimeSpan.FromMilliseconds(10) }
            ]
        };

        var reordered = new MacroDocument
        {
            Name = original.Name,
            Actions = [original.Actions[2], original.Actions[0], original.Actions[1]]
        };

        Assert.Equal(original.TotalDuration, reordered.TotalDuration);
        Assert.All(MacroTiming.ComputeStartOffsets(reordered.Actions), offset => Assert.True(offset >= TimeSpan.Zero));
        Assert.All(MacroTiming.ComputeActionTimestamps(reordered.Actions), ts => Assert.True(ts >= TimeSpan.Zero));
        Assert.Empty(reordered.Validate());
    }

    [Fact]
    public void ValidateAction_detects_invalid_fields()
    {
        Assert.Contains("NegativeDelay", MacroTiming.ValidateAction(new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(-1) }));
        Assert.Contains("MissingPosition", MacroTiming.ValidateAction(new MacroAction { Type = MacroActionType.MouseMove }));
        Assert.Contains("MissingButton", MacroTiming.ValidateAction(new MacroAction { Type = MacroActionType.MouseClick }));
        Assert.Contains("NegativeDuration", MacroTiming.ValidateAction(new MacroAction { Type = MacroActionType.MouseClick, Button = MouseButton.Left, Duration = TimeSpan.FromMilliseconds(-5) }));
        Assert.Contains("InvalidKey", MacroTiming.ValidateAction(new MacroAction { Type = MacroActionType.KeyUp, VirtualKey = 300 }));
        Assert.Empty(MacroTiming.ValidateAction(new MacroAction { Type = MacroActionType.KeyDown, VirtualKey = 0x41, IsExtendedKey = true, Modifiers = HotkeyModifiers.Control }));
    }

    [Fact]
    public void StoredMacro_ToSummary_preserves_stable_id_and_totals()
    {
        var id = Guid.NewGuid();
        var created = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var updated = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        var doc = new MacroDocument
        {
            Name = "Demo",
            CreatedUtc = created,
            Actions =
            [
                new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(250) }
            ]
        };

        var stored = new StoredMacro(id, doc, updated);
        var summary = stored.ToSummary();

        Assert.Equal(id, summary.Id);
        Assert.Equal("Demo", summary.Name);
        Assert.Equal(created, summary.CreatedUtc);
        Assert.Equal(updated, summary.UpdatedUtc);
        Assert.Equal(1, summary.ActionCount);
        Assert.Equal(TimeSpan.FromMilliseconds(250), summary.TotalDuration);
    }
}
