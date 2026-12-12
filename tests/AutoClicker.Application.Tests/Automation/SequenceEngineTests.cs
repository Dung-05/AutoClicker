using AutoClicker.Application.Automation;
using AutoClicker.Core.Automation;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.Application.Tests.Automation;

public sealed class SequenceEngineTests
{
    private static readonly TimeSpan Ms100 = TimeSpan.FromMilliseconds(100);

    private sealed class Fixture : IDisposable
    {
        public Fixture(IAutomationSessionGate? gate = null)
        {
            Mouse = new RecordingMouseInput { Clock = Clock };
            Engine = new SequenceEngine(Mouse, Clock, NullLogger<SequenceEngine>.Instance, gate);
        }

        public RecordingMouseInput Mouse { get; }

        public FakeAutomationClock Clock { get; } = new();

        public SequenceEngine Engine { get; }

        public void Dispose() => Engine.Dispose();
    }

    private static SequenceAction Click(int? x = null, int? y = null, MouseButton button = MouseButton.Left, ClickType type = ClickType.Single,
        int count = 1, int holdMs = 0, int delayMs = 0) =>
        new(SequenceActionType.Click, x is { } px && y is { } py ? new ScreenPoint(px, py) : null, button, type, count,
            TimeSpan.FromMilliseconds(holdMs), TimeSpan.FromMilliseconds(delayMs));

    private static SequenceAction Move(int x, int y, int delayMs = 0) =>
        new(SequenceActionType.Move, new ScreenPoint(x, y), DelayAfter: TimeSpan.FromMilliseconds(delayMs));

    private static SequenceAction Hold(MouseButton button = MouseButton.Left, int holdMs = 0, int delayMs = 0) =>
        new(SequenceActionType.Hold, null, button, HoldDuration: TimeSpan.FromMilliseconds(holdMs), DelayAfter: TimeSpan.FromMilliseconds(delayMs));

    private static SequenceAction Release(MouseButton button = MouseButton.Left, int delayMs = 0) =>
        new(SequenceActionType.Release, null, button, DelayAfter: TimeSpan.FromMilliseconds(delayMs));

    private static SequenceAction Wait(int ms) => new(SequenceActionType.Delay, DelayAfter: TimeSpan.FromMilliseconds(ms));

    private static SequenceRunSettings Run(
        IEnumerable<SequenceAction> actions,
        RepeatMode mode = RepeatMode.Once,
        int repeat = 1,
        TimeSpan? startDelay = null,
        TimeSpan? stopAfter = null,
        int? stopSequences = null) =>
        new(new ClickSequence(actions), mode, repeat, startDelay ?? TimeSpan.Zero, stopAfter, stopSequences);

    [Fact]
    public async Task Actions_RunInConfiguredOrder()
    {
        using var f = new Fixture();

        await f.Engine.StartAsync(Run([Move(1, 1), Click(2, 2), Move(3, 3)])).WithTimeout();

        Assert.Equal(AutomationState.Completed, f.Engine.State);
        Assert.Equal(["move:1,1", "move:2,2", "down:Left", "up:Left", "move:3,3"], f.Mouse.Events);
        Assert.Equal(3, f.Engine.GetProgress().ExecutedActions);
    }

    [Fact]
    public async Task ClickAction_UsesButtonTypeAndCount()
    {
        using var f = new Fixture();

        await f.Engine.StartAsync(Run([Click(10, 20, MouseButton.Right, ClickType.Double, count: 2)])).WithTimeout();

        Assert.Equal(4, f.Mouse.Count("down:Right"));
        Assert.Equal(4, f.Mouse.Count("up:Right"));
        Assert.Equal(1, f.Mouse.Count("move:10,20"));
        Assert.Equal(4, f.Engine.GetProgress().PhysicalClicks);
        Assert.Equal(0, f.Mouse.HeldButtonCount);
    }

    [Fact]
    public async Task ClickAction_WithoutPosition_DoesNotMoveCursor()
    {
        using var f = new Fixture();

        await f.Engine.StartAsync(Run([Click()])).WithTimeout();

        Assert.Equal(["down:Left", "up:Left"], f.Mouse.Events);
    }

    [Fact]
    public async Task HoldUntilRelease_KeepsButtonDownForTheDelayBetween()
    {
        using var f = new Fixture();

        await f.Engine.StartAsync(Run([Hold(MouseButton.Middle, delayMs: 400), Release(MouseButton.Middle)])).WithTimeout();

        Assert.Equal(["down:Middle", "up:Middle"], f.Mouse.Events);
        Assert.Equal(TimeSpan.FromMilliseconds(400), f.Mouse.Times[1] - f.Mouse.Times[0]);
    }

