using AutoClicker.Core.Automation;

namespace AutoClicker.Application.Automation;

/// <summary>Low-level mouse input. Implementations must use physical virtual-screen pixel coordinates.</summary>
public interface IMouseInput
{
    ScreenPoint GetCursorPosition();

    void MoveTo(ScreenPoint position);

    void ButtonDown(MouseButton button);

    void ButtonUp(MouseButton button);
}

public interface IScreenInfo
{
    ScreenBounds GetVirtualScreenBounds();
}

/// <summary>Monotonic time source and delay used for scheduling clicks. Replaceable for deterministic tests.</summary>
public interface IAutomationClock
{
    TimeSpan Elapsed { get; }

    Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken);

    /// <summary>Requests the finest practical timer resolution until the returned scope is disposed.</summary>
    IDisposable EnterHighResolution();
}

public interface IPositionPicker
{
    /// <returns>The picked physical screen position, or <see langword="null"/> if the user cancelled.</returns>
    Task<ScreenPoint?> PickAsync(CancellationToken cancellationToken = default);
}

public sealed class MouseInputException(string message, Exception? innerException = null) : Exception(message, innerException);

public sealed class AutomationStateChangedEventArgs(AutomationState previous, AutomationState current, string? errorMessage) : EventArgs
{
    public AutomationState Previous { get; } = previous;

    public AutomationState Current { get; } = current;

    public string? ErrorMessage { get; } = errorMessage;
}

public interface IAutoClickEngine : IDisposable
{
    AutomationState State { get; }

    string? LastError { get; }

    /// <summary>Raised on a background thread; subscribers must marshal to their own context.</summary>
    event EventHandler<AutomationStateChangedEventArgs>? StateChanged;

    /// <summary>
    /// Starts a session. The returned task completes when the session ends (completed, stopped or failed)
    /// and does not fault; failures are reported through <see cref="State"/> and <see cref="LastError"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">A session is already active.</exception>
    Task StartAsync(ClickSettings settings);

    bool Pause();

    bool Resume();

    bool Stop();

    ClickStatistics GetStatistics();
}
