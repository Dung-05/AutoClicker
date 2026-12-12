using AutoClicker.Application.Macros;
using AutoClicker.Core.Automation;
using Microsoft.Extensions.Logging;

namespace AutoClicker.Application.Automation;

/// <summary>Releases inputs (buttons or keys) that this application has pressed and not yet released.</summary>
public interface IHeldInputReleaser
{
    bool HasHeldInputs { get; }

    /// <summary>Releases everything this application still holds down.</summary>
    /// <returns>The number of inputs that were released.</returns>
    int ReleaseAll();
}

public enum StartResult
{
    Started,
    InvalidSettings,
    Unavailable
}

/// <summary>Starts a Dashboard auto-click session from the settings currently shown on the Dashboard.</summary>
public interface IDashboardStarter
{
    StartResult TryStart();
}

public enum ControlOutcome
{
    DashboardStarted,
    DashboardStopped,
    AdvancedStopped,
    MacroStopped,
    StartRejectedRecording,
    Paused,
    Resumed,
    StartRejectedInvalidSettings,
    StartRejectedBusy,
    StartRejectedEmergencyStop,
    PauseUnavailable,
    NothingActive,
    EmergencyStopped,
    EmergencyStopIncomplete
}

/// <param name="SessionsStopped">For emergency stops, how many sessions were stopped.</param>
/// <param name="InputsReleased">For emergency stops, how many held inputs the backstop had to release.</param>
public sealed record AutomationNotice(ControlOutcome Outcome, int SessionsStopped = 0, int InputsReleased = 0);

/// <summary>The single application-level entry point for controlling automation, used by global hotkeys.</summary>
public interface IAutomationController
{
    bool IsEmergencyStopInProgress { get; }

    /// <summary>Raised on any thread; subscribers must marshal to their own context.</summary>
    event EventHandler<AutomationNotice>? NoticePublished;

    /// <summary>
    /// Stops the active Dashboard or Advanced session (also while paused or counting down), or starts a Dashboard
    /// session when nothing runs. Never starts a second session and never switches between sessions.
    /// </summary>
    ControlOutcome ToggleStartStop();

    /// <summary>Pauses a running session or resumes a paused one, for whichever mode is active.</summary>
    ControlOutcome TogglePauseResume();

    /// <summary>
    /// Stops every session, blocks new ones until cleanup is finished and releases every held input.
    /// Safe to call repeatedly and from any thread.
    /// </summary>
    Task<AutomationNotice> EmergencyStopAsync();
}

public sealed class AutomationController : IAutomationController
{
    private static readonly TimeSpan DefaultCleanupTimeout = TimeSpan.FromSeconds(3);

    private readonly IAutoClickEngine _basic;
    private readonly ISequenceEngine _sequence;
    private readonly IAutomationSessionGate _gate;
    private readonly IDashboardStarter _dashboard;
    private readonly IReadOnlyList<IHeldInputReleaser> _releasers;
    private readonly ILogger<AutomationController> _logger;
    private readonly TimeSpan _cleanupTimeout;
    private readonly IMacroPlayer? _macro;
    private readonly IMacroRecorder? _recorder;
    private readonly object _sync = new();
    private Task<AutomationNotice>? _emergency;

    public AutomationController(
        IAutoClickEngine basic,
        ISequenceEngine sequence,
        IAutomationSessionGate gate,
        IDashboardStarter dashboard,
        IEnumerable<IHeldInputReleaser> releasers,
        ILogger<AutomationController> logger,
        TimeSpan? cleanupTimeout = null,
        IMacroPlayer? macro = null,
        IMacroRecorder? recorder = null)
    {
        _basic = basic;
        _sequence = sequence;
        _gate = gate;
        _dashboard = dashboard;
        _releasers = releasers.ToArray();
        _logger = logger;
        _cleanupTimeout = cleanupTimeout ?? DefaultCleanupTimeout;
        _macro = macro;
        _recorder = recorder;
    }

    public event EventHandler<AutomationNotice>? NoticePublished;

    public bool IsEmergencyStopInProgress
    {
        get { lock (_sync) { return _emergency is { IsCompleted: false }; } }
    }