    [Fact]
    public async Task HoldWithDuration_ReleasesItselfAfterTheDuration()
    {
        using var f = new Fixture();

        await f.Engine.StartAsync(Run([Hold(MouseButton.Right, holdMs: 250)])).WithTimeout();

        Assert.Equal(["down:Right", "up:Right"], f.Mouse.Events);
        Assert.Equal(TimeSpan.FromMilliseconds(250), f.Mouse.Times[1] - f.Mouse.Times[0]);
    }

    [Fact]
    public async Task ClickDuration_AppliesToEveryPhysicalClickOfADoubleClick()
    {
        using var f = new Fixture();

        await f.Engine.StartAsync(Run([Click(type: ClickType.Double, holdMs: 80)])).WithTimeout();

        Assert.Equal(["down:Left", "up:Left", "down:Left", "up:Left"], f.Mouse.Events);
        var t = f.Mouse.Times;
        Assert.Equal(TimeSpan.FromMilliseconds(80), t[1] - t[0]);
        Assert.Equal(ClickSequence.PhysicalClickGap, t[2] - t[1]);
        Assert.Equal(TimeSpan.FromMilliseconds(80), t[3] - t[2]);
    }

    [Fact]
    public async Task MultiplePositions_ClickInOrderWithTheirOwnDelay()
    {
        using var f = new Fixture();

        await f.Engine.StartAsync(Run([
            Click(1, 1, delayMs: 200),
            Click(2, 2, MouseButton.Right, delayMs: 500),
            Click(3, 3, delayMs: 0)])).WithTimeout();

        Assert.Equal(
            ["move:1,1", "down:Left", "up:Left", "move:2,2", "down:Right", "up:Right", "move:3,3", "down:Left", "up:Left"],
            f.Mouse.Events);
        var t = f.Mouse.Times;
        Assert.Equal(TimeSpan.FromMilliseconds(200), t[3] - t[2]);
        Assert.Equal(TimeSpan.FromMilliseconds(500), t[6] - t[5]);
    }

    [Fact]
    public async Task DelayAction_WaitsBeforeNextAction()
    {
        using var f = new Fixture();

        await f.Engine.StartAsync(Run([Click(), Wait(300), Click()])).WithTimeout();

        Assert.Equal(TimeSpan.FromMilliseconds(300), f.Mouse.Times[2] - f.Mouse.Times[1]);
    }

    [Fact]
    public async Task RepeatOnce_RunsExactlyOnePass()
    {
        using var f = new Fixture();

        await f.Engine.StartAsync(Run([Click(delayMs: 10)])).WithTimeout();

        var progress = f.Engine.GetProgress();
        Assert.Equal(1, progress.CompletedSequences);
        Assert.Equal(1, f.Mouse.Count("down:Left"));
        Assert.Equal(SequenceEndReason.Finished, progress.EndReason);
    }

    [Fact]
    public async Task RepeatCount_RunsTheRequestedNumberOfPasses()
    {
        using var f = new Fixture();

        await f.Engine.StartAsync(Run([Click(), Click(button: MouseButton.Right, delayMs: 5)], RepeatMode.Count, 4)).WithTimeout();

        var progress = f.Engine.GetProgress();
        Assert.Equal(4, progress.CompletedSequences);
        Assert.Equal(8, progress.ExecutedActions);
        Assert.Equal(4, f.Mouse.Count("down:Left"));
        Assert.Equal(4, f.Mouse.Count("down:Right"));
    }

    [Fact]
    public async Task InfiniteRepeat_RunsUntilStopped()
    {
        using var f = new Fixture();
        f.Clock.RealDelay = TimeSpan.FromMilliseconds(3);

        var session = f.Engine.StartAsync(Run([Click(delayMs: 10)], RepeatMode.Infinite));
        await EngineTestHelper.WaitUntilAsync(() => f.Engine.GetProgress().CompletedSequences >= 5);
        Assert.True(f.Engine.Stop());
        await session.WithTimeout();

        Assert.Equal(AutomationState.Stopped, f.Engine.State);
        Assert.Equal(SequenceEndReason.UserStopped, f.Engine.GetProgress().EndReason);
        Assert.Equal(f.Mouse.Count("down:Left"), f.Mouse.Count("up:Left"));
        Assert.Equal(0, f.Mouse.HeldButtonCount);
    }

