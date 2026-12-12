using AutoClicker.Application.Automation;
using AutoClicker.Application.Tests.Automation;
using AutoClicker.Core.Automation;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.Application.Tests.Hotkeys;

public sealed class AutomationControllerTests
{
    private sealed class Starter(AutoClickEngine engine, IAutomationSessionGate gate) : IDashboardStarter
    {
        public bool Invalid { get; set; }

        public int Started { get; private set; }

        public StartResult TryStart()
        {
            if (Invalid)
            {
                return StartResult.InvalidSettings;
            }

            if (gate.IsBusy)
            {
                return StartResult.Unavailable;
            }

            Started++;
            _ = engine.StartAsync(EngineTestHelper.Settings(intervalMilliseconds: 50, count: null));
            return StartResult.Started;
        }
    }

    private sealed class Fixture : IDisposable
    {
        public Fixture(TimeSpan? timeout = null)
        {
            Gate = new AutomationSessionGate();
            Mouse = new RecordingMouseInput { Clock = Clock };
            Clock.RealDelay = TimeSpan.FromMilliseconds(10);
            Basic = new AutoClickEngine(Mouse, Clock, NullLogger<AutoClickEngine>.Instance, Gate);
            Sequence = new SequenceEngine(Mouse, Clock, NullLogger<SequenceEngine>.Instance, Gate);
            Starter = new Starter(Basic, Gate);
            Releaser = new MouseReleaser(Mouse);
            Controller = new AutomationController(Basic, Sequence, Gate, Starter, [Releaser], NullLogger<AutomationController>.Instance, timeout);
        }

        public AutomationSessionGate Gate { get; }

        public RecordingMouseInput Mouse { get; }

        public FakeAutomationClock Clock { get; } = new();

        public AutoClickEngine Basic { get; }

        public SequenceEngine Sequence { get; }

        public Starter Starter { get; }

        public MouseReleaser Releaser { get; }

        public AutomationController Controller { get; }

        public void Dispose()
        {
            Basic.Dispose();
            Sequence.Dispose();
        }

        public Task StartSequence(IEnumerable<SequenceAction> actions, TimeSpan? startDelay = null, RepeatMode mode = RepeatMode.Infinite) =>
            Sequence.StartAsync(new SequenceRunSettings(new ClickSequence(actions), mode, 1, startDelay ?? TimeSpan.Zero, null, null));
    }

    private sealed class MouseReleaser(RecordingMouseInput mouse) : IHeldInputReleaser
    {
        public bool HasHeldInputs => mouse.HeldButtonCount > 0;

        public int Calls { get; private set; }

        public int ReleaseAll()
        {
            Calls++;
            var count = 0;
            while (mouse.HeldButtonCount > 0)
            {
                mouse.ButtonUp(MouseButton.Left);
                count++;
            }

            return count;
        }
    }

    private static SequenceAction Click() => new(SequenceActionType.Click, null, MouseButton.Left, ClickType.Single, 1, TimeSpan.Zero, TimeSpan.FromMilliseconds(20));

    private static SequenceAction Hold() => new(SequenceActionType.Hold, null, MouseButton.Left, HoldDuration: TimeSpan.FromMinutes(1), DelayAfter: TimeSpan.Zero);


    [Fact]
    public async Task StartStop_WhenIdle_StartsDashboard_AndStopsItOnSecondPress()
    {
        using var f = new Fixture();

        Assert.Equal(ControlOutcome.DashboardStarted, f.Controller.ToggleStartStop());
        await EngineTestHelper.WaitUntilAsync(() => f.Basic.State == AutomationState.Running);

        Assert.Equal(ControlOutcome.DashboardStopped, f.Controller.ToggleStartStop());
        await EngineTestHelper.WaitUntilAsync(() => !f.Gate.HasActiveSession);
        Assert.Equal(1, f.Starter.Started);
    }

    [Fact]
    public async Task StartStop_WhenPaused_StopsTheSession()
    {
        using var f = new Fixture();
        f.Controller.ToggleStartStop();
        await EngineTestHelper.WaitUntilAsync(() => f.Basic.State == AutomationState.Running);
        Assert.Equal(ControlOutcome.Paused, f.Controller.TogglePauseResume());

        Assert.Equal(ControlOutcome.DashboardStopped, f.Controller.ToggleStartStop());
        await EngineTestHelper.WaitUntilAsync(() => !f.Gate.HasActiveSession);
    }

    [Fact]
    public async Task StartStop_WhileAdvancedRuns_StopsAdvanced_AndNeverStartsASecondSession()
    {
        using var f = new Fixture();
        var session = f.StartSequence([Click()]);
        await EngineTestHelper.WaitUntilAsync(() => f.Sequence.State == AutomationState.Running);

        Assert.Equal(ControlOutcome.AdvancedStopped, f.Controller.ToggleStartStop());

        await session.WithTimeout();
        Assert.Equal(0, f.Starter.Started);
        Assert.Equal(AutomationState.Idle, f.Basic.State);
    }

