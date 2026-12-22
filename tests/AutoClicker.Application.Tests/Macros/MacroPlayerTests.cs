using AutoClicker.Application.Automation;
using AutoClicker.Application.Macros;
using AutoClicker.Application.Tests.Automation;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Macros;
using Microsoft.Extensions.Logging.Abstractions;
using static AutoClicker.Application.Tests.Macros.MacroTestData;

namespace AutoClicker.Application.Tests.Macros;

public sealed class MacroPlayerTests
{
    private readonly FakeAutomationClock _clock = new();
    private readonly RecordingMouseInput _mouse = new();
    private readonly FakeKeyboardInput _keyboard = new();
    private readonly AutomationSessionGate _gate = new();

    public MacroPlayerTests() => _mouse.Clock = _clock;

    private MacroPlayer Create() => new(_mouse, _keyboard, _clock, _gate, NullLogger<MacroPlayer>.Instance);

    private static MacroPlaybackSettings Settings(MacroPlaybackMode mode = MacroPlaybackMode.Once, int count = 1, double speed = 1, bool step = false) =>
        new() { Mode = mode, Count = count, Speed = speed, StepMode = step };

    [Fact]
    public async Task Actions_run_in_recorded_order_with_mouse_buttons_and_positions()
    {
        var player = Create();
        await player.StartAsync(Doc(Move(5, 5), Click(10, 10, MouseButton.Right), Down(MouseButton.Middle), Up(MouseButton.Middle)), Settings());

        Assert.Equal(AutomationState.Completed, player.State);
        Assert.Equal(
            ["move:5,5", "move:10,10", "down:Right", "up:Right", "move:1,1", "down:Middle", "move:1,1", "up:Middle"],
            _mouse.Events);
    }

    [Fact]
    public async Task Keyboard_down_and_up_are_played_in_order()
    {
        var player = Create();
        await player.StartAsync(Doc(KeyDown(0x11), KeyDown(0x41), KeyUp(0x41), KeyUp(0x11)), Settings());

        Assert.Equal(["kdown:17", "kdown:65", "kup:65", "kup:17"], _keyboard.Events);
        Assert.Equal(0, _keyboard.HeldCount);
    }

    [Fact]
    public async Task Relative_timing_and_click_hold_are_preserved_without_drift()
    {
        var player = Create();
        await player.StartAsync(Doc(Move(1, 1, 100), Click(2, 2, delayMs: 50, holdMs: 30), Move(3, 3, 20)), Settings());

        var times = _mouse.Times;
        Assert.Equal(
            new[] { 100, 150, 180, 200 }.Select(ms => TimeSpan.FromMilliseconds(ms)),
            new[] { times[0], times[1], times[3], times[4] }.Select(t => t));
    }

    [Fact]
    public async Task Speed_divides_delays_and_holds_but_keeps_order()
    {
        var player = Create();
        await player.StartAsync(Doc(Move(1, 1, 200), Click(2, 2, delayMs: 100, holdMs: 40)), Settings(speed: 2));

        var times = _mouse.Times;
        Assert.Equal(TimeSpan.FromMilliseconds(100), times[0]);
        Assert.Equal(TimeSpan.FromMilliseconds(150), times[1]);
        Assert.Equal(TimeSpan.FromMilliseconds(170), times[3]);
        Assert.Equal(["move:1,1", "move:2,2", "down:Left", "up:Left"], _mouse.Events);
    }

    [Fact]
    public async Task Play_once_repeat_n_and_progress()
    {
        var player = Create();
        await player.StartAsync(Doc(Click(1, 1)), Settings());
        Assert.Equal(1, _mouse.Count("down:Left"));

        await player.StartAsync(Doc(Click(1, 1)), Settings(MacroPlaybackMode.Repeat, 4));
        Assert.Equal(5, _mouse.Count("down:Left"));
        Assert.Equal(4, player.Progress.Iteration);
        Assert.Equal(4, player.Progress.TotalIterations);
    }

    [Fact]
    public async Task Infinite_loop_stops_on_request_and_releases_inputs()
    {
        _clock.RealDelay = TimeSpan.FromMilliseconds(1);
        var player = Create();
        var run = player.StartAsync(Doc(Down(MouseButton.Left, 1), Up(MouseButton.Left, 1)), Settings(MacroPlaybackMode.Infinite));

        await EngineTestHelper.WaitUntilAsync(() => player.Progress.Iteration > 3);
        Assert.Null(player.Progress.TotalIterations);
        Assert.True(player.Stop());
        await run.WithTimeout();

        Assert.Equal(AutomationState.Stopped, player.State);
        Assert.Equal(0, _mouse.HeldButtonCount);
        Assert.False(_gate.HasActiveSession);
    }