    [Fact]
    public async Task StartDelay_SendsNoInputUntilTheCountdownEnds()
    {
        using var f = new Fixture();
        f.Clock.RealDelay = TimeSpan.FromMilliseconds(300);

        var session = f.Engine.StartAsync(Run([Click(5, 5)], startDelay: TimeSpan.FromSeconds(10)));
        await EngineTestHelper.WaitUntilAsync(() => f.Clock.Delays.Count == 1);

        Assert.Equal(AutomationState.Waiting, f.Engine.State);
        Assert.Empty(f.Mouse.Events);

        await session.WithTimeout();
        Assert.Equal(TimeSpan.FromSeconds(10), f.Clock.Delays[0]);
        Assert.Equal(["move:5,5", "down:Left", "up:Left"], f.Mouse.Events);
        Assert.Equal(AutomationState.Completed, f.Engine.State);
    }

    [Fact]
    public async Task StartDelay_ReportsWaitingThenRunning()
    {
        using var f = new Fixture();
        var states = new List<AutomationState>();
        f.Engine.StateChanged += (_, e) => { lock (states) { states.Add(e.Current); } };

        await f.Engine.StartAsync(Run([Click()], startDelay: TimeSpan.FromSeconds(1))).WithTimeout();

        lock (states)
        {
            Assert.Equal([AutomationState.Waiting, AutomationState.Running, AutomationState.Completed], states);
        }
    }

    [Fact]
    public async Task StartDelay_CanBeCancelledWithoutAnyInput()
    {
        using var f = new Fixture();
        f.Clock.RealDelay = TimeSpan.FromSeconds(30);

        var session = f.Engine.StartAsync(Run([Click(5, 5)], startDelay: TimeSpan.FromMinutes(1)));
        await EngineTestHelper.WaitUntilAsync(() => f.Clock.Delays.Count == 1);
        Assert.True(f.Engine.Stop());
        await session.WithTimeout();

        Assert.Equal(AutomationState.Stopped, f.Engine.State);
        Assert.Empty(f.Mouse.Events);
    }

    [Fact]
    public async Task Pause_BlocksTheNextActionUntilResumed()
    {
        using var f = new Fixture();
        f.Clock.RealDelay = TimeSpan.FromMilliseconds(40);

        var session = f.Engine.StartAsync(Run([Click(delayMs: 50), Click(button: MouseButton.Right)]));
        await EngineTestHelper.WaitUntilAsync(() => f.Mouse.Count("down:Left") == 1);
        Assert.True(f.Engine.Pause());
        await Task.Delay(250);
        Assert.Equal(AutomationState.Paused, f.Engine.State);
        Assert.Equal(0, f.Mouse.Count("down:Right"));

        Assert.True(f.Engine.Resume());
        await session.WithTimeout();
        Assert.Equal(1, f.Mouse.Count("down:Right"));
        Assert.Equal(AutomationState.Completed, f.Engine.State);
    }

    [Fact]
    public async Task StopAfterDuration_EndsTheRunAndCountsOnlyCompletedPasses()
    {
        using var f = new Fixture();

        await f.Engine.StartAsync(Run([Click(delayMs: 300)], RepeatMode.Infinite, stopAfter: TimeSpan.FromSeconds(1))).WithTimeout();

        var progress = f.Engine.GetProgress();
        Assert.Equal(AutomationState.Completed, f.Engine.State);
        Assert.Equal(SequenceEndReason.DurationLimit, progress.EndReason);
        Assert.Equal(3, progress.CompletedSequences);
        Assert.Equal(TimeSpan.FromSeconds(1), progress.Elapsed);
        Assert.Equal(f.Mouse.Count("down:Left"), f.Mouse.Count("up:Left"));
    }

    [Fact]
    public async Task StopAfterDuration_WhileHolding_ReleasesTheButton()
    {
        using var f = new Fixture();

        await f.Engine.StartAsync(Run([Hold(delayMs: 5000), Release()], stopAfter: TimeSpan.FromSeconds(1))).WithTimeout();

        Assert.Equal(AutomationState.Completed, f.Engine.State);
        Assert.Equal(["down:Left", "up:Left"], f.Mouse.Events);
        Assert.Equal(0, f.Mouse.HeldButtonCount);
    }