    [Fact]
    public async Task StartStop_DuringStartDelay_CancelsTheCountdown_WithoutInput()
    {
        using var f = new Fixture();
        f.Clock.RealDelay = TimeSpan.FromSeconds(30);
        var session = f.StartSequence([Click()], TimeSpan.FromSeconds(60), RepeatMode.Once);
        await EngineTestHelper.WaitUntilAsync(() => f.Sequence.State == AutomationState.Waiting);

        Assert.Equal(ControlOutcome.AdvancedStopped, f.Controller.ToggleStartStop());

        await session.WithTimeout();
        Assert.Empty(f.Mouse.Events);
    }

    [Fact]
    public void StartStop_WithInvalidDashboardSettings_IsRejected()
    {
        using var f = new Fixture();
        f.Starter.Invalid = true;

        Assert.Equal(ControlOutcome.StartRejectedInvalidSettings, f.Controller.ToggleStartStop());
    }

    [Fact]
    public void StartStop_WhenGateIsBusy_IsRejected()
    {
        using var f = new Fixture();
        using var block = f.Gate.BlockNewSessions();

        Assert.Equal(ControlOutcome.StartRejectedBusy, f.Controller.ToggleStartStop());
        Assert.Equal(0, f.Starter.Started);
    }

    [Fact]
    public void PauseResume_WithNothingActive_ReportsNothingActive()
    {
        using var f = new Fixture();

        Assert.Equal(ControlOutcome.NothingActive, f.Controller.TogglePauseResume());
    }

    [Fact]
    public async Task PauseResume_WorksForAdvancedSequences()
    {
        using var f = new Fixture();
        var session = f.StartSequence([Click()]);
        await EngineTestHelper.WaitUntilAsync(() => f.Sequence.State == AutomationState.Running);

        Assert.Equal(ControlOutcome.Paused, f.Controller.TogglePauseResume());
        Assert.Equal(AutomationState.Paused, f.Sequence.State);
        Assert.Equal(ControlOutcome.Resumed, f.Controller.TogglePauseResume());
        Assert.Equal(AutomationState.Running, f.Sequence.State);

        f.Sequence.Stop();
        await session.WithTimeout();
    }

    [Fact]
    public async Task PauseResume_DuringStartDelay_IsUnavailable()
    {
        using var f = new Fixture();
        f.Clock.RealDelay = TimeSpan.FromSeconds(30);
        var session = f.StartSequence([Click()], TimeSpan.FromSeconds(60), RepeatMode.Once);
        await EngineTestHelper.WaitUntilAsync(() => f.Sequence.State == AutomationState.Waiting);

        Assert.Equal(ControlOutcome.PauseUnavailable, f.Controller.TogglePauseResume());

        f.Sequence.Stop();
        await session.WithTimeout();
    }

