using AutoClicker.Application.Automation;
using AutoClicker.Application.Macros;
using AutoClicker.Application.Tests.Automation;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Macros;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.Application.Tests.Macros;

public sealed class MacroRecorderTests
{
    private const int VkA = 0x41;
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;

    private readonly FakeInputHook _hook = new();
    private readonly FakeAutomationClock _clock = new();

    private MacroRecorder Create(params IRecordingFilter[] filters) =>
        new(_hook, _clock, filters, NullLogger<MacroRecorder>.Instance);

    private static RecordingOptions Mouse(bool movement = true, int moveMs = 1) => new()
    {
        RecordMouse = true,
        RecordMovement = movement,
        MoveInterval = TimeSpan.FromMilliseconds(moveMs),
        MinMoveDistance = 0
    };

    private static RecordingOptions Keyboard() => new() { RecordMouse = false, RecordKeyboard = true, KeyboardAcknowledged = true };

    private RawInputEvent Ev(RawInputKind kind, int x = 0, int y = 0, MouseButton? button = null, int vk = 0, bool injected = false) =>
        new(kind, _clock.Elapsed, new ScreenPoint(x, y), button, vk, false, injected);

    [Fact]
    public void Mouse_click_is_recorded_as_one_click_with_hold_time()
    {
        using var recorder = Create();
        recorder.Start(Mouse(movement: false));
        _hook.Raise(Ev(RawInputKind.MouseDown, 10, 20, MouseButton.Left));
        _clock.Advance(TimeSpan.FromMilliseconds(80));
        _hook.Raise(Ev(RawInputKind.MouseUp, 10, 20, MouseButton.Left));

        var macro = recorder.Stop()!;

        var click = Assert.Single(macro.Actions);
        Assert.Equal(MacroActionType.MouseClick, click.Type);
        Assert.Equal(MouseButton.Left, click.Button);
        Assert.Equal(new ScreenPoint(10, 20), click.Position);
        Assert.Equal(TimeSpan.FromMilliseconds(80), click.Duration);
    }

    [Theory]
    [InlineData(MouseButton.Left)]
    [InlineData(MouseButton.Right)]
    [InlineData(MouseButton.Middle)]
    public void Each_button_is_recorded(MouseButton button)
    {
        using var recorder = Create();
        recorder.Start(Mouse(movement: false));
        _hook.Raise(Ev(RawInputKind.MouseDown, 1, 1, button));
        _hook.Raise(Ev(RawInputKind.MouseUp, 1, 1, button));

        Assert.Equal(button, Assert.Single(recorder.Stop()!.Actions).Button);
    }

    [Fact]
    public void Down_and_up_separated_by_other_events_stay_separate()
    {
        using var recorder = Create();
        recorder.Start(Mouse());
        _hook.Raise(Ev(RawInputKind.MouseDown, 5, 5, MouseButton.Left));
        _clock.Advance(TimeSpan.FromMilliseconds(30));
        _hook.Raise(Ev(RawInputKind.MouseMove, 50, 50));
        _clock.Advance(TimeSpan.FromMilliseconds(30));
        _hook.Raise(Ev(RawInputKind.MouseUp, 50, 50, MouseButton.Left));

        var types = recorder.Stop()!.Actions.Select(a => a.Type).ToArray();

        Assert.Equal([MacroActionType.MouseDown, MacroActionType.MouseMove, MacroActionType.MouseUp], types);
    }

    [Fact]
    public void Movement_is_sampled_by_interval()
    {
        using var recorder = Create();
        recorder.Start(Mouse(moveMs: 20));
        _hook.Raise(Ev(RawInputKind.MouseMove, 1, 1));
        _clock.Advance(TimeSpan.FromMilliseconds(5));
        _hook.Raise(Ev(RawInputKind.MouseMove, 2, 2));
        _clock.Advance(TimeSpan.FromMilliseconds(30));
        _hook.Raise(Ev(RawInputKind.MouseMove, 3, 3));

        var moves = recorder.Stop()!.Actions.Where(a => a.Type == MacroActionType.MouseMove).ToArray();

        Assert.Equal(2, moves.Length);
        Assert.Equal(new ScreenPoint(1, 1), moves[0].Position);
        Assert.Equal(new ScreenPoint(3, 3), moves[1].Position);
    }

    [Fact]
    public void Movement_can_be_switched_off()
    {
        using var recorder = Create();
        recorder.Start(Mouse(movement: false));
        _hook.Raise(Ev(RawInputKind.MouseMove, 1, 1));

        Assert.Empty(recorder.Stop()!.Actions);
    }