    [Fact]
    public async Task StopAfterSequences_EndsAfterTheConfiguredPassCount()
    {
        using var f = new Fixture();

        await f.Engine.StartAsync(Run([Click(delayMs: 10)], RepeatMode.Infinite, stopSequences: 4)).WithTimeout();

        var progress = f.Engine.GetProgress();
        Assert.Equal(AutomationState.Completed, f.Engine.State);
        Assert.Equal(SequenceEndReason.SequenceLimit, progress.EndReason);
        Assert.Equal(4, progress.CompletedSequences);
        Assert.Equal(4, f.Mouse.Count("down:Left"));
    }

    [Fact]
    public async Task StopAfterSequences_BelowRepeatCount_WinsAsTheEarlierCondition()
    {
        using var f = new Fixture();

        await f.Engine.StartAsync(Run([Click(delayMs: 10)], RepeatMode.Count, 10, stopSequences: 2)).WithTimeout();

        Assert.Equal(2, f.Engine.GetProgress().CompletedSequences);
    }

    [Fact]
    public async Task Stop_BetweenActions_PreventsLaterActions()
    {
        using var f = new Fixture();
        f.Clock.RealDelay = TimeSpan.FromSeconds(30);

        var session = f.Engine.StartAsync(Run([Click(5, 5, delayMs: 100), Click(9, 9)]));
        await EngineTestHelper.WaitUntilAsync(() => f.Mouse.Count("up:Left") == 1);
        f.Engine.Stop();
        await session.WithTimeout();

        Assert.Equal(AutomationState.Stopped, f.Engine.State);
        Assert.DoesNotContain("move:9,9", f.Mouse.Events);
    }

    [Fact]
    public async Task Stop_WhileHolding_ReleasesTheButton()
    {
        using var f = new Fixture();
        f.Clock.RealDelay = TimeSpan.FromSeconds(30);

        var session = f.Engine.StartAsync(Run([Hold(MouseButton.Left, delayMs: 60_000), Release()]));
        await EngineTestHelper.WaitUntilAsync(() => f.Mouse.HeldButtonCount == 1);
        f.Engine.Stop();
        await session.WithTimeout();

        Assert.Equal(0, f.Mouse.HeldButtonCount);
        Assert.Equal(1, f.Mouse.Count("up:Left"));
        Assert.Equal(AutomationState.Stopped, f.Engine.State);
    }

    [Fact]
    public async Task Stop_WhileHoldDurationIsRunning_ReleasesTheButton()
    {
        using var f = new Fixture();
        f.Clock.RealDelay = TimeSpan.FromSeconds(30);

        var session = f.Engine.StartAsync(Run([Click(holdMs: 5000)]));
        await EngineTestHelper.WaitUntilAsync(() => f.Mouse.HeldButtonCount == 1);
        f.Engine.Stop();
        await session.WithTimeout();

        Assert.Equal(0, f.Mouse.HeldButtonCount);
    }

    [Fact]
    public async Task Dispose_WhileHolding_ReleasesTheButton()
    {
        var f = new Fixture();
        f.Clock.RealDelay = TimeSpan.FromSeconds(30);

        var session = f.Engine.StartAsync(Run([Hold(delayMs: 60_000), Release()]));
        await EngineTestHelper.WaitUntilAsync(() => f.Mouse.HeldButtonCount == 1);
        f.Engine.Dispose();
        await session.WithTimeout();

        Assert.Equal(0, f.Mouse.HeldButtonCount);
    }

    [Fact]
    public async Task InputFailure_EndsInErrorAndReleasesHeldButtons()
    {
        using var f = new Fixture();
        f.Mouse.FailWhen = name => name == "move:7,7";

        var session = f.Engine.StartAsync(Run([Hold(), Move(7, 7), Release()]));
        await session.WithTimeout();

        Assert.Equal(AutomationState.Error, f.Engine.State);
        Assert.NotNull(f.Engine.LastError);
        Assert.Equal(SequenceEndReason.Error, f.Engine.GetProgress().EndReason);
        Assert.Equal(0, f.Mouse.HeldButtonCount);
        Assert.Equal(1, f.Mouse.Count("up:Left"));
    }

    [Fact]
    public async Task ButtonDownFailure_DoesNotFaultTheSessionTask()
    {
        using var f = new Fixture();
        f.Mouse.FailWhen = name => name == "down:Left";

        await f.Engine.StartAsync(Run([Click()])).WithTimeout();

        Assert.Equal(AutomationState.Error, f.Engine.State);
    }

    [Fact]
    public async Task StartTwice_IsRejectedWhileActive()
    {
        using var f = new Fixture();
        f.Clock.RealDelay = TimeSpan.FromMilliseconds(20);

        var session = f.Engine.StartAsync(Run([Click(delayMs: 10)], RepeatMode.Infinite));
        await EngineTestHelper.WaitUntilAsync(() => f.Engine.State == AutomationState.Running);

        Assert.Throws<InvalidOperationException>(() => { _ = f.Engine.StartAsync(Run([Click()])); });

        f.Engine.Stop();
        await session.WithTimeout();
    }