    [Fact]
    public async Task Pause_freezes_playback_and_resume_continues()
    {
        _clock.RealDelay = TimeSpan.FromMilliseconds(5);
        var player = Create();
        var run = player.StartAsync(Doc([.. Enumerable.Range(0, 60).Select(i => Move(i, i, 10))]), Settings());

        await EngineTestHelper.WaitUntilAsync(() => _mouse.Events.Count > 3);
        Assert.True(player.Pause());
        Assert.Equal(AutomationState.Paused, player.State);
        await Task.Delay(60);
        var frozen = _mouse.Events.Count;
        await Task.Delay(80);
        Assert.Equal(frozen, _mouse.Events.Count);

        Assert.True(player.Resume());
        await run.WithTimeout();
        Assert.Equal(60, _mouse.Events.Count);
        Assert.Equal(AutomationState.Completed, player.State);
    }

    [Fact]
    public async Task Pause_keeps_a_held_button_held_and_stop_releases_it()
    {
        _clock.RealDelay = TimeSpan.FromMilliseconds(5);
        var player = Create();
        var run = player.StartAsync(Doc([Down(MouseButton.Left), .. Enumerable.Range(0, 200).Select(i => Move(i, 0, 10))]), Settings());

        await EngineTestHelper.WaitUntilAsync(() => _mouse.Events.Count > 4);
        player.Pause();
        Assert.Equal(1, _mouse.HeldButtonCount);

        Assert.True(player.Stop());
        await run.WithTimeout();

        Assert.Equal(0, _mouse.HeldButtonCount);
        Assert.Equal(1, _mouse.Count("up:Left"));
        Assert.False(_gate.HasActiveSession);
    }

    [Fact]
    public async Task Step_mode_runs_one_action_per_step()
    {
        var player = Create();
        var run = player.StartAsync(Doc(Move(1, 1), Move(2, 2), Move(3, 3)), Settings(step: true));

        Assert.Equal(AutomationState.Paused, player.State);
        Assert.True(player.IsStepMode);
        await Task.Delay(30);
        Assert.Empty(_mouse.Events);

        for (var expected = 1; expected <= 3; expected++)
        {
            await EngineTestHelper.WaitUntilAsync(() => player.Step());
            await EngineTestHelper.WaitUntilAsync(() => _mouse.Events.Count == expected);
        }

        await run.WithTimeout();
        Assert.Equal(AutomationState.Completed, player.State);
    }

    [Fact]
    public async Task Stopping_from_step_mode_ends_without_input()
    {
        var player = Create();
        var run = player.StartAsync(Doc(Move(1, 1)), Settings(step: true));

        Assert.True(player.Stop());
        await run.WithTimeout();

        Assert.Empty(_mouse.Events);
        Assert.Equal(AutomationState.Stopped, player.State);
    }

    [Fact]
    public async Task Cancellation_token_stops_playback_and_releases_the_gate()
    {
        _clock.RealDelay = TimeSpan.FromMilliseconds(2);
        using var cts = new CancellationTokenSource();
        var player = Create();
        var run = player.StartAsync(Doc(Down(MouseButton.Left), Move(1, 1, 5), Up(MouseButton.Left, 5)), Settings(MacroPlaybackMode.Infinite), cts.Token);

        await EngineTestHelper.WaitUntilAsync(() => _mouse.Events.Count > 3);
        cts.Cancel();
        await run.WithTimeout();

        Assert.Equal(AutomationState.Stopped, player.State);
        Assert.Equal(0, _mouse.HeldButtonCount);
    }

    [Fact]
    public async Task Concurrent_playback_and_other_sessions_are_rejected()
    {
        _clock.RealDelay = TimeSpan.FromMilliseconds(5);
        var player = Create();
        var run = player.StartAsync(Doc(Move(1, 1, 50), Move(2, 2, 50)), Settings(MacroPlaybackMode.Infinite));

        Assert.Throws<InvalidOperationException>(() => { _ = player.StartAsync(Doc(Move(1, 1)), Settings()); });
        Assert.False(_gate.TryAcquire());

        player.Stop();
        await run.WithTimeout();

        Assert.True(_gate.TryAcquire());
        _gate.Release();
    }