    [Fact]
    public void Negative_and_multi_monitor_coordinates_are_preserved()
    {
        using var recorder = Create();
        recorder.Start(Mouse(movement: false));
        _hook.Raise(Ev(RawInputKind.MouseDown, -1500, -200, MouseButton.Left));
        _hook.Raise(Ev(RawInputKind.MouseUp, -1500, -200, MouseButton.Left));

        Assert.Equal(new ScreenPoint(-1500, -200), recorder.Stop()!.Actions[0].Position);
    }

    [Fact]
    public void Keyboard_down_and_up_store_key_codes_only()
    {
        using var recorder = Create();
        recorder.Start(Keyboard());
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: VkA));
        _clock.Advance(TimeSpan.FromMilliseconds(40));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: VkA));

        var actions = recorder.Stop()!.Actions;

        Assert.Equal([MacroActionType.KeyDown, MacroActionType.KeyUp], actions.Select(a => a.Type).ToArray());
        Assert.All(actions, a => Assert.Equal(VkA, a.VirtualKey));
        Assert.Equal(TimeSpan.FromMilliseconds(40), actions[1].DelayBefore);
    }

    [Fact]
    public void Key_auto_repeat_is_recorded_once()
    {
        using var recorder = Create();
        recorder.Start(Keyboard());
        for (var i = 0; i < 5; i++)
        {
            _hook.Raise(Ev(RawInputKind.KeyDown, vk: VkA));
        }

        _hook.Raise(Ev(RawInputKind.KeyUp, vk: VkA));

        Assert.Equal(2, recorder.Stop()!.Actions.Count);
    }

    [Fact]
    public void Modifier_combinations_are_captured()
    {
        using var recorder = Create();
        recorder.Start(Keyboard());
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: VkControl));
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: VkShift));
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: VkA));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: VkA));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: VkShift));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: VkControl));

        var actions = recorder.Stop()!.Actions;

        Assert.Equal(6, actions.Count);
        Assert.Equal(HotkeyModifiers.Control | HotkeyModifiers.Shift, actions[2].Modifiers);
    }

    [Fact]
    public void Order_and_relative_timing_are_preserved()
    {
        using var recorder = Create();
        recorder.Start(Mouse());
        _clock.Advance(TimeSpan.FromMilliseconds(100));
        _hook.Raise(Ev(RawInputKind.MouseMove, 1, 1));
        _clock.Advance(TimeSpan.FromMilliseconds(250));
        _hook.Raise(Ev(RawInputKind.MouseMove, 9, 9));
        _clock.Advance(TimeSpan.FromMilliseconds(70));
        _hook.Raise(Ev(RawInputKind.MouseDown, 9, 9, MouseButton.Right));
        _hook.Raise(Ev(RawInputKind.MouseUp, 9, 9, MouseButton.Right));

        var actions = recorder.Stop()!.Actions;

        Assert.Equal(TimeSpan.Zero, actions[0].DelayBefore);
        Assert.Equal(TimeSpan.FromMilliseconds(250), actions[1].DelayBefore);
        Assert.Equal(TimeSpan.FromMilliseconds(70), actions[2].DelayBefore);
        Assert.Equal(new ScreenPoint(1, 1), actions[0].Position);
    }

    [Fact]
    public void Pause_stops_collecting_and_removes_the_hook()
    {
        using var recorder = Create();
        recorder.Start(Mouse());
        _hook.Raise(Ev(RawInputKind.MouseMove, 1, 1));

        Assert.True(recorder.Pause());
        _hook.Raise(Ev(RawInputKind.MouseMove, 99, 99));
        var macro = recorder.Stop()!;

        Assert.Equal(RecordingState.Idle, recorder.State);
        Assert.Single(macro.Actions);
        Assert.Equal(1, _hook.UninstallCount);
    }

    [Fact]
    public void Resume_continues_without_synthetic_events_or_paused_time()
    {
        using var recorder = Create();
        recorder.Start(Mouse());
        _hook.Raise(Ev(RawInputKind.MouseMove, 1, 1));
        _clock.Advance(TimeSpan.FromMilliseconds(100));
        recorder.Pause();
        _clock.Advance(TimeSpan.FromSeconds(30));

        Assert.True(recorder.Resume());
        Assert.Equal(RecordingState.Recording, recorder.State);
        Assert.Equal(2, _hook.InstallCount);
        _clock.Advance(TimeSpan.FromMilliseconds(50));
        _hook.Raise(Ev(RawInputKind.MouseMove, 7, 7));

        var actions = recorder.Stop()!.Actions;

        Assert.Equal(2, actions.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(150), actions[1].DelayBefore);
    }

    [Fact]
    public void Stop_returns_to_idle_uninstalls_and_keeps_the_recording()
    {
        using var recorder = Create();
        recorder.Start(Mouse());
        _hook.Raise(Ev(RawInputKind.MouseMove, 1, 1));

        var macro = recorder.Stop();

        Assert.NotNull(macro);
        Assert.Same(macro, recorder.LastRecording);
        Assert.Equal(RecordingState.Idle, recorder.State);
        Assert.False(_hook.IsInstalled);
        Assert.Null(recorder.Stop());
    }

    [Fact]
    public void Held_inputs_get_a_release_when_recording_stops()
    {
        using var recorder = Create();
        recorder.Start(new RecordingOptions { RecordMouse = true, RecordKeyboard = true, KeyboardAcknowledged = true, MoveInterval = TimeSpan.FromMilliseconds(1), MinMoveDistance = 0 });
        _hook.Raise(Ev(RawInputKind.MouseDown, 3, 3, MouseButton.Left));
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: VkA));

        var actions = recorder.Stop()!.Actions;

        Assert.Contains(actions, a => a.Type == MacroActionType.MouseUp && a.Button == MouseButton.Left);
        Assert.Contains(actions, a => a.Type == MacroActionType.KeyUp && a.VirtualKey == VkA);
    }

    [Fact]
    public void Hook_is_removed_on_stop_cancel_and_dispose()
    {
        var recorder = Create();
        recorder.Start(Mouse());
        recorder.Cancel();
        Assert.False(_hook.IsInstalled);
        Assert.Null(recorder.LastRecording);

        recorder.Start(Mouse());
        recorder.Dispose();
        Assert.False(_hook.IsInstalled);
        Assert.Equal(2, _hook.UninstallCount);
    }

    [Fact]
    public void Second_start_is_rejected_and_installs_no_duplicate_hook()
    {
        using var recorder = Create();
        recorder.Start(Mouse());

        Assert.Throws<InvalidOperationException>(() => recorder.Start(Mouse()));
        Assert.Equal(1, _hook.InstallCount);
    }

    [Fact]
    public void Failed_install_leaves_the_recorder_idle()
    {
        _hook.FailInstall = () => true;
        using var recorder = Create();

        Assert.Throws<InvalidOperationException>(() => recorder.Start(Mouse()));
        Assert.Equal(RecordingState.Idle, recorder.State);
        _hook.FailInstall = null;
        recorder.Start(Mouse());
        Assert.Equal(RecordingState.Recording, recorder.State);
    }

    [Fact]
    public async Task Events_are_queued_and_processed_off_the_hook_thread()
    {
        using var recorder = Create();
        recorder.Start(Mouse());
        for (var i = 0; i < 50; i++)
        {
            _clock.Advance(TimeSpan.FromMilliseconds(2));
            _hook.Raise(Ev(RawInputKind.MouseMove, i * 10, 0));
        }

        await EngineTestHelper.WaitUntilAsync(() => recorder.ActionCount == 50);

        Assert.Equal(50, recorder.Stop()!.Actions.Count);
    }

    [Fact]
    public void Cancel_discards_everything_and_ignores_later_events()
    {
        using var recorder = Create();
        recorder.Start(Mouse());
        _hook.Raise(Ev(RawInputKind.MouseMove, 1, 1));
        recorder.Cancel();
        _hook.Raise(Ev(RawInputKind.MouseMove, 2, 2));

        Assert.Null(recorder.LastRecording);
        Assert.Equal(RecordingState.Idle, recorder.State);
    }

    // Privacy

    [Fact]
    public void Nothing_is_recorded_or_hooked_until_start()
    {
        using var recorder = Create();
        _hook.Raise(Ev(RawInputKind.MouseDown, 1, 1, MouseButton.Left));
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: VkA));

        Assert.Equal(RecordingState.Idle, recorder.State);
        Assert.Equal(0, _hook.InstallCount);
        Assert.Equal(0, recorder.ActionCount);
        Assert.Null(recorder.LastRecording);
    }

    [Fact]
    public void Keyboard_recording_requires_acknowledgement()
    {
        using var recorder = Create();

        Assert.Throws<InvalidOperationException>(() => recorder.Start(new RecordingOptions { RecordKeyboard = true }));
        Assert.Equal(0, _hook.InstallCount);
    }

    [Fact]
    public void Indicator_state_follows_the_recording_state()
    {
        using var recorder = Create();
        var states = new List<RecordingState>();
        recorder.StateChanged += (_, _) => states.Add(recorder.State);

        recorder.Start(Mouse());
        recorder.Pause();
        recorder.Resume();
        recorder.Stop();

        Assert.Equal([RecordingState.Recording, RecordingState.Paused, RecordingState.Recording, RecordingState.Idle], states);
    }

    [Fact]
    public void Mouse_only_recording_never_hooks_the_keyboard()
    {
        using var recorder = Create();
        recorder.Start(Mouse());

        Assert.True(_hook.LastMouse);
        Assert.False(_hook.LastKeyboard);
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: VkA));
        Assert.Empty(recorder.Stop()!.Actions);
    }

    [Fact]
    public void Injected_events_and_filtered_events_are_not_recorded()
    {
        using var recorder = Create(new DelegateFilter(e => e.VirtualKey == 0x7B));
        recorder.Start(new RecordingOptions { RecordMouse = true, RecordKeyboard = true, KeyboardAcknowledged = true });
        _hook.Raise(Ev(RawInputKind.MouseDown, 1, 1, MouseButton.Left, injected: true));
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: 0x7B));
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: VkA));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: VkA));

        var actions = recorder.Stop()!.Actions;

        Assert.Equal(2, actions.Count);
        Assert.All(actions, a => Assert.Equal(VkA, a.VirtualKey));
    }

    [Fact]
    public void Recorded_data_contains_key_codes_not_text()
    {
        using var recorder = Create();
        recorder.Start(Keyboard());
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: VkA));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: VkA));

        var json = MacroSerializer.Serialize(recorder.Stop()!);

        Assert.DoesNotContain("\"Text\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("VirtualKey", json);
    }

    [Fact]
    public void Hotkey_filter_ignores_the_applications_own_hotkeys()
    {
        var manager = new FakeHotkeyManagerForFilter(HotkeyDefaults.VkF12);
        var filter = new HotkeyRecordingFilter(() => manager);

        Assert.True(filter.ShouldIgnore(new RawInputEvent(RawInputKind.KeyDown, TimeSpan.Zero, VirtualKey: HotkeyDefaults.VkF12)));
        Assert.False(filter.ShouldIgnore(new RawInputEvent(RawInputKind.KeyDown, TimeSpan.Zero, VirtualKey: VkA)));
        Assert.False(filter.ShouldIgnore(new RawInputEvent(RawInputKind.MouseDown, TimeSpan.Zero, VirtualKey: HotkeyDefaults.VkF12)));
    }

    [Fact]
    public void Hotkey_filter_suppresses_entire_chord_and_preserves_ordinary_shortcuts()
    {
        const int vkLCtrl = 0xA2;
        const int vkLAlt = 0xA4;
        const int vkRAlt = 0xA5;
        const int vkLShift = 0xA0;
        const int vkC = 0x43;
        const int vkX = 0x58;

        var entries = new AutoClicker.Application.Hotkeys.HotkeyEntry[]
        {
            new(HotkeyAction.MacroPlaybackStartStop, new(HotkeyModifiers.Control | HotkeyModifiers.Alt, HotkeyDefaults.VkP), true, AutoClicker.Application.Hotkeys.HotkeyStatus.Registered),
            new(HotkeyAction.MacroPlaybackPauseResume, new(HotkeyModifiers.Control | HotkeyModifiers.Alt, HotkeyDefaults.VkSpace), true, AutoClicker.Application.Hotkeys.HotkeyStatus.Registered),
            new(HotkeyAction.MacroRecordingToggle, new(HotkeyModifiers.Control | HotkeyModifiers.Alt, HotkeyDefaults.VkR), true, AutoClicker.Application.Hotkeys.HotkeyStatus.Registered),
            new(HotkeyAction.OverlayShowHide, new(HotkeyModifiers.Control | HotkeyModifiers.Alt, HotkeyDefaults.VkO), false, AutoClicker.Application.Hotkeys.HotkeyStatus.Disabled)
        };
        var manager = new FakeHotkeyManagerForFilter(entries);
        var filter = new HotkeyRecordingFilter(() => manager);
        using var recorder = Create(filter);

        recorder.Start(Keyboard());

        // 1. Registered chord: Ctrl Down -> Alt Down -> P Down -> P Up -> Alt Up -> Ctrl Up (must be 100% suppressed)
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: vkLCtrl));
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: vkLAlt));
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: HotkeyDefaults.VkP));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: HotkeyDefaults.VkP));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: vkLAlt));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: vkLCtrl));

        // 2. Registered chord with reverse modifier release order & right-alt: LCtrl Down -> RAlt Down -> R Down -> LCtrl Up -> RAlt Up -> R Up
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: vkLCtrl));
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: vkRAlt));
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: HotkeyDefaults.VkR));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: vkLCtrl));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: vkRAlt));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: HotkeyDefaults.VkR));

        // 3. Ordinary Ctrl+C (must flush Ctrl Down and record all 4 events in order)
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: vkLCtrl));
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: vkC));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: vkC));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: vkLCtrl));

        // 4. Ordinary Shift+P and plain P (must record all events)
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: vkLShift));
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: HotkeyDefaults.VkP));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: HotkeyDefaults.VkP));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: vkLShift));
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: HotkeyDefaults.VkP));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: HotkeyDefaults.VkP));

        // 5. Unregistered Ctrl+Alt+X (must flush Ctrl+Alt and record all 6 events)
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: vkLCtrl));
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: vkLAlt));
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: vkX));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: vkX));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: vkLAlt));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: vkLCtrl));

        // 6. Disabled hotkey Ctrl+Alt+O (must record all 6 events because entry.IsEnabled is false)
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: vkLCtrl));
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: vkLAlt));
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: HotkeyDefaults.VkO));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: HotkeyDefaults.VkO));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: vkLAlt));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: vkLCtrl));

        var actions = recorder.Stop()!.Actions;

        // Expected: Ctrl+C (4) + Shift+P (4) + P (2) + Ctrl+Alt+X (6) + Ctrl+Alt+O (6) = 22 actions; 0 from suppressed chords
        Assert.Equal(22, actions.Count);
        Assert.Equal([vkLCtrl, vkC, vkC, vkLCtrl], actions.Take(4).Select(a => a.VirtualKey!.Value));
        Assert.Equal([vkLShift, HotkeyDefaults.VkP, HotkeyDefaults.VkP, vkLShift], actions.Skip(4).Take(4).Select(a => a.VirtualKey!.Value));
        Assert.Equal([HotkeyDefaults.VkP, HotkeyDefaults.VkP], actions.Skip(8).Take(2).Select(a => a.VirtualKey!.Value));
        Assert.Equal([vkLCtrl, vkLAlt, vkX, vkX, vkLAlt, vkLCtrl], actions.Skip(10).Take(6).Select(a => a.VirtualKey!.Value));
        Assert.Equal([vkLCtrl, vkLAlt, HotkeyDefaults.VkO, HotkeyDefaults.VkO, vkLAlt, vkLCtrl], actions.Skip(16).Take(6).Select(a => a.VirtualKey!.Value));
    }

    [Fact]
    public void Hotkey_filter_flushes_pending_modifier_before_mouse_click()
    {
        const int vkLCtrl = 0xA2;
        var entries = new AutoClicker.Application.Hotkeys.HotkeyEntry[]
        {
            new(HotkeyAction.MacroPlaybackStartStop, new(HotkeyModifiers.Control | HotkeyModifiers.Alt, HotkeyDefaults.VkP), true, AutoClicker.Application.Hotkeys.HotkeyStatus.Registered)
        };
        var filter = new HotkeyRecordingFilter(() => new FakeHotkeyManagerForFilter(entries));
        using var recorder = Create(filter);

        recorder.Start(new RecordingOptions { RecordMouse = true, RecordMovement = false, RecordKeyboard = true, KeyboardAcknowledged = true });
        _hook.Raise(Ev(RawInputKind.KeyDown, vk: vkLCtrl));
        _hook.Raise(new RawInputEvent(RawInputKind.MouseDown, TimeSpan.FromMilliseconds(20), new ScreenPoint(10, 20), MouseButton.Left));
        _hook.Raise(new RawInputEvent(RawInputKind.MouseUp, TimeSpan.FromMilliseconds(30), new ScreenPoint(10, 20), MouseButton.Left));
        _hook.Raise(Ev(RawInputKind.KeyUp, vk: vkLCtrl));

        var actions = recorder.Stop()!.Actions;
        Assert.Equal(3, actions.Count);
        Assert.Equal(MacroActionType.KeyDown, actions[0].Type);
        Assert.Equal(vkLCtrl, actions[0].VirtualKey);
        Assert.Equal(MacroActionType.MouseClick, actions[1].Type);
        Assert.Equal(MacroActionType.KeyUp, actions[2].Type);
        Assert.Equal(vkLCtrl, actions[2].VirtualKey);
    }
}
