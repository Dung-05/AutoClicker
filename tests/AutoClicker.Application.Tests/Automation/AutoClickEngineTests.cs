using AutoClicker.Application.Automation;
using AutoClicker.Core.Automation;
using static AutoClicker.Application.Tests.Automation.EngineTestHelper;

namespace AutoClicker.Application.Tests.Automation;

public sealed class AutoClickEngineTests
{
    private readonly RecordingMouseInput _mouse = new();
    private readonly FakeAutomationClock _clock = new();

    [Theory]
    [InlineData(MouseButton.Left)]
    [InlineData(MouseButton.Right)]
    [InlineData(MouseButton.Middle)]
    public async Task SingleClick_UsesTheSelectedButton(MouseButton button)
    {
        using var engine = CreateEngine(_mouse, _clock);

        await engine.StartAsync(Settings(button)).WithTimeout();

        Assert.Equal([$"down:{button}", $"up:{button}"], _mouse.Events);
        Assert.Equal(AutomationState.Completed, engine.State);
    }

    [Fact]
    public async Task DoubleClick_GeneratesTwoCompleteDownUpCycles()
    {
        using var engine = CreateEngine(_mouse, _clock);

        await engine.StartAsync(Settings(clickType: ClickType.Double)).WithTimeout();

        Assert.Equal(["down:Left", "up:Left", "down:Left", "up:Left"], _mouse.Events);
        Assert.Equal(new ClickStatistics(1, 2, engine.GetStatistics().Elapsed), engine.GetStatistics());
    }

    [Theory]
    [InlineData(ClickType.Single, 7, 7)]
    [InlineData(ClickType.Double, 5, 10)]
    public async Task FiniteCount_ClicksExactlyTheRequestedCycles(ClickType type, int cycles, int physicalClicks)
    {
        using var engine = CreateEngine(_mouse, _clock);

        await engine.StartAsync(Settings(clickType: type, count: cycles)).WithTimeout();

        Assert.Equal(physicalClicks, _mouse.Count("down:Left"));
        Assert.Equal(physicalClicks, _mouse.Count("up:Left"));
        var statistics = engine.GetStatistics();
        Assert.Equal(cycles, statistics.CompletedCycles);
        Assert.Equal(physicalClicks, statistics.PhysicalClicks);
        Assert.Equal(0, _mouse.HeldButtonCount);
    }

    [Fact]
    public async Task Interval_IsAppliedBetweenCyclesButNotBeforeTheFirstOrAfterTheLast()
    {
        using var engine = CreateEngine(_mouse, _clock);

        await engine.StartAsync(Settings(intervalMilliseconds: 250, count: 4)).WithTimeout();

        Assert.Equal(3, _clock.Delays.Count);
        Assert.All(_clock.Delays, delay => Assert.Equal(TimeSpan.FromMilliseconds(250), delay));
        Assert.Equal(TimeSpan.FromMilliseconds(750), _clock.Elapsed);
    }

    [Fact]
    public async Task FixedPosition_MovesToThePointBeforeEveryCycle()
    {
        using var engine = CreateEngine(_mouse, _clock);

        await engine.StartAsync(Settings(count: 2, mode: ClickPositionMode.Fixed, fixedPosition: new ScreenPoint(120, -40))).WithTimeout();

        Assert.Equal(
            ["move:120,-40", "down:Left", "up:Left", "move:120,-40", "down:Left", "up:Left"],
            _mouse.Events);
    }

    [Fact]
    public async Task CurrentCursor_WhenFollowing_NeverMovesTheCursor()
    {
        using var engine = CreateEngine(_mouse, _clock);

        await engine.StartAsync(Settings(count: 3, follow: true)).WithTimeout();

        Assert.DoesNotContain(_mouse.Events, name => name.StartsWith("move:", StringComparison.Ordinal));
        Assert.Equal(3, _mouse.Count("down:Left"));
    }

    [Fact]
    public async Task CurrentCursor_WhenNotFollowing_ClicksAtThePositionCapturedAtStart()
    {
        _mouse.Cursor = new ScreenPoint(15, 25);
        using var engine = CreateEngine(_mouse, _clock);

        await engine.StartAsync(Settings(count: 2, follow: false)).WithTimeout();

        Assert.Equal(2, _mouse.Count("move:15,25"));
    }