    [Fact]
    public void Playback_does_not_start_while_the_gate_is_blocked_or_busy()
    {
        var player = Create();
        using (_gate.BlockNewSessions())
        {
            Assert.Throws<InvalidOperationException>(() => { _ = player.StartAsync(Doc(Move(1, 1)), Settings()); });
        }

        Assert.Empty(_mouse.Events);
    }

    [Fact]
    public async Task Input_failure_is_reported_and_everything_is_cleaned_up()
    {
        _mouse.FailWhen = e => e == "move:9,9";
        var player = Create();
        await player.StartAsync(Doc(Down(MouseButton.Left), Move(9, 9), Up(MouseButton.Left)), Settings());

        Assert.Equal(AutomationState.Error, player.State);
        Assert.NotNull(player.LastError);
        Assert.Equal(0, _mouse.HeldButtonCount);
        Assert.False(_gate.HasActiveSession);

        _mouse.FailWhen = null;
        await player.StartAsync(Doc(Move(1, 1)), Settings());
        Assert.Equal(AutomationState.Completed, player.State);
    }

    [Fact]
    public async Task Duplicate_press_and_unheld_release_are_ignored()
    {
        var player = Create();
        await player.StartAsync(Doc(Down(MouseButton.Left), Down(MouseButton.Left), Up(MouseButton.Left), Up(MouseButton.Left), KeyUp(0x41)), Settings());

        Assert.Equal(1, _mouse.Count("down:Left"));
        Assert.Equal(1, _mouse.Count("up:Left"));
        Assert.DoesNotContain("kup:65", _keyboard.Events);
    }

    [Fact]
    public async Task Macro_ending_with_a_key_held_releases_it()
    {
        var player = Create();
        await player.StartAsync(Doc(KeyDown(0x41)), Settings());

        Assert.Equal(0, _keyboard.HeldCount);
        Assert.Equal(["kdown:65", "kup:65"], _keyboard.Events);
    }

