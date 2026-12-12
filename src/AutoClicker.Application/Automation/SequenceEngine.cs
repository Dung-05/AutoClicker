using AutoClicker.Core.Automation;
using Microsoft.Extensions.Logging;

namespace AutoClicker.Application.Automation;

/// <summary>
/// Executes a <see cref="SequenceRunSettings"/> snapshot: optional start countdown, then the actions in order,
/// repeated according to the repeat mode, until finished, stopped or a stop-after condition is reached.
/// </summary>
/// <remarks>
/// Pause and Stop take effect before the next action starts; Stop additionally aborts waits immediately.
/// Pausing never releases a button that a Hold action is keeping down (only Stop, completion, failure or disposal do),
/// and waits inside a click or hold duration are not interrupted by Pause. Every exit path releases held buttons.
/// </remarks>
public sealed class SequenceEngine(
    IMouseInput mouse,
    IAutomationClock clock,
    ILogger<SequenceEngine> logger,
    IAutomationSessionGate? sessionGate = null) : ISequenceEngine
{
    private sealed class StopConditionException(SequenceEndReason reason) : Exception
    {
        public SequenceEndReason Reason { get; } = reason;
    }

    private readonly object _sync = new();
    private readonly HashSet<MouseButton> _held = [];
    private AutomationState _state = AutomationState.Idle;
    private string? _lastError;
    private CancellationTokenSource? _sessionCts;
    private CancellationTokenSource? _delayCts;
    private TaskCompletionSource? _resumeSignal;
    private Task _sessionTask = Task.CompletedTask;
    private bool _stopRequested;
    private bool _disposed;
    private TimeSpan? _durationLimit;
    private TimeSpan? _countdownDeadline;
    private TimeSpan? _runStartedAt;
    private TimeSpan _pausedTotal;
    private TimeSpan _pausedAt;
    private TimeSpan? _finalElapsed;
    private long _completedSequences;
    private long _executedActions;
    private long _physicalClicks;
    private int? _currentAction;
    private SequenceEndReason _endReason;

    public event EventHandler<AutomationStateChangedEventArgs>? StateChanged;

    public AutomationState State
    {
        get { lock (_sync) { return _state; } }
    }

    public string? LastError
    {
        get { lock (_sync) { return _lastError; } }
    }

    public Task StartAsync(SequenceRunSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.EnsureValid();

        Task session;
        AutomationStateChangedEventArgs change;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_state is AutomationState.Waiting or AutomationState.Running or AutomationState.Paused)
            {
                throw new InvalidOperationException("An automation session is already active.");
            }

            if (sessionGate is not null && !sessionGate.TryAcquire())
            {
                throw new InvalidOperationException("Another automation session is already active.");
            }

            _sessionCts = new CancellationTokenSource();
            _stopRequested = false;
            _lastError = null;
            _durationLimit = settings.StopAfterDuration;
            _countdownDeadline = null;
            _runStartedAt = null;
            _pausedTotal = TimeSpan.Zero;
            _finalElapsed = null;
            _completedSequences = 0;
            _executedActions = 0;
            _physicalClicks = 0;
            _currentAction = null;
            _endReason = SequenceEndReason.None;
            change = Transition(settings.StartDelay > TimeSpan.Zero ? AutomationState.Waiting : AutomationState.Running, null);

            var token = _sessionCts.Token;
            session = _sessionTask = Task.Run(() => RunAsync(settings, token, started.Task));
        }

        try
        {
            Raise(change);
        }
        finally
        {
            started.TrySetResult();
        }

        return session;
    }

    public bool Pause()
    {
        AutomationStateChangedEventArgs change;
        CancellationTokenSource? delay;
        lock (_sync)
        {
            if (_state != AutomationState.Running || _stopRequested)
            {
                return false;
            }

            _pausedAt = clock.Elapsed;
            _resumeSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            delay = _delayCts;
            change = Transition(AutomationState.Paused, null);
        }

        delay?.Cancel();
        Raise(change);
        return true;
    }

    public bool Resume()
    {
        AutomationStateChangedEventArgs change;
        TaskCompletionSource? signal;
        lock (_sync)
        {
            if (_state != AutomationState.Paused)
            {
                return false;
            }

            _pausedTotal += clock.Elapsed - _pausedAt;
            signal = _resumeSignal;
            change = Transition(AutomationState.Running, null);
        }

        signal?.TrySetResult();
        Raise(change);
        return true;
    }

    public bool Stop()
    {
        CancellationTokenSource? session;
        lock (_sync)
        {
            if (_state is not (AutomationState.Waiting or AutomationState.Running or AutomationState.Paused))
            {
                return false;
            }

            _stopRequested = true;
            session = _sessionCts;
        }

        session?.Cancel();
        return true;
    }

    public SequenceProgress GetProgress()
    {
        lock (_sync)
        {
            var remaining = _countdownDeadline is { } deadline ? deadline - clock.Elapsed : TimeSpan.Zero;
            return new SequenceProgress(
                _completedSequences,
                _executedActions,
                _physicalClicks,
                _finalElapsed ?? ActiveElapsed(),
                remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero,
                _currentAction,
                _endReason);
        }
    }

    public void Dispose()
    {
        Task session;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            session = _sessionTask;
        }

        Stop();
        try
        {
            session.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException exception)
        {
            logger.LogWarning(exception, "The sequence session ended with an error while the engine was disposed.");
        }
    }

    private async Task RunAsync(SequenceRunSettings settings, CancellationToken token, Task startGate)
    {
        var finalState = AutomationState.Completed;
        var reason = SequenceEndReason.Finished;
        string? error = null;
        IDisposable? resolution = null;

        try
        {
            await startGate.ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            resolution = clock.EnterHighResolution();

            if (settings.StartDelay > TimeSpan.Zero)
            {
                lock (_sync)
                {
                    _countdownDeadline = clock.Elapsed + settings.StartDelay;
                }

                await clock.DelayAsync(settings.StartDelay, token).ConfigureAwait(false);
            }

            AutomationStateChangedEventArgs? started = null;
            lock (_sync)
            {
                token.ThrowIfCancellationRequested();
                _countdownDeadline = null;
                _runStartedAt = clock.Elapsed;
                if (_state == AutomationState.Waiting)
                {
                    started = Transition(AutomationState.Running, null);
                }
            }

            if (started is not null)
            {
                Raise(started);
            }

            var actions = settings.Sequence.Actions;
            for (var pass = 0; settings.TotalPasses is not { } total || pass < total; pass++)
            {
                for (var index = 0; index < actions.Count; index++)
                {
                    await ExecuteAsync(actions[index], index, token).ConfigureAwait(false);
                }

                long completed;
                lock (_sync)
                {
                    completed = ++_completedSequences;
                    _currentAction = null;
                }

                if (settings.StopAfterSequences is { } limit && completed >= limit)
                {
                    throw new StopConditionException(SequenceEndReason.SequenceLimit);
                }

                ThrowIfDurationLimitReached();
            }
        }
        catch (StopConditionException condition)
        {
            reason = condition.Reason;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            finalState = AutomationState.Stopped;
            reason = SequenceEndReason.UserStopped;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The sequence session failed.");
            finalState = AutomationState.Error;
            reason = SequenceEndReason.Error;
            error = exception.Message;
        }
        finally
        {
            ReleaseAllHeld();
            resolution?.Dispose();
        }

        Finish(finalState, reason, error);
    }

    private async Task ExecuteAsync(SequenceAction action, int index, CancellationToken token)
    {
        await BeginActionAsync(token).ConfigureAwait(false);
        lock (_sync)
        {
            _currentAction = index;
        }

        switch (action.Type)
        {
            case SequenceActionType.Click:
                MoveIfNeeded(action.Position, token);
                for (var click = 0; click < action.PhysicalClicks; click++)
                {
                    if (click > 0)
                    {
                        await WaitAsync(ClickSequence.PhysicalClickGap, pausable: false, token).ConfigureAwait(false);
                    }

                    Press(action.Button, token);
                    if (action.HoldDuration > TimeSpan.Zero)
                    {
                        await WaitAsync(action.HoldDuration, pausable: false, token).ConfigureAwait(false);
                    }

                    Release(action.Button);
                    lock (_sync)
                    {
                        _physicalClicks++;
                    }
                }

                break;

            case SequenceActionType.Hold:
                MoveIfNeeded(action.Position, token);
                Press(action.Button, token);
                if (action.HoldDuration > TimeSpan.Zero)
                {
                    await WaitAsync(action.HoldDuration, pausable: false, token).ConfigureAwait(false);
                    Release(action.Button);
                }

                break;

            case SequenceActionType.Release:
                Release(action.Button);
                break;

            case SequenceActionType.Move:
                MoveIfNeeded(action.Position, token);
                break;
        }

        lock (_sync)
        {
            _executedActions++;
        }

        if (action.DelayAfter > TimeSpan.Zero)
        {
            await WaitAsync(action.DelayAfter, pausable: true, token).ConfigureAwait(false);
        }
    }

    private async Task BeginActionAsync(CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            ThrowIfDurationLimitReached();

            Task? gate;
            lock (_sync)
            {
                gate = _state == AutomationState.Paused ? _resumeSignal?.Task : null;
            }

            if (gate is null)
            {
                return;
            }

            await gate.WaitAsync(token).ConfigureAwait(false);
        }
    }

    private async Task WaitAsync(TimeSpan duration, bool pausable, CancellationToken token)
    {
        var deadline = clock.Elapsed + duration;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (pausable)
            {
                deadline += await WaitWhilePausedAsync(token).ConfigureAwait(false);
            }

            var remaining = deadline - clock.Elapsed;
            var limit = DurationLimitRemaining();
            if (limit is { } left && left <= TimeSpan.Zero)
            {
                throw new StopConditionException(SequenceEndReason.DurationLimit);
            }

            if (remaining <= TimeSpan.Zero)
            {
                return;
            }

            var limited = limit is { } l && l < remaining;
            using var delay = CancellationTokenSource.CreateLinkedTokenSource(token);
            var paused = false;
            lock (_sync)
            {
                if (pausable)
                {
                    paused = _state == AutomationState.Paused;
                    _delayCts = paused ? null : delay;
                }
            }

            if (paused)
            {
                continue;
            }

            try
            {
                await clock.DelayAsync(limited ? limit!.Value : remaining, delay.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                // Interrupted by Pause(); the loop waits for Resume() and extends the deadline.
                continue;
            }
            finally
            {
                lock (_sync)
                {
                    _delayCts = null;
                }
            }

            if (limited)
            {
                throw new StopConditionException(SequenceEndReason.DurationLimit);
            }
        }
    }

    private async Task<TimeSpan> WaitWhilePausedAsync(CancellationToken token)
    {
        var total = TimeSpan.Zero;
        while (true)
        {
            Task? gate;
            lock (_sync)
            {
                gate = _state == AutomationState.Paused ? _resumeSignal?.Task : null;
            }

            if (gate is null)
            {
                return total;
            }

            var began = clock.Elapsed;
            await gate.WaitAsync(token).ConfigureAwait(false);
            total += clock.Elapsed - began;
        }
    }

    private void MoveIfNeeded(ScreenPoint? position, CancellationToken token)
    {
        if (position is not { } target)
        {
            return;
        }

        lock (_sync)
        {
            ThrowIfStopRequested(token);
            mouse.MoveTo(target);
        }
    }

    private void Press(MouseButton button, CancellationToken token)
    {
        lock (_sync)
        {
            ThrowIfStopRequested(token);
            if (!_held.Add(button))
            {
                throw new InvalidOperationException($"The {button} mouse button is already held.");
            }

            mouse.ButtonDown(button);
        }
    }

    private void Release(MouseButton button)
    {
        lock (_sync)
        {
            if (!_held.Contains(button))
            {
                throw new InvalidOperationException($"The {button} mouse button is not held.");
            }

            mouse.ButtonUp(button);
            _held.Remove(button);
        }
    }

    private void ReleaseAllHeld()
    {
        lock (_sync)
        {
            foreach (var button in _held.ToArray())
            {
                try
                {
                    mouse.ButtonUp(button);
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "The {Button} mouse button could not be released.", button);
                }
            }

            _held.Clear();
        }
    }

    private void ThrowIfStopRequested(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_stopRequested)
        {
            throw new OperationCanceledException(token);
        }
    }

    private TimeSpan? DurationLimitRemaining()
    {
        lock (_sync)
        {
            return _durationLimit is { } limit ? limit - ActiveElapsed() : null;
        }
    }

    private void ThrowIfDurationLimitReached()
    {
        if (DurationLimitRemaining() is { } left && left <= TimeSpan.Zero)
        {
            throw new StopConditionException(SequenceEndReason.DurationLimit);
        }
    }

    private void Finish(AutomationState finalState, SequenceEndReason reason, string? error)
    {
        AutomationStateChangedEventArgs change;
        lock (_sync)
        {
            _finalElapsed = ActiveElapsed();
            _lastError = error;
            _endReason = reason;
            _currentAction = null;
            _countdownDeadline = null;
            _delayCts = null;
            _resumeSignal = null;
            _sessionCts?.Dispose();
            _sessionCts = null;
            change = Transition(finalState, error);
        }

        sessionGate?.Release();
        Raise(change);
    }

    private TimeSpan ActiveElapsed()
    {
        if (_runStartedAt is not { } started)
        {
            return TimeSpan.Zero;
        }

        var paused = _pausedTotal + (_state == AutomationState.Paused ? clock.Elapsed - _pausedAt : TimeSpan.Zero);
        var elapsed = clock.Elapsed - started - paused;
        return elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
    }

    private AutomationStateChangedEventArgs Transition(AutomationState next, string? error)
    {
        var previous = _state;
        _state = next;
        return new AutomationStateChangedEventArgs(previous, next, error);
    }

    private void Raise(AutomationStateChangedEventArgs change)
    {
        try
        {
            StateChanged?.Invoke(this, change);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "A state-change subscriber failed.");
        }
    }
}