    [Fact]
    public async Task InfiniteClicking_StopsSafelyWithoutHeldButtons()
    {
        _clock.RealDelay = TimeSpan.FromMilliseconds(1);
        using var engine = CreateEngine(_mouse, _clock);

        var session = engine.StartAsync(Settings(count: null, clickType: ClickType.Double));
        await WaitUntilAsync(() => engine.GetStatistics().CompletedCycles >= 5);

        Assert.True(engine.Stop());
        await session.WithTimeout();

        Assert.Equal(AutomationState.Stopped, engine.State);
        Assert.Equal(0, _mouse.HeldButtonCount);
        var clicks = _mouse.Events.Count;
        await Task.Delay(50);
        Assert.Equal(clicks, _mouse.Events.Count);
    }

    [Fact]
    public async Task Pause_StopsClickingUntilResume()
    {
        _clock.RealDelay = TimeSpan.FromMilliseconds(1);
        using var engine = CreateEngine(_mouse, _clock);

        var session = engine.StartAsync(Settings(count: null));
        await WaitUntilAsync(() => engine.GetStatistics().CompletedCycles >= 3);

        Assert.True(engine.Pause());
        Assert.Equal(AutomationState.Paused, engine.State);
        var pausedClicks = engine.GetStatistics().CompletedCycles;
        await Task.Delay(150);
        Assert.Equal(pausedClicks, engine.GetStatistics().CompletedCycles);
        Assert.False(engine.Pause());

        Assert.True(engine.Resume());
        Assert.Equal(AutomationState.Running, engine.State);
        await WaitUntilAsync(() => engine.GetStatistics().CompletedCycles > pausedClicks);

        engine.Stop();
        await session.WithTimeout();
        Assert.Equal(0, _mouse.HeldButtonCount);
    }

    [Fact]
    public async Task FiniteRun_AcrossPauseAndResume_StillClicksTheExactCount()
    {
        _clock.RealDelay = TimeSpan.FromMilliseconds(1);
        using var engine = CreateEngine(_mouse, _clock);

        var session = engine.StartAsync(Settings(count: 60));
        await WaitUntilAsync(() => engine.GetStatistics().CompletedCycles >= 5);
        engine.Pause();
        await Task.Delay(50);
        engine.Resume();
        await session.WithTimeout();

        Assert.Equal(AutomationState.Completed, engine.State);
        Assert.Equal(60, _mouse.Count("down:Left"));
    }

    [Fact]
    public async Task Stop_WhilePaused_EndsTheSession()
    {
        _clock.RealDelay = TimeSpan.FromMilliseconds(1);
        using var engine = CreateEngine(_mouse, _clock);

        var session = engine.StartAsync(Settings(count: null));
        await WaitUntilAsync(() => engine.GetStatistics().CompletedCycles >= 2);
        engine.Pause();

        Assert.True(engine.Stop());
        await session.WithTimeout();

        Assert.Equal(AutomationState.Stopped, engine.State);
    }

    [Fact]
    public async Task Start_WhileASessionIsActive_IsRejected()
    {
        _clock.RealDelay = TimeSpan.FromMilliseconds(1);
        using var engine = CreateEngine(_mouse, _clock);
        var session = engine.StartAsync(Settings(count: null));

        Assert.Throws<InvalidOperationException>(() => { _ = engine.StartAsync(Settings()); });

        engine.Stop();
        await session.WithTimeout();
    }

    [Fact]
    public async Task Start_AfterACompletedSession_ResetsStatistics()
    {
        using var engine = CreateEngine(_mouse, _clock);
        await engine.StartAsync(Settings(count: 3)).WithTimeout();

        await engine.StartAsync(Settings(count: 2)).WithTimeout();

        Assert.Equal(2, engine.GetStatistics().CompletedCycles);
    }

    [Fact]
    public async Task StateChanged_ReportsTheSessionLifecycle()
    {
        using var engine = CreateEngine(_mouse, _clock);
        var states = new List<AutomationState>();
        engine.StateChanged += (_, args) => { lock (states) { states.Add(args.Current); } };

        await engine.StartAsync(Settings()).WithTimeout();

        Assert.Equal([AutomationState.Running, AutomationState.Completed], states);
    }

