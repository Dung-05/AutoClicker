using AutoClicker.Application.Automation;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Macros;
using Microsoft.Extensions.Logging;

namespace AutoClicker.Application.Macros;

/// <summary>
/// Plays a <see cref="MacroDocument"/> on a background task using the shared session gate.
/// Timing is drift-free: each action is scheduled at <c>iterationStart + cumulative scaled offset</c> on a pause-adjusted
/// clock, so rounding or a slow action never shifts later actions. Speed divides every relative delay and click hold.
/// Pause keeps held inputs held (consistent with the other engines); Stop, completion, failure and emergency stop
/// release every mouse button and key this player pressed.
/// </summary>
public sealed class MacroPlayer(
    IMouseInput mouse,
    IKeyboardInput keyboard,
    IAutomationClock clock,
    IAutomationSessionGate sessionGate,
    ILogger<MacroPlayer> logger) : IMacroPlayer
{
    private readonly object _sync = new();
    private readonly HashSet<MouseButton> _heldButtons = [];
    private readonly Dictionary<int, bool> _heldKeys = [];

    private AutomationState _state = AutomationState.Idle;
    private CancellationTokenSource? _sessionCts;
    private CancellationTokenSource? _delayCts;
    private TaskCompletionSource? _resumeSignal;
    private TaskCompletionSource? _stepSignal;
    private bool _paused;
    private bool _stepMode;
    private bool _rebase;
    private TimeSpan _pausedAt;
    private TimeSpan _pauseOffset;
    private string? _lastError;
    private MacroPlaybackProgress _progress = new(0, null, 0, 0, null);

    public event EventHandler<AutomationStateChangedEventArgs>? StateChanged;

    public AutomationState State
    {
        get { lock (_sync) { return _state; } }
    }

    public bool IsStepMode
    {
        get { lock (_sync) { return _stepMode; } }
    }

    public string? LastError
    {
        get { lock (_sync) { return _lastError; } }
    }

    public MacroPlaybackProgress Progress
    {
        get { lock (_sync) { return _progress; } }
    }

    public Task StartAsync(MacroDocument macro, MacroPlaybackSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(macro);
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.Validate() is { } problem)
        {
            throw new ArgumentException($"Invalid playback setting: {problem}.", nameof(settings));
        }

        if (macro.Validate().Count > 0)
        {
            throw new ArgumentException("The macro is not valid.", nameof(macro));
        }

        // Immutable snapshot: later edits to the document cannot alter this session.
        var actions = macro.Actions.ToArray();
        AutomationStateChangedEventArgs change;
        Task run;
        lock (_sync)
        {
            if (_state is AutomationState.Running or AutomationState.Paused)
            {
                throw new InvalidOperationException("A macro is already playing.");
            }

            if (!sessionGate.TryAcquire())
            {
                throw new InvalidOperationException("Another automation session is active or new sessions are blocked.");
            }

            _sessionCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _heldButtons.Clear();
            _heldKeys.Clear();
            _paused = false;
            _stepMode = settings.StepMode;
            _rebase = true;
            _pauseOffset = TimeSpan.Zero;
            _lastError = null;
            _resumeSignal = null;
            _stepSignal = null;
            _progress = new MacroPlaybackProgress(0, TotalIterations(settings), 0, actions.Length, null);
            change = Transition(settings.StepMode ? AutomationState.Paused : AutomationState.Running, null);
            var token = _sessionCts.Token;
            run = Task.Run(() => RunAsync(actions, settings, token));
        }

        Raise(change);
        return run;
    }

    public bool Pause()
    {
        AutomationStateChangedEventArgs change;
        lock (_sync)
        {
            if (_state != AutomationState.Running)
            {
                return false;
            }

            _paused = true;
            _pausedAt = clock.Elapsed;
            _resumeSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _delayCts?.Cancel();
            change = Transition(AutomationState.Paused, null);
        }

        Raise(change);
        return true;
    }

    public bool Resume()
    {
        AutomationStateChangedEventArgs change;
        lock (_sync)
        {
            if (_state != AutomationState.Paused)
            {
                return false;
            }

            if (_paused)
            {
                _pauseOffset += clock.Elapsed - _pausedAt;
                _paused = false;
                _resumeSignal?.TrySetResult();
            }

            if (_stepMode)
            {
                // Leaving step mode: continue normally and re-base the schedule on the next action.
                _stepMode = false;
                _rebase = true;
                _stepSignal?.TrySetResult();
            }

            change = Transition(AutomationState.Running, null);
        }

        Raise(change);
        return true;
    }

    public bool Step()
    {
        lock (_sync)
        {
            if (_state != AutomationState.Paused)
            {
                return false;
            }

            if (_stepMode)
            {
                if (_stepSignal is null)
                {
                    return false;
                }

                var signaled = _stepSignal.TrySetResult();
                _stepSignal = null;
                return signaled;
            }

            if (_paused)
            {
                _stepMode = true;
                _rebase = true;
                _pauseOffset += clock.Elapsed - _pausedAt;
                _paused = false;
                var resume = _resumeSignal;
                _resumeSignal = null;
                resume?.TrySetResult();
                return true;
            }

            return false;
        }
    }

    public bool Stop()
    {
        lock (_sync)
        {
            if (_state is not (AutomationState.Running or AutomationState.Paused) || _sessionCts is null)
            {
                return false;
            }

            _sessionCts.Cancel();
            _resumeSignal?.TrySetResult();
            _stepSignal?.TrySetResult();
            return true;
        }
    }

    private static int? TotalIterations(MacroPlaybackSettings settings) => settings.Mode switch
    {
        MacroPlaybackMode.Once => 1,
        MacroPlaybackMode.Repeat => settings.Count,
        _ => null
    };

    private async Task RunAsync(MacroAction[] actions, MacroPlaybackSettings settings, CancellationToken token)
    {
        var finalState = AutomationState.Completed;
        string? error = null;
        IDisposable? resolution = null;
        try
        {
            resolution = clock.EnterHighResolution();
            var total = TotalIterations(settings);
            for (var iteration = 1; total is null || iteration <= total; iteration++)
            {
                token.ThrowIfCancellationRequested();
                var iterationStart = ActiveNow();
                var cumulative = TimeSpan.Zero;
                for (var index = 0; index < actions.Length; index++)
                {
                    token.ThrowIfCancellationRequested();
                    var action = actions[index];
                    bool stepping;
                    lock (_sync)
                    {
                        _progress = new MacroPlaybackProgress(iteration, total, index + 1, actions.Length, action);
                        stepping = _stepMode;
                    }

                    if (stepping)
                    {
                        await WaitForStepAsync(token).ConfigureAwait(false);
                    }

                    bool rebase;
                    lock (_sync)
                    {
                        rebase = stepping || _rebase;
                        _rebase = false;
                    }

                    if (rebase)
                    {
                        iterationStart = ActiveNow();
                        cumulative = TimeSpan.Zero;
                    }

                    if (!stepping)
                    {
                        cumulative += Scale(action.DelayBefore, settings.Speed);
                        await WaitUntilAsync(iterationStart + cumulative, token).ConfigureAwait(false);
                    }

                    cumulative += await ExecuteAsync(action, settings.Speed, iterationStart + cumulative, token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            finalState = AutomationState.Stopped;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The macro playback failed.");
            finalState = AutomationState.Error;
            error = exception.Message;
        }
        finally
        {
            ReleaseAllHeld();
            resolution?.Dispose();
        }

        Finish(finalState, error);
    }

    private async Task WaitForStepAsync(CancellationToken token)
    {
        Task signal;
        lock (_sync)
        {
            if (!_stepMode || _state != AutomationState.Paused)
            {
                return;
            }

            _stepSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            signal = _stepSignal.Task;
        }

        await signal.WaitAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
    }

    /// <returns>The scaled time this action itself occupied (the hold of a click), added to the schedule.</returns>
    private async Task<TimeSpan> ExecuteAsync(MacroAction action, double speed, TimeSpan actionStart, CancellationToken token)
    {
        switch (action.Type)
        {
            case MacroActionType.MouseMove:
                MoveTo(action.Position, token);
                break;

            case MacroActionType.MouseDown:
                MoveTo(action.Position, token);
                PressButton(action.Button!.Value, token);
                break;

            case MacroActionType.MouseUp:
                MoveTo(action.Position, token);
                ReleaseButton(action.Button!.Value);
                break;

            case MacroActionType.MouseClick:
            {
                MoveTo(action.Position, token);
                var button = action.Button!.Value;
                if (!PressButton(button, token))
                {
                    break;
                }

                var hold = Scale(action.Duration ?? TimeSpan.Zero, speed);
                if (hold > TimeSpan.Zero)
                {
                    await WaitUntilAsync(actionStart + hold, token).ConfigureAwait(false);
                }

                ReleaseButton(button);
                return hold;
            }

            case MacroActionType.KeyDown:
                PressKey(action.VirtualKey!.Value, action.IsExtendedKey, token);
                break;

            case MacroActionType.KeyUp:
                ReleaseKey(action.VirtualKey!.Value, action.IsExtendedKey);
                break;
        }

        return TimeSpan.Zero;
    }

    private static TimeSpan Scale(TimeSpan value, double speed) =>
        value <= TimeSpan.Zero ? TimeSpan.Zero : TimeSpan.FromTicks((long)Math.Round(value.Ticks / speed));

    private TimeSpan ActiveNow()
    {
        lock (_sync)
        {
            var now = clock.Elapsed;
            return now - _pauseOffset - (_paused ? now - _pausedAt : TimeSpan.Zero);
        }
    }

    private async Task WaitUntilAsync(TimeSpan due, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            Task? gate = null;
            CancellationTokenSource? delay = null;
            lock (_sync)
            {
                if (_stepMode)
                {
                    return;
                }

                if (_paused)
                {
                    gate = _resumeSignal?.Task;
                }
                else
                {
                    delay = CancellationTokenSource.CreateLinkedTokenSource(token);
                    _delayCts = delay;
                }
            }

            try
            {
                if (gate is not null)
                {
                    await gate.WaitAsync(token).ConfigureAwait(false);
                    continue;
                }

                if (delay is null)
                {
                    continue;
                }

                var remaining = due - ActiveNow();
                if (remaining <= TimeSpan.Zero)
                {
                    return;
                }

                await clock.DelayAsync(remaining, delay.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                // Interrupted by Pause(); the loop waits for Resume() and recomputes the remaining time.
            }
            finally
            {
                lock (_sync)
                {
                    if (ReferenceEquals(_delayCts, delay))
                    {
                        _delayCts = null;
                    }
                }

                delay?.Dispose();
            }
        }
    }

    private void MoveTo(ScreenPoint? position, CancellationToken token)
    {
        if (position is not { } target)
        {
            return;
        }

        lock (_sync)
        {
            token.ThrowIfCancellationRequested();
            mouse.MoveTo(target);
        }
    }

    private bool PressButton(MouseButton button, CancellationToken token)
    {
        lock (_sync)
        {
            token.ThrowIfCancellationRequested();
            if (!_heldButtons.Add(button))
            {
                logger.LogWarning("Skipped a duplicate press of the {Button} mouse button.", button);
                return false;
            }

            mouse.ButtonDown(button);
            return true;
        }
    }

    private void ReleaseButton(MouseButton button)
    {
        lock (_sync)
        {
            if (!_heldButtons.Remove(button))
            {
                logger.LogWarning("Skipped a release of the {Button} mouse button that is not held.", button);
                return;
            }

            mouse.ButtonUp(button);
        }
    }

    private void PressKey(int key, bool extended, CancellationToken token)
    {
        lock (_sync)
        {
            token.ThrowIfCancellationRequested();
            if (_heldKeys.ContainsKey(key))
            {
                return;
            }

            _heldKeys[key] = extended;
            keyboard.KeyDown(key, extended);
        }
    }

    private void ReleaseKey(int key, bool extended)
    {
        lock (_sync)
        {
            if (!_heldKeys.Remove(key))
            {
                return;
            }

            keyboard.KeyUp(key, extended);
        }
    }

    private void ReleaseAllHeld()
    {
        lock (_sync)
        {
            foreach (var button in _heldButtons.ToArray())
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

            foreach (var key in _heldKeys.ToArray())
            {
                try
                {
                    keyboard.KeyUp(key.Key, key.Value);
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Key {Key} could not be released.", key.Key);
                }
            }

            _heldButtons.Clear();
            _heldKeys.Clear();
        }
    }

    private void Finish(AutomationState finalState, string? error)
    {
        AutomationStateChangedEventArgs change;
        lock (_sync)
        {
            _lastError = error;
            _delayCts = null;
            _resumeSignal = null;
            _stepSignal = null;
            _paused = false;
            _stepMode = false;
            _sessionCts?.Dispose();
            _sessionCts = null;
            change = Transition(finalState, error);
        }

        sessionGate.Release();
        Raise(change);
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