    public ControlOutcome ToggleStartStop()
    {
        if (IsEmergencyStopInProgress)
        {
            return Publish(ControlOutcome.StartRejectedEmergencyStop);
        }

        if (IsActive(_basic.State))
        {
            _basic.Stop();
            return Publish(ControlOutcome.DashboardStopped);
        }

        if (IsActive(_sequence.State))
        {
            _sequence.Stop();
            return Publish(ControlOutcome.AdvancedStopped);
        }

        if (_macro is not null && IsActive(_macro.State))
        {
            _macro.Stop();
            return Publish(ControlOutcome.MacroStopped);
        }

        if (_recorder is { State: not RecordingState.Idle })
        {
            return Publish(ControlOutcome.StartRejectedRecording);
        }

        if (_gate.IsBusy)
        {
            return Publish(ControlOutcome.StartRejectedBusy);
        }

        return _dashboard.TryStart() switch
        {
            StartResult.Started => Publish(ControlOutcome.DashboardStarted),
            StartResult.InvalidSettings => Publish(ControlOutcome.StartRejectedInvalidSettings),
            _ => Publish(ControlOutcome.StartRejectedBusy)
        };
    }

    public ControlOutcome TogglePauseResume()
    {
        if (_basic.State == AutomationState.Running && _basic.Pause()
            || _sequence.State == AutomationState.Running && _sequence.Pause()
            || _macro is { State: AutomationState.Running } && _macro.Pause())
        {
            return Publish(ControlOutcome.Paused);
        }

        if (_basic.State == AutomationState.Paused && _basic.Resume()
            || _sequence.State == AutomationState.Paused && _sequence.Resume()
            || _macro is { State: AutomationState.Paused } && _macro.Resume())
        {
            return Publish(ControlOutcome.Resumed);
        }

        return Publish(AnyActive() ? ControlOutcome.PauseUnavailable : ControlOutcome.NothingActive);
    }

    private bool AnyActive() =>
        IsActive(_basic.State) || IsActive(_sequence.State) || _macro is not null && IsActive(_macro.State);

    public Task<AutomationNotice> EmergencyStopAsync()
    {
        lock (_sync)
        {
            if (_emergency is { IsCompleted: false })
            {
                return _emergency;
            }

            // Everything up to the first await runs synchronously on the caller (the hotkey thread),
            // so the stop requests are issued before this method returns.
            return _emergency = RunEmergencyStopAsync();
        }
    }

    private async Task<AutomationNotice> RunEmergencyStopAsync()
    {
        var stopped = 0;
        var released = 0;
        var complete = true;
        using var block = _gate.BlockNewSessions();
        try
        {
            stopped += _basic.Stop() ? 1 : 0;
            stopped += _sequence.Stop() ? 1 : 0;
            stopped += _macro?.Stop() == true ? 1 : 0;
            if (_recorder is { State: not RecordingState.Idle })
            {
                // The recorded data is kept so the user does not lose it; only the hooks are removed.
                _recorder.Stop();
                stopped++;
            }

            complete = await WaitUntilIdleAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            complete = false;
            _logger.LogError(exception, "The emergency stop could not stop every session.");
        }
        finally
        {
            // Backstop: engines release their own buttons, this guarantees nothing stays pressed.
            foreach (var releaser in _releasers)
            {
                try
                {
                    released += releaser.ReleaseAll();
                }
                catch (Exception exception)
                {
                    complete = false;
                    _logger.LogError(exception, "Held inputs could not be released by {Releaser}.", releaser.GetType().Name);
                }
            }
        }

        var notice = new AutomationNotice(
            complete ? ControlOutcome.EmergencyStopped : ControlOutcome.EmergencyStopIncomplete,
            stopped,
            released);
        _logger.LogWarning("Emergency stop: {Outcome}, {Sessions} session(s) stopped, {Inputs} input(s) force-released.", notice.Outcome, stopped, released);
        NoticePublished?.Invoke(this, notice);
        return notice;
    }

    private async Task<bool> WaitUntilIdleAsync()
    {
        var deadline = DateTime.UtcNow + _cleanupTimeout;
        while (AnyActive() || _gate.HasActiveSession)
        {
            if (DateTime.UtcNow >= deadline)
            {
                return false;
            }

            await Task.Delay(5).ConfigureAwait(false);
        }

        return true;
    }

    private ControlOutcome Publish(ControlOutcome outcome)
    {
        NoticePublished?.Invoke(this, new AutomationNotice(outcome));
        return outcome;
    }

    private static bool IsActive(AutomationState state) =>
        state is AutomationState.Waiting or AutomationState.Running or AutomationState.Paused;
}