    [Fact]
    public async Task EmergencyStop_DuringDashboardAutomation_StopsEverything()
    {
        using var f = new Fixture();
        f.Controller.ToggleStartStop();
        await EngineTestHelper.WaitUntilAsync(() => f.Basic.State == AutomationState.Running);

        var notice = await f.Controller.EmergencyStopAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ControlOutcome.EmergencyStopped, notice.Outcome);
        Assert.False(f.Gate.HasActiveSession);
        Assert.Equal(0, f.Mouse.HeldButtonCount);
        Assert.False(f.Gate.IsBlocked);
    }

    [Fact]
    public async Task EmergencyStop_DuringAdvancedSequence_StopsEverything()
    {
        using var f = new Fixture();
        var session = f.StartSequence([Click()]);
        await EngineTestHelper.WaitUntilAsync(() => f.Sequence.State == AutomationState.Running);

        var notice = await f.Controller.EmergencyStopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await session.WithTimeout();

        Assert.Equal(ControlOutcome.EmergencyStopped, notice.Outcome);
        Assert.Equal(1, notice.SessionsStopped);
        Assert.False(f.Gate.HasActiveSession);
    }

    [Fact]
    public async Task EmergencyStop_DuringStartDelay_SendsNoInput()
    {
        using var f = new Fixture();
        f.Clock.RealDelay = TimeSpan.FromSeconds(30);
        var session = f.StartSequence([Click()], TimeSpan.FromSeconds(60), RepeatMode.Once);
        await EngineTestHelper.WaitUntilAsync(() => f.Sequence.State == AutomationState.Waiting);

        var notice = await f.Controller.EmergencyStopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await session.WithTimeout();

        Assert.Equal(ControlOutcome.EmergencyStopped, notice.Outcome);
        Assert.Empty(f.Mouse.Events);
    }

    [Fact]
    public async Task EmergencyStop_WhileAButtonIsHeld_ReleasesIt()
    {
        using var f = new Fixture();
        f.Clock.RealDelay = TimeSpan.FromSeconds(30);
        var session = f.StartSequence([Hold()], mode: RepeatMode.Once);
        await EngineTestHelper.WaitUntilAsync(() => f.Mouse.HeldButtonCount == 1);

        var notice = await f.Controller.EmergencyStopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await session.WithTimeout();

        Assert.Equal(ControlOutcome.EmergencyStopped, notice.Outcome);
        Assert.Equal(0, f.Mouse.HeldButtonCount);
    }

    [Fact]
    public async Task EmergencyStop_WhilePausedWithAHeldButton_ReleasesIt()
    {
        using var f = new Fixture();
        f.Clock.RealDelay = TimeSpan.FromMilliseconds(20);
        var session = f.StartSequence([Hold()], mode: RepeatMode.Once);
        await EngineTestHelper.WaitUntilAsync(() => f.Mouse.HeldButtonCount == 1);
        f.Controller.TogglePauseResume();

        await f.Controller.EmergencyStopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await session.WithTimeout();

        Assert.Equal(0, f.Mouse.HeldButtonCount);
        Assert.False(f.Gate.HasActiveSession);
    }

    [Fact]
    public async Task EmergencyStop_BackstopReleasesInputsEvenWhenNothingIsRunning()
    {
        using var f = new Fixture();
        f.Mouse.ButtonDown(MouseButton.Left);

        var notice = await f.Controller.EmergencyStopAsync();

        Assert.Equal(1, notice.InputsReleased);
        Assert.Equal(0, f.Mouse.HeldButtonCount);
    }

    [Fact]
    public async Task EmergencyStop_BlocksNewSessionsUntilFinished_ThenAllowsThemAgain()
    {
        using var f = new Fixture();
        var gateBlockedDuring = false;
        f.Controller.NoticePublished += (_, _) => gateBlockedDuring = f.Gate.IsBlocked;

        var task = f.Controller.EmergencyStopAsync();
        await task;

        Assert.True(gateBlockedDuring);
        Assert.False(f.Gate.IsBlocked);
        Assert.Equal(ControlOutcome.DashboardStarted, f.Controller.ToggleStartStop());
        f.Basic.Stop();
    }

    [Fact]
    public async Task EmergencyStop_RepeatedCalls_ShareOneOperation()
    {
        using var f = new Fixture();
        f.Clock.RealDelay = TimeSpan.FromSeconds(30);
        var session = f.StartSequence([Hold()], mode: RepeatMode.Once);
        await EngineTestHelper.WaitUntilAsync(() => f.Mouse.HeldButtonCount == 1);

        var first = f.Controller.EmergencyStopAsync();
        var second = f.Controller.EmergencyStopAsync();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));
        await session.WithTimeout();

        Assert.Equal(await first, await second);
        Assert.Equal(1, f.Releaser.Calls);
    }

    [Fact]
    public async Task EmergencyStop_WhenReleaserThrows_ReportsIncomplete_ButStillStops()
    {
        using var f = new Fixture();
        var controller = new AutomationController(f.Basic, f.Sequence, f.Gate, f.Starter, [new ThrowingReleaser()], NullLogger<AutomationController>.Instance);

        var notice = await controller.EmergencyStopAsync();

        Assert.Equal(ControlOutcome.EmergencyStopIncomplete, notice.Outcome);
        Assert.False(f.Gate.IsBlocked);
    }

    [Fact]
    public async Task ConcurrentSessions_AreNeverStarted()
    {
        using var f = new Fixture();
        f.Controller.ToggleStartStop();
        await EngineTestHelper.WaitUntilAsync(() => f.Basic.State == AutomationState.Running);

        Assert.Throws<InvalidOperationException>(() => { _ = f.StartSequence([Click()], mode: RepeatMode.Once); });
        Assert.Equal(ControlOutcome.DashboardStopped, f.Controller.ToggleStartStop());
        await EngineTestHelper.WaitUntilAsync(() => !f.Gate.HasActiveSession);
    }

    [Fact]
    public void Gate_BlocksNewSessionsOnlyWhileTheBlockIsHeld()
    {
        var gate = new AutomationSessionGate();

        var block = gate.BlockNewSessions();
        Assert.True(gate.IsBusy);
        Assert.False(gate.TryAcquire());
        Assert.False(gate.HasActiveSession);

        block.Dispose();
        Assert.False(gate.IsBusy);
        Assert.True(gate.TryAcquire());
    }

    private sealed class ThrowingReleaser : IHeldInputReleaser
    {
        public bool HasHeldInputs => true;

        public int ReleaseAll() => throw new InvalidOperationException("boom");
    }
}