    [Fact]
    public async Task ButtonUpFailure_EntersErrorStateAndReleasesTheHeldButton()
    {
        var upCalls = 0;
        _mouse.FailWhen = name => name == "up:Left" && ++upCalls == 1;
        using var engine = CreateEngine(_mouse, _clock);

        await engine.StartAsync(Settings(count: 3)).WithTimeout();

        Assert.Equal(AutomationState.Error, engine.State);
        Assert.NotNull(engine.LastError);
        Assert.Equal(2, _mouse.Count("up:Left"));
        Assert.Equal(0, _mouse.HeldButtonCount);
    }

    [Fact]
    public async Task MoveFailure_EntersErrorStateWithoutPressingAButton()
    {
        _mouse.FailWhen = name => name.StartsWith("move:", StringComparison.Ordinal);
        using var engine = CreateEngine(_mouse, _clock);

        await engine.StartAsync(Settings(mode: ClickPositionMode.Fixed, fixedPosition: new ScreenPoint(1, 1))).WithTimeout();

        Assert.Equal(AutomationState.Error, engine.State);
        Assert.Equal(0, _mouse.Count("down:Left"));
    }

    [Fact]
    public async Task Dispose_StopsAnActiveSessionAndReleasesInput()
    {
        _clock.RealDelay = TimeSpan.FromMilliseconds(1);
        var engine = CreateEngine(_mouse, _clock);
        var session = engine.StartAsync(Settings(count: null));
        await WaitUntilAsync(() => engine.GetStatistics().CompletedCycles >= 2);

        engine.Dispose();

        await session.WithTimeout();
        Assert.Equal(AutomationState.Stopped, engine.State);
        Assert.Equal(0, _mouse.HeldButtonCount);
        Assert.Throws<ObjectDisposedException>(() => { _ = engine.StartAsync(Settings()); });
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(100, 0)]
    [InlineData(100, -1)]
    public void Start_WithInvalidSettings_IsRejectedBeforeAnyInput(int intervalMilliseconds, int count)
    {
        using var engine = CreateEngine(_mouse, _clock);

        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = engine.StartAsync(Settings(intervalMilliseconds: intervalMilliseconds, count: count)); });

        Assert.Empty(_mouse.Events);
        Assert.Equal(AutomationState.Idle, engine.State);
    }

    [Fact]
    public async Task StartAsync_AlwaysRaisesInitialRunningBeforeCompleted_AcrossRepeatedRuns()
    {
        using var engine = CreateEngine(_mouse, _clock);
        var states = new List<AutomationState>();
        AutomationState? observedInitialState = null;

        engine.StateChanged += (_, e) =>
        {
            if (e.Previous == AutomationState.Idle || e.Previous == AutomationState.Completed)
            {
                observedInitialState = engine.State;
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
            await engine.StartAsync(Settings(count: 1)).WithTimeout();

            Assert.Equal(AutomationState.Running, observedInitialState);
            lock (states)
            {
                Assert.Equal([AutomationState.Running, AutomationState.Completed], states);
            }
        }
    }

    [Fact]
    public async Task StateChangedSubscriber_StoppingDuringInitialRunning_CompletesStopped()
    {
        var gate = new AutomationSessionGate();
        using var engine = new AutoClickEngine(_mouse, _clock, Microsoft.Extensions.Logging.Abstractions.NullLogger<AutoClickEngine>.Instance, gate);
        var states = new List<AutomationState>();
        var stopOnRunning = true;

        engine.StateChanged += (_, e) =>
        {
            lock (states)
            {
                states.Add(e.Current);
            }

            if (stopOnRunning && e.Current == AutomationState.Running)
            {
                stopOnRunning = false;
                engine.Stop();
            }
        };

        await engine.StartAsync(Settings(count: 1)).WithTimeout();

        Assert.Empty(_mouse.Events);
        Assert.False(gate.HasActiveSession);
        lock (states)
        {
            Assert.Equal([AutomationState.Running, AutomationState.Stopped], states);
        }

        // Engine can be restarted cleanly after subscriber-initiated Stop
        states.Clear();
        await engine.StartAsync(Settings(count: 1)).WithTimeout();
        Assert.Equal(["down:Left", "up:Left"], _mouse.Events);
        Assert.False(gate.HasActiveSession);
    }
}