    [Fact]
    public async Task Invalid_macro_or_settings_never_send_input()
    {
        var player = Create();

        Assert.Throws<ArgumentException>(() => { _ = player.StartAsync(Doc(), Settings()); });
        Assert.Throws<ArgumentException>(() => { _ = player.StartAsync(Doc(Move(1, 1)), Settings(speed: 0)); });
        Assert.Throws<ArgumentException>(() => { _ = player.StartAsync(Doc(Move(1, 1)), Settings(MacroPlaybackMode.Repeat, 0)); });
        Assert.Throws<ArgumentException>(() => { _ = player.StartAsync(Doc(new MacroAction { Type = MacroActionType.MouseClick }), Settings()); });
        Assert.Empty(_mouse.Events);
        Assert.False(_gate.HasActiveSession);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Playback_uses_a_snapshot_of_the_macro()
    {
        var actions = new List<MacroAction> { Move(1, 1), Move(2, 2) };
        var doc = new MacroDocument { Name = "x", Actions = actions };
        _clock.RealDelay = TimeSpan.FromMilliseconds(1);
        var player = Create();
        var run = player.StartAsync(doc, Settings());
        actions.Clear();
        await run.WithTimeout();

        Assert.Equal(2, _mouse.Events.Count);
    }

    [Fact]
    public async Task Continuous_play_pause_step_executes_one_action_per_step_and_resumes_continuously()
    {
        var player = Create();
        var doc = Doc(
            Move(1, 1),
            Move(2, 2, delayMs: 500),
            Move(3, 3, delayMs: 10),
            Move(4, 4, delayMs: 10));

        // Start in continuous mode (StepMode = false); DelayBefore on action 2 keeps it in WaitUntilAsync
        _clock.RealDelay = TimeSpan.FromMilliseconds(2);
        _clock.RealDelay = TimeSpan.FromMilliseconds(50);
        var run = player.StartAsync(doc, Settings(step: false));
        await EngineTestHelper.WaitUntilAsync(() => _mouse.Events.Count >= 1);

        Assert.True(player.Pause());
        Assert.Equal(AutomationState.Paused, player.State);

        // Step once during DelayBefore -> executes exactly action 2 (Move 2,2) and remains Paused
        Assert.True(player.Step());
        await EngineTestHelper.WaitUntilAsync(() => _mouse.Events.Count == 2);
        Assert.Equal(AutomationState.Paused, player.State);

        // Rapid second Step while WaitForStepAsync may not yet be armed or only once per signal -> never skips two actions
        await EngineTestHelper.WaitUntilAsync(() => player.Step());
        await EngineTestHelper.WaitUntilAsync(() => _mouse.Events.Count == 3);
        Assert.Equal(AutomationState.Paused, player.State);

        // Resume returns to continuous playback and finishes remaining action 4
        Assert.True(player.Resume());
        await run.WithTimeout();
        Assert.Equal(AutomationState.Completed, player.State);
        Assert.Equal(4, _mouse.Events.Count);
        Assert.False(player.Step());
    }

    [Fact]
    public async Task Step_during_mouse_click_hold_releases_button_and_pauses_before_next_action()
    {
        var player = Create();
        var doc = Doc(
            new MacroAction
            {
                Type = MacroActionType.MouseClick,
                Button = MouseButton.Left,
                Position = new ScreenPoint(10, 10),
                Duration = TimeSpan.FromMilliseconds(500)
            },
            Move(20, 20));

        _clock.RealDelay = TimeSpan.FromMilliseconds(50);
        var run = player.StartAsync(doc, Settings(step: false));
        await EngineTestHelper.WaitUntilAsync(() => _mouse.Count("down:Left") == 1);

        Assert.True(player.Pause());
        Assert.Equal(1, _mouse.HeldButtonCount);

        // Step finishes the held click cleanly (releasing button) and pauses before Move(20,20)
        Assert.True(player.Step());
        await EngineTestHelper.WaitUntilAsync(() => _mouse.Count("up:Left") == 1);
        Assert.Equal(0, _mouse.HeldButtonCount);
        Assert.Equal(AutomationState.Paused, player.State);
        Assert.DoesNotContain("move:20,20", _mouse.Events);

        // Step on last action completes sequence
        await EngineTestHelper.WaitUntilAsync(() => player.Step());
        await run.WithTimeout();
        Assert.Equal(AutomationState.Completed, player.State);
        Assert.Contains("move:20,20", _mouse.Events);
        Assert.False(player.Step());
    }

    [Fact]
    public async Task Rapid_repeated_step_calls_execute_only_one_action_and_stop_releases_held_keys()
    {
        var player = Create();
        var doc = Doc(KeyDown(0x41), Move(5, 5), KeyUp(0x41));
        var run = player.StartAsync(doc, Settings(step: true));

        // First step executes KeyDown(0x41); immediate second step before WaitForStepAsync is armed must return false
        await EngineTestHelper.WaitUntilAsync(() => player.Step());
        var secondImmediate = player.Step();
        Assert.False(secondImmediate);

        await EngineTestHelper.WaitUntilAsync(() => _keyboard.HeldCount == 1);
        Assert.Equal(AutomationState.Paused, player.State);
        Assert.Empty(_mouse.Events);

        // Stop while paused releases held key
        Assert.True(player.Stop());
        await run.WithTimeout();
        Assert.Equal(AutomationState.Stopped, player.State);
        Assert.Equal(0, _keyboard.HeldCount);
    }

    [Fact]
    public async Task KeyDown_followed_by_KeyUp_while_stepping_holds_then_releases_cleanly()
    {
        var player = Create();
        var doc = Doc(KeyDown(0x41), KeyUp(0x41));
        var run = player.StartAsync(doc, Settings(step: true));

        await EngineTestHelper.WaitUntilAsync(() => player.Step());
        await EngineTestHelper.WaitUntilAsync(() => _keyboard.HeldCount == 1);
        Assert.Equal(AutomationState.Paused, player.State);
        Assert.Equal(["kdown:65"], _keyboard.Events);

        await EngineTestHelper.WaitUntilAsync(() => player.Step());
        await run.WithTimeout();
        Assert.Equal(AutomationState.Completed, player.State);
        Assert.Equal(0, _keyboard.HeldCount);
        Assert.Equal(["kdown:65", "kup:65"], _keyboard.Events);
        Assert.False(player.Step());
    }

    [Fact]
    public async Task Pause_during_delay_then_step_next_preserves_action_index_and_does_not_skip()
    {
        var player = Create();
        var doc = Doc(
            Move(1, 1),
            new MacroAction { Type = MacroActionType.MouseMove, Position = new ScreenPoint(2, 2), DelayBefore = TimeSpan.FromSeconds(5) },
            Move(3, 3));

        _clock.RealDelay = TimeSpan.FromMilliseconds(50);
        var run = player.StartAsync(doc, Settings(step: false));
        await EngineTestHelper.WaitUntilAsync(() => _mouse.Events.Count == 1 && player.Progress.ActionIndex == 2);

        Assert.True(player.Pause());
        Assert.Equal(2, player.Progress.ActionIndex);
        Assert.Equal(AutomationState.Paused, player.State);

        // Step executes action 2 (Move 2,2) and pauses at action 3 (Move 3,3)
        Assert.True(player.Step());
        await EngineTestHelper.WaitUntilAsync(() => _mouse.Events.Count == 2 && player.Progress.ActionIndex == 3);
        Assert.Equal(AutomationState.Paused, player.State);
        Assert.Equal(["move:1,1", "move:2,2"], _mouse.Events);

        // Step executes action 3 and completes
        await EngineTestHelper.WaitUntilAsync(() => player.Step());
        await run.WithTimeout();
        Assert.Equal(AutomationState.Completed, player.State);
        Assert.Equal(["move:1,1", "move:2,2", "move:3,3"], _mouse.Events);
    }

    [Fact]
    public async Task Step_racing_with_Resume_completes_without_hanging()
    {
        var player = Create();
        var doc = Doc(Move(1, 1), Move(2, 2), Move(3, 3));
        var run = player.StartAsync(doc, Settings(step: true));

        await EngineTestHelper.WaitUntilAsync(() => player.Step());
        // Immediately race Resume() against WaitForStepAsync() arming for action 2
        Assert.True(player.Resume());

        await run.WithTimeout();
        Assert.Equal(AutomationState.Completed, player.State);
        Assert.Equal(3, _mouse.Events.Count);
    }
}

public sealed class MacroControllerIntegrationTests
{
    private sealed class NoStarter : IDashboardStarter
    {
        public StartResult TryStart() => StartResult.Unavailable;
    }

