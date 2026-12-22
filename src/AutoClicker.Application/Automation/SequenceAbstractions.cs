using AutoClicker.Core.Automation;

namespace AutoClicker.Application.Automation;

/// <summary>
/// Guarantees that at most one automation session (basic or advanced) runs at a time, and lets the emergency
/// stop block new sessions until it has finished cleaning up.
/// </summary>
public interface IAutomationSessionGate
{
    /// <summary>True while a session holds the gate or new sessions are blocked.</summary>
    bool IsBusy { get; }

    /// <summary>True while a session actually holds the gate (ignores blocking).</summary>
    bool HasActiveSession { get; }

    /// <summary>True while <see cref="BlockNewSessions"/> is in effect.</summary>
    bool IsBlocked { get; }

    bool IsRecording { get; }

    bool IsPicking { get; }

    /// <summary>Raised on whichever thread changed the state; subscribers must marshal to their own context.</summary>
    event EventHandler? BusyChanged;

    bool TryAcquire();

    void Release();

    /// <summary>Makes <see cref="TryAcquire"/> fail until the returned scope is disposed. Does not affect a running session.</summary>
    IDisposable BlockNewSessions();

    IDisposable? TryBeginRecording();

    IDisposable? TryBeginPicking();

    IDisposable? TryReserveTransition(Func<bool>? hasExternalBlockers = null);
}

public sealed class AutomationSessionGate : IAutomationSessionGate
{
    private readonly object _lock = new();
    private bool _busy;
    private int _blocks;
    private int _recordingCount;
    private int _pickingCount;

    public event EventHandler? BusyChanged;

    public bool IsBusy
    {
        get { lock (_lock) { return _busy || _blocks > 0; } }
    }

    public bool HasActiveSession
    {
        get { lock (_lock) { return _busy; } }
    }

    public bool IsBlocked
    {
        get { lock (_lock) { return _blocks > 0; } }
    }

    public bool IsRecording
    {
        get { lock (_lock) { return _recordingCount > 0; } }
    }

    public bool IsPicking
    {
        get { lock (_lock) { return _pickingCount > 0; } }
    }

    public bool TryAcquire()
    {
        lock (_lock)
        {
            if (_busy || _blocks > 0 || _recordingCount > 0)
            {
                return false;
            }

            _busy = true;
        }

        BusyChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void Release()
    {
        lock (_lock)
        {
            if (!_busy)
            {
                return;
            }

            _busy = false;
        }

        BusyChanged?.Invoke(this, EventArgs.Empty);
    }

    public IDisposable BlockNewSessions()
    {
        lock (_lock)
        {
            _blocks++;
        }

        BusyChanged?.Invoke(this, EventArgs.Empty);
        return new BlockScope(Unblock);
    }

    public IDisposable? TryBeginRecording()
    {
        lock (_lock)
        {
            if (_blocks > 0 || _busy)
            {
                return null;
            }

            _recordingCount++;
        }

        BusyChanged?.Invoke(this, EventArgs.Empty);
        return new BlockScope(EndRecording);
    }

    public IDisposable? TryBeginPicking()
    {
        lock (_lock)
        {
            if (_blocks > 0)
            {
                return null;
            }

            _pickingCount++;
        }

        BusyChanged?.Invoke(this, EventArgs.Empty);
        return new BlockScope(EndPicking);
    }

    public IDisposable? TryReserveTransition(Func<bool>? hasExternalBlockers = null)
    {
        lock (_lock)
        {
            if (_busy || _blocks > 0 || _recordingCount > 0 || _pickingCount > 0 || (hasExternalBlockers?.Invoke() == true))
            {
                return null;
            }

            _blocks++;
        }

        BusyChanged?.Invoke(this, EventArgs.Empty);
        return new BlockScope(Unblock);
    }

    private void Unblock()
    {
        lock (_lock)
        {
            _blocks--;
        }

        BusyChanged?.Invoke(this, EventArgs.Empty);
    }

    private void EndRecording()
    {
        lock (_lock)
        {
            _recordingCount--;
        }

        BusyChanged?.Invoke(this, EventArgs.Empty);
    }

    private void EndPicking()
    {
        lock (_lock)
        {
            _pickingCount--;
        }

        BusyChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class BlockScope(Action onDispose) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                onDispose();
            }
        }
    }
}
/// <param name="StartDelayRemaining">Time left of the start countdown; zero once running.</param>
/// <param name="CurrentActionIndex">Zero-based index of the action being executed, if any.</param>
public sealed record SequenceProgress(
    long CompletedSequences,
    long ExecutedActions,
    long PhysicalClicks,
    TimeSpan Elapsed,
    TimeSpan StartDelayRemaining,
    int? CurrentActionIndex,
    SequenceEndReason EndReason)
{
    public static readonly SequenceProgress Empty = new(0, 0, 0, TimeSpan.Zero, TimeSpan.Zero, null, SequenceEndReason.None);
}

public interface ISequenceEngine : IDisposable
{
    AutomationState State { get; }

    string? LastError { get; }

    /// <summary>Raised on a background thread; subscribers must marshal to their own context.</summary>
    event EventHandler<AutomationStateChangedEventArgs>? StateChanged;

    /// <summary>
    /// Starts a run from an immutable snapshot. The returned task completes when the run ends and never faults;
    /// failures are reported through <see cref="State"/> and <see cref="LastError"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The settings are invalid.</exception>
    /// <exception cref="InvalidOperationException">An automation session is already active.</exception>
    Task StartAsync(SequenceRunSettings settings);

    bool Pause();

    bool Resume();

    bool Stop();

    SequenceProgress GetProgress();
}

/// <summary>Lets the user see where a position is without clicking or moving the cursor.</summary>
public interface IPositionPreview
{
    Task ShowAsync(ScreenPoint position, CancellationToken cancellationToken = default);
}