    [Fact]
    public async Task SharedGate_PreventsBasicAndAdvancedSessionsFromOverlapping()
    {
        var gate = new AutomationSessionGate();
        using var f = new Fixture(gate);
        var basic = new AutoClickEngine(f.Mouse, f.Clock, NullLogger<AutoClickEngine>.Instance, gate);
        f.Clock.RealDelay = TimeSpan.FromMilliseconds(20);

        var session = f.Engine.StartAsync(Run([Click(delayMs: 10)], RepeatMode.Infinite));
        await EngineTestHelper.WaitUntilAsync(() => f.Engine.State == AutomationState.Running);

        Assert.True(gate.IsBusy);
        Assert.Throws<InvalidOperationException>(() => { _ = basic.StartAsync(EngineTestHelper.Settings()); });

        f.Engine.Stop();
        await session.WithTimeout();
        Assert.False(gate.IsBusy);

        await basic.StartAsync(EngineTestHelper.Settings(count: 1)).WithTimeout();
        Assert.False(gate.IsBusy);
        basic.Dispose();
    }

    [Fact]
    public async Task Snapshot_IsNotAffectedByLaterEditsOfTheSourceList()
    {
        using var f = new Fixture();
        var source = new List<SequenceAction> { Click(1, 1), Click(2, 2) };
        var settings = Run(source);

        source.Clear();
        source.Add(Click(99, 99));

        Assert.Equal(2, settings.Sequence.Actions.Count);
        Assert.Throws<NotSupportedException>(() => ((IList<SequenceAction>)settings.Sequence.Actions).Add(Click()));

        await f.Engine.StartAsync(settings).WithTimeout();
        Assert.Equal(["move:1,1", "down:Left", "up:Left", "move:2,2", "down:Left", "up:Left"], f.Mouse.Events);
    }

    [Fact]
    public void InvalidSettings_AreRejectedBeforeAnyInput()
    {
        using var f = new Fixture();

        Assert.Throws<ArgumentException>(() => { _ = f.Engine.StartAsync(Run([Release()])); });
        Assert.Throws<ArgumentException>(() => { _ = f.Engine.StartAsync(Run([])); });
        Assert.Empty(f.Mouse.Events);
        Assert.Equal(AutomationState.Idle, f.Engine.State);
    }

    [Fact]
    public async Task StartDelay_AlwaysRaisesWaitingBeforeRunningAndCompleted_AcrossRepeatedRuns()
    {
        using var f = new Fixture();
        var states = new List<AutomationState>();
        AutomationState? observedInitialState = null;

        f.Engine.StateChanged += (_, e) =>
        {
            if (e.Current == AutomationState.Waiting)
            {
                observedInitialState = f.Engine.State;
            }

            lock (states)
            {
                states.Add(e.Current);
            }
        };

        for (var i = 0; i < 25; i++)
        {
            states.Clear();
            observedInitialState = null;
            await f.Engine.StartAsync(Run([Click()], startDelay: TimeSpan.FromSeconds(1))).WithTimeout();

            Assert.Equal(AutomationState.Waiting, observedInitialState);
            lock (states)
            {
                Assert.Equal([AutomationState.Waiting, AutomationState.Running, AutomationState.Completed], states);
            }
        }
    }

    [Fact]
    public async Task StateChangedSubscriber_StoppingDuringInitialWaiting_CompletesStoppedWithoutRunning()
    {
        using var f = new Fixture();
        var states = new List<AutomationState>();

        f.Engine.StateChanged += (_, e) =>
        {
            lock (states)
            {
                states.Add(e.Current);
            }

            if (e.Current == AutomationState.Waiting)
            {
                f.Engine.Stop();
            }
        };

        await f.Engine.StartAsync(Run([Click()], startDelay: TimeSpan.FromSeconds(1))).WithTimeout();

        Assert.Empty(f.Mouse.Events);
        lock (states)
        {
            Assert.Equal([AutomationState.Waiting, AutomationState.Stopped], states);
        }

        // Engine can be restarted cleanly after subscriber-initiated Stop
        states.Clear();
        await f.Engine.StartAsync(Run([Click()])).WithTimeout();
        Assert.Equal(["down:Left", "up:Left"], f.Mouse.Events);
    }
}