    private sealed class Rig : IDisposable
    {
        public Rig()
        {
            Mouse = new RecordingMouseInput { Clock = Clock };
            Clock.RealDelay = TimeSpan.FromMilliseconds(5);
            var basic = new AutoClickEngine(Mouse, Clock, NullLogger<AutoClickEngine>.Instance, Gate);
            var sequence = new SequenceEngine(Mouse, Clock, NullLogger<SequenceEngine>.Instance, Gate);
            Keyboard = new FakeKeyboardInput();
            Player = new MacroPlayer(Mouse, Keyboard, Clock, Gate, NullLogger<MacroPlayer>.Instance);
            Recorder = new MacroRecorder(Hook, Clock, [], NullLogger<MacroRecorder>.Instance);
            Controller = new AutomationController(basic, sequence, Gate, new NoStarter(), [], NullLogger<AutomationController>.Instance, null, Player, Recorder);
            Basic = basic;
            Sequence = sequence;
        }

        public FakeAutomationClock Clock { get; } = new();
        public AutomationSessionGate Gate { get; } = new();
        public RecordingMouseInput Mouse { get; }
        public FakeKeyboardInput Keyboard { get; }
        public FakeInputHook Hook { get; } = new();
        public MacroPlayer Player { get; }
        public MacroRecorder Recorder { get; }
        public AutomationController Controller { get; }
        public AutoClickEngine Basic { get; }
        public SequenceEngine Sequence { get; }

        public void Dispose()
        {
            Recorder.Dispose();
            Basic.Dispose();
            Sequence.Dispose();
        }
    }

    private static MacroDocument Long() => Doc([Down(MouseButton.Left), .. Enumerable.Range(0, 400).Select(i => Move(i, 0, 10))]);

    [Fact]
    public async Task Emergency_stop_cancels_playback_and_releases_held_inputs()
    {
        using var rig = new Rig();
        var run = rig.Player.StartAsync(Long(), new MacroPlaybackSettings());
        await EngineTestHelper.WaitUntilAsync(() => rig.Mouse.HeldButtonCount == 1);

        var notice = await rig.Controller.EmergencyStopAsync();
        await run.WithTimeout();

        Assert.Equal(ControlOutcome.EmergencyStopped, notice.Outcome);
        Assert.Equal(0, rig.Mouse.HeldButtonCount);
        Assert.False(rig.Gate.HasActiveSession);
        Assert.Equal(AutomationState.Stopped, rig.Player.State);
    }

