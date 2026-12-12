using AutoClicker.Application.Macros;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Macros;

namespace AutoClicker.Application.Tests.Macros;

public sealed class MacroTimelineEditorTests
{
    private static MacroAction Move(int x, int y, int delayMs) => new()
    {
        Type = MacroActionType.MouseMove,
        Position = new ScreenPoint(x, y),
        DelayBefore = TimeSpan.FromMilliseconds(delayMs)
    };

    private static MacroAction Key(int vk, bool extended, HotkeyModifiers mods, int delayMs) => new()
    {
        Type = MacroActionType.KeyDown,
        VirtualKey = vk,
        IsExtendedKey = extended,
        Modifiers = mods,
        DelayBefore = TimeSpan.FromMilliseconds(delayMs)
    };

    private static MacroAction Click(MouseButton button, int x, int y, int delayMs, int durationMs) => new()
    {
        Type = MacroActionType.MouseClick,
        Button = button,
        Position = new ScreenPoint(x, y),
        DelayBefore = TimeSpan.FromMilliseconds(delayMs),
        Duration = TimeSpan.FromMilliseconds(durationMs)
    };

    [Fact]
    public void Undo_and_redo_restore_all_action_properties_and_clear_redo_on_new_edit()
    {
        var editor = new MacroTimelineEditor();
        var originalKey = Key(0x26, extended: true, HotkeyModifiers.Control | HotkeyModifiers.Shift, delayMs: 45);
        var originalClick = Click(MouseButton.Right, -120, 340, delayMs: 80, durationMs: 25);

        editor.LoadNew(new MacroDocument { Name = "Test", Actions = [originalKey, originalClick] }, dirty: false);

        // Edit action 0: change key, extended flag, modifiers, delay
        var editedKey = Key(0x41, extended: false, HotkeyModifiers.Alt, delayMs: 120);
        editor.UpdateAction(0, editedKey);

        // Edit action 1: change button, coordinates, delay, duration
        var editedClick = Click(MouseButton.Middle, 500, 600, delayMs: 10, durationMs: 90);
        editor.UpdateAction(1, editedClick);

        Assert.True(editor.CanUndo);
        Assert.False(editor.CanRedo);
        Assert.Equal(editedClick, editor.Actions[1]);

        Assert.True(editor.Undo());
        Assert.Equal(originalClick, editor.Actions[1]);
        Assert.Equal(editedKey, editor.Actions[0]);
        Assert.True(editor.CanRedo);

        Assert.True(editor.Undo());
        Assert.Equal(originalKey, editor.Actions[0]);
        Assert.True(editor.Actions[0].IsExtendedKey);
        Assert.Equal(HotkeyModifiers.Control | HotkeyModifiers.Shift, editor.Actions[0].Modifiers);
        Assert.Equal(TimeSpan.FromMilliseconds(45), editor.Actions[0].DelayBefore);

        // Redo once, then perform a new edit -> redo stack must be cleared.
        Assert.True(editor.Redo());
        Assert.Equal(editedKey, editor.Actions[0]);
        Assert.True(editor.CanRedo);

        editor.AddAction(Move(10, 20, 30));
        Assert.False(editor.CanRedo);
    }

    [Fact]
    public void Add_duplicate_move_and_delete_preserve_relative_timing_and_undo_cleanly()
    {
        var editor = new MacroTimelineEditor();
        var a0 = Move(10, 20, 100);
        var a1 = Click(MouseButton.Left, 30, 40, 50, 20);
        editor.LoadNew(new MacroDocument { Name = "Seq", Actions = [a0, a1] }, dirty: false);

        var dupIndex = editor.DuplicateAction(0);
        Assert.Equal(1, dupIndex);
        Assert.Equal(3, editor.Actions.Count);
        Assert.Equal(a0, editor.Actions[1]);

        editor.MoveAction(2, 0);
        Assert.Equal(a1, editor.Actions[0]);
        Assert.Equal(a0, editor.Actions[1]);
        Assert.Equal(a0, editor.Actions[2]);
        Assert.All(editor.Actions, a => Assert.True(a.DelayBefore >= TimeSpan.Zero));

        editor.DeleteAction(1);
        Assert.Equal(2, editor.Actions.Count);

        Assert.True(editor.Undo()); // undo delete
        Assert.Equal(3, editor.Actions.Count);
        Assert.True(editor.Undo()); // undo move
        Assert.Equal(a0, editor.Actions[0]);
        Assert.Equal(a1, editor.Actions[2]);
    }

    [Fact]
    public void Snapshot_from_ToDocument_is_isolated_from_subsequent_edits()
    {
        var editor = new MacroTimelineEditor();
        editor.LoadNew(new MacroDocument { Name = "Snap", Actions = [Move(1, 2, 10)] }, dirty: false);

        var snapshot = editor.ToDocument();
        editor.AddAction(Move(3, 4, 20));
        editor.SetName("Changed");

        Assert.Single(snapshot.Actions);
        Assert.Equal("Snap", snapshot.Name);
        Assert.Equal(2, editor.Actions.Count);
    }
}
