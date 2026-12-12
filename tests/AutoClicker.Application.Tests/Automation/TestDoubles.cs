using AutoClicker.Application.Automation;
using AutoClicker.Core.Automation;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.Application.Tests.Automation;

/// <summary>Mock mouse that records every call and never touches the real system.</summary>
internal sealed class RecordingMouseInput : IMouseInput
{
    private readonly object _lock = new();
    private readonly List<string> _events = [];
    private readonly Dictionary<MouseButton, int> _held = [];
    private readonly List<TimeSpan> _times = [];

    /// <summary>When set, each recorded event is stamped with this clock's virtual time.</summary>
    public FakeAutomationClock? Clock { get; set; }

    public IReadOnlyList<TimeSpan> Times
    {
        get { lock (_lock) { return _times.ToArray(); } }
    }

    public ScreenPoint Cursor { get; set; } = new(0, 0);

    /// <summary>Return <see langword="true"/> for an event name to make that call throw.</summary>
    public Func<string, bool>? FailWhen { get; set; }

    public IReadOnlyList<string> Events
    {
        get { lock (_lock) { return _events.ToArray(); } }
    }

    public int HeldButtonCount
    {
        get { lock (_lock) { return _held.Values.Sum(); } }
    }

    public int Count(string name)
    {
        lock (_lock) { return _events.Count(e => e == name); }
    }

    public ScreenPoint GetCursorPosition() => Cursor;

    public void MoveTo(ScreenPoint position) => Record($"move:{position.X},{position.Y}");

    public void ButtonDown(MouseButton button) => Record($"down:{button}", button, 1);

    public void ButtonUp(MouseButton button) => Record($"up:{button}", button, -1);

    private void Record(string name, MouseButton? button = null, int heldDelta = 0)
    {
        lock (_lock)
        {
            _events.Add(name);
            _times.Add(Clock?.Elapsed ?? TimeSpan.Zero);
            if (FailWhen?.Invoke(name) == true)
            {
                throw new MouseInputException($"Injected failure for {name}.");
            }

            if (button is { } value)
            {
                _held[value] = _held.GetValueOrDefault(value) + heldDelta;
            }
        }
    }
}

/// <summary>Virtual clock: delays complete immediately and advance virtual time, so interval handling is exact.</summary>
internal sealed class FakeAutomationClock : IAutomationClock
{
    private readonly object _lock = new();
    private readonly List<TimeSpan> _delays = [];
    private TimeSpan _now;

    /// <summary>Optional real wait per delay, to keep long-running (infinite) tests from spinning.</summary>
    public TimeSpan RealDelay { get; set; } = TimeSpan.Zero;

    public TimeSpan Elapsed
    {
        get { lock (_lock) { return _now; } }
    }

    public IReadOnlyList<TimeSpan> Delays
    {
        get { lock (_lock) { return _delays.ToArray(); } }
    }

    public async Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            _delays.Add(delay);
            _now += delay;
        }

        if (RealDelay > TimeSpan.Zero)
        {
            await Task.Delay(RealDelay, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await Task.Yield();
        }
    }

    public IDisposable EnterHighResolution() => new Scope();

    public void Advance(TimeSpan amount)
    {
        lock (_lock)
        {
            _now += amount;
        }
    }

    private sealed class Scope : IDisposable
    {
        public void Dispose()
        {
        }
    }
}

internal static class EngineTestHelper
{
    public static AutoClickEngine CreateEngine(RecordingMouseInput mouse, FakeAutomationClock clock) =>
        new(mouse, clock, NullLogger<AutoClickEngine>.Instance);

    public static ClickSettings Settings(
        MouseButton button = MouseButton.Left,
        ClickType clickType = ClickType.Single,
        int intervalMilliseconds = 100,
        int? count = 1,
        ClickPositionMode mode = ClickPositionMode.CurrentCursor,
        ScreenPoint? fixedPosition = null,
        bool follow = true) =>
        new(button, clickType, TimeSpan.FromMilliseconds(intervalMilliseconds), count, mode, fixedPosition ?? new ScreenPoint(0, 0), follow);

    public static async Task WaitUntilAsync(Func<bool> condition, int timeoutMilliseconds = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The condition was not met in time.");
            }

            await Task.Delay(5);
        }
    }

    public static async Task WithTimeout(this Task task, int milliseconds = 5000)
    {
        var completed = await Task.WhenAny(task, Task.Delay(milliseconds));
        if (completed != task)
        {
            throw new TimeoutException("The session did not finish in time.");
        }

        await task;
    }
}