    [Fact]
    public async Task Emergency_stop_also_stops_a_paused_playback()
    {
        using var rig = new Rig();
        var run = rig.Player.StartAsync(Long(), new MacroPlaybackSettings());
        await EngineTestHelper.WaitUntilAsync(() => rig.Mouse.HeldButtonCount == 1);
        rig.Player.Pause();

        await rig.Controller.EmergencyStopAsync();
        await run.WithTimeout();

        Assert.Equal(0, rig.Mouse.HeldButtonCount);
    }

    [Fact]
    public async Task Emergency_stop_ends_a_recording_and_keeps_the_data()
    {
        using var rig = new Rig();
        rig.Recorder.Start(new RecordingOptions { RecordMovement = true, MinMoveDistance = 0, MoveInterval = TimeSpan.FromMilliseconds(1) });
        rig.Hook.Raise(new RawInputEvent(RawInputKind.MouseMove, rig.Clock.Elapsed, new ScreenPoint(4, 4)));

        var notice = await rig.Controller.EmergencyStopAsync();

        Assert.Equal(ControlOutcome.EmergencyStopped, notice.Outcome);
        Assert.Equal(RecordingState.Idle, rig.Recorder.State);
        Assert.False(rig.Hook.IsInstalled);
        Assert.NotNull(rig.Recorder.LastRecording);
    }

    [Fact]
    public async Task Start_stop_hotkey_stops_macro_and_is_rejected_while_recording()
    {
        using var rig = new Rig();
        var run = rig.Player.StartAsync(Long(), new MacroPlaybackSettings());
        await EngineTestHelper.WaitUntilAsync(() => rig.Mouse.HeldButtonCount == 1);

        Assert.Equal(ControlOutcome.MacroStopped, rig.Controller.ToggleStartStop());
        await run.WithTimeout();

        rig.Recorder.Start(new RecordingOptions());
        Assert.Equal(ControlOutcome.StartRejectedRecording, rig.Controller.ToggleStartStop());
    }

    [Fact]
    public async Task Pause_resume_hotkey_controls_the_macro()
    {
        using var rig = new Rig();
        var run = rig.Player.StartAsync(Long(), new MacroPlaybackSettings());
        await EngineTestHelper.WaitUntilAsync(() => rig.Mouse.HeldButtonCount == 1);

        Assert.Equal(ControlOutcome.Paused, rig.Controller.TogglePauseResume());
        Assert.Equal(AutomationState.Paused, rig.Player.State);
        Assert.Equal(ControlOutcome.Resumed, rig.Controller.TogglePauseResume());
        rig.Player.Stop();
        await run.WithTimeout();
    }

    [Fact]
    public async Task Playback_cannot_overlap_an_advanced_session()
    {
        using var rig = new Rig();
        Assert.True(rig.Gate.TryAcquire());

        Assert.Throws<InvalidOperationException>(() => { _ = rig.Player.StartAsync(Long(), new MacroPlaybackSettings()); });
        rig.Gate.Release();
        await Task.CompletedTask;
    }

    [Fact]
    public async Task EmergencyStop_after_stepping_with_held_key_stops_playback_and_releases_held_inputs()
    {
        using var rig = new Rig();
        var doc = new MacroDocument
        {
            Name = "StepEmergency",
            Actions =
            [
                new MacroAction { Type = MacroActionType.KeyDown, VirtualKey = 0x41 },
                new MacroAction { Type = MacroActionType.MouseMove, Position = new ScreenPoint(10, 10) }
            ]
        };

        var run = rig.Player.StartAsync(doc, new MacroPlaybackSettings { StepMode = true });
        await EngineTestHelper.WaitUntilAsync(() => rig.Player.Step());
        await EngineTestHelper.WaitUntilAsync(() => rig.Keyboard.HeldCount == 1);
        Assert.Equal(AutomationState.Paused, rig.Player.State);

        var notice = await rig.Controller.EmergencyStopAsync();
        await run.WithTimeout();

        Assert.Equal(ControlOutcome.EmergencyStopped, notice.Outcome);
        Assert.Equal(AutomationState.Stopped, rig.Player.State);
        Assert.Equal(0, rig.Keyboard.HeldCount);
        Assert.Equal(0, rig.Mouse.HeldButtonCount);
        Assert.False(rig.Gate.HasActiveSession);
    }
}
