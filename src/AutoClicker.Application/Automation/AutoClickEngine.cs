using AutoClicker.Core.Automation;
using Microsoft.Extensions.Logging;

namespace AutoClicker.Application.Automation;

public sealed class AutoClickEngine(
    IMouseInput mouse,
    IAutomationClock clock,
    ILogger<AutoClickEngine> logger,
    IAutomationSessionGate? sessionGate = null) : IAutoClickEngine
{
    private readonly object _gate = new();
    private AutomationState _state = AutomationState.Idle;
    private string? _lastError;
    private CancellationTokenSource? _sessionCts;
    private CancellationTokenSource? _delayCts;
    private TaskCompletionSource? _resumeSignal;
    private Task _sessionTask = Task.CompletedTask;
    private bool _stopRequested;
    private bool _disposed;
    private MouseButton? _heldButton;
    private long _cycles;
    private long _physicalClicks;
    private TimeSpan _startedAt;
    private TimeSpan _pausedTotal;
    private TimeSpan _pausedAt;
    private TimeSpan? _finalElapsed;

    public event EventHandler<AutomationStateChangedEventArgs>? StateChanged;

    public AutomationState State
    {
        get { lock (_gate) { return _state; } }
    }

    public string? LastError
    {
        get { lock (_gate) { return _lastError; } }
    }

    public Task StartAsync(ClickSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.EnsureValid();

        Task session;
        AutomationStateChangedEventArgs change;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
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
            _cycles = 0;
            _physicalClicks = 0;
            _pausedTotal = TimeSpan.Zero;
            _finalElapsed = null;
            _startedAt = clock.Elapsed;
            change = Transition(AutomationState.Running, null);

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
        lock (_gate)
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

        // Interrupt a pending interval delay so the session observes the pause immediately.
        delay?.Cancel();
        Raise(change);
        return true;
    }

    public bool Resume()
    {
        AutomationStateChangedEventArgs change;
        TaskCompletionSource? signal;
        lock (_gate)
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
        lock (_gate)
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

    public ClickStatistics GetStatistics()
    {
        lock (_gate)
        {
            return new ClickStatistics(_cycles, _physicalClicks, _finalElapsed ?? ActiveElapsed());
        }
    }

    public void Dispose()
    {
        Task session;
        lock (_gate)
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
            logger.LogWarning(exception, "The automation session ended with an error while the engine was disposed.");
        }
    }

    private async Task RunAsync(ClickSettings settings, CancellationToken cancellationToken, Task started)
    {
        var finalState = AutomationState.Completed;
        string? error = null;
        IDisposable? resolution = null;

        try
        {
            await started.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            resolution = clock.EnterHighResolution();
            ScreenPoint? anchor = settings.PositionMode switch
            {
                ClickPositionMode.Fixed => settings.FixedPosition,
                ClickPositionMode.CurrentCursor when !settings.FollowCursor => mouse.GetCursorPosition(),
                _ => null
            };

            var next = clock.Elapsed;
            for (var cycle = 0; settings.ClickCount is null || cycle < settings.ClickCount; cycle++)
            {
                do
                {
                    next = await WaitUntilAsync(next, cancellationToken).ConfigureAwait(false);
                }
                while (!TryClickCycle(settings, anchor, cancellationToken));

                next += settings.Interval;
                var now = clock.Elapsed;
                if (now - next > settings.Interval)
                {
                    // Too far behind (system stall or very short interval): resynchronise instead of bursting.
                    next = now;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            finalState = AutomationState.Stopped;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The automation session failed.");
            finalState = AutomationState.Error;
            error = exception.Message;
        }
        finally
        {
            ReleaseHeldButton();
            resolution?.Dispose();
        }

        Finish(finalState, error);
    }

    private async Task<TimeSpan> WaitUntilAsync(TimeSpan deadline, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            deadline += await WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);

            var remaining = deadline - clock.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                return deadline;
            }

            using var delay = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var paused = false;
            lock (_gate)
            {
                if (_state == AutomationState.Paused)
                {
                    paused = true;
                }
                else
                {
                    _delayCts = delay;
                }
            }

            if (paused)
            {
                continue;
            }

            try
            {
                await clock.DelayAsync(remaining, delay.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Interrupted by Pause(); the loop waits for Resume() and extends the deadline.
            }
            finally
            {
                lock (_gate)
                {
                    _delayCts = null;
                }
            }
        }
    }

    private async Task<TimeSpan> WaitWhilePausedAsync(CancellationToken cancellationToken)
    {
        var total = TimeSpan.Zero;
        while (true)
        {
            Task? gate;
            lock (_gate)
            {
                gate = _state == AutomationState.Paused ? _resumeSignal?.Task : null;
            }

            if (gate is null)
            {
                return total;
            }

            var began = clock.Elapsed;
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            total += clock.Elapsed - began;
        }
    }

    // Clicks run under the state lock so that once Pause()/Stop() return, no further click can start.
    private bool TryClickCycle(ClickSettings settings, ScreenPoint? anchor, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_stopRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            if (_state != AutomationState.Running)
            {
                return false;
            }

            if (anchor is { } position)
            {
                mouse.MoveTo(position);
            }

            for (var click = 0; click < settings.PhysicalClicksPerCycle; click++)
            {
                mouse.ButtonDown(settings.Button);
                _heldButton = settings.Button;
                mouse.ButtonUp(settings.Button);
                _heldButton = null;
                _physicalClicks++;
            }

            _cycles++;
            return true;
        }
    }

    private void ReleaseHeldButton()
    {
        lock (_gate)
        {
            if (_heldButton is not { } button)
            {
                return;
            }

            _heldButton = null;
            try
            {
                mouse.ButtonUp(button);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "The {Button} mouse button could not be released.", button);
            }
        }
    }

    private void Finish(AutomationState finalState, string? error)
    {
        AutomationStateChangedEventArgs change;
        lock (_gate)
        {
            _finalElapsed = ActiveElapsed();
            _lastError = error;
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
        var paused = _pausedTotal + (_state == AutomationState.Paused ? clock.Elapsed - _pausedAt : TimeSpan.Zero);
        var elapsed = clock.Elapsed - _startedAt - paused;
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
