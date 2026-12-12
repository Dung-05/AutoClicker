using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Settings;

namespace AutoClicker.Application.Hotkeys;

public enum HotkeyRegistrationFailure
{
    None,

    /// <summary>Another application (or Windows itself) already owns this combination.</summary>
    AlreadyRegistered,

    /// <summary>Windows does not accept this combination.</summary>
    InvalidCombination,

    /// <summary>Any other failure, for example the hotkey service is not running.</summary>
    Unavailable
}

public readonly record struct HotkeyRegistrationResult(bool Success, HotkeyRegistrationFailure Failure = HotkeyRegistrationFailure.None, int NativeError = 0)
{
    public static HotkeyRegistrationResult Ok { get; } = new(true);
}

/// <summary>Abstraction over the Windows <c>RegisterHotKey</c>/<c>UnregisterHotKey</c> API so it can be mocked.</summary>
public interface IHotkeyRegistrar : IDisposable
{
    /// <summary>Raised with the id of a pressed hotkey, on the registrar's own thread (not the UI thread).</summary>
    event EventHandler<int>? HotkeyPressed;

    HotkeyRegistrationResult Register(int id, HotkeyBinding binding);

    bool Unregister(int id);
}

public enum HotkeyStatus
{
    Unassigned,
    Disabled,
    Registered,
    Failed,

    /// <summary>Temporarily unregistered while the user records a new shortcut.</summary>
    Suspended
}

public enum HotkeyError
{
    None,
    InvalidCombination,
    DuplicateInApplication,
    RegistrationFailed,
    CannotClearEmergencyStop,
    CannotDisableEmergencyStop
}

/// <summary>The outcome of changing a hotkey.</summary>
public sealed record HotkeyOperationResult(
    bool Success,
    HotkeyError Error = HotkeyError.None,
    HotkeyValidationIssue Issue = HotkeyValidationIssue.None,
    HotkeyAction? ConflictsWith = null,
    HotkeyRegistrationFailure Failure = HotkeyRegistrationFailure.None,
    int NativeError = 0,
    bool TypingKeyWarning = false);

/// <summary>An immutable snapshot of one hotkey.</summary>
public sealed record HotkeyEntry(
    HotkeyAction Action,
    HotkeyBinding? Binding,
    bool IsEnabled,
    HotkeyStatus Status,
    HotkeyRegistrationFailure Failure = HotkeyRegistrationFailure.None,
    int NativeError = 0);

public interface IHotkeyManager : IDisposable
{
    IReadOnlyList<HotkeyEntry> Entries { get; }

    /// <summary>Raised after any change; may be raised on any thread.</summary>
    event EventHandler? Changed;

    HotkeyEntry Get(HotkeyAction action);

    /// <summary>Registers the default hotkeys. Failures are reported per entry, never thrown.</summary>
    void Initialize();

    /// <summary>Registers the hotkeys from <paramref name="settings"/>. Failures are reported per entry, never thrown.</summary>
    void Initialize(ApplicationSettings settings);

    HotkeyOperationResult Assign(HotkeyAction action, HotkeyBinding binding);

    HotkeyOperationResult Clear(HotkeyAction action);

    HotkeyOperationResult SetEnabled(HotkeyAction action, bool enabled);

    /// <summary>Restores the default bindings and enables every hotkey, reporting failures per entry.</summary>
    void ResetDefaults();

    /// <summary>Tries again to register a hotkey that failed, for example after the conflicting program was closed.</summary>
    HotkeyOperationResult Retry(HotkeyAction action);

    /// <summary>Unregisters hotkeys so the pressed keys reach the capture box. The emergency stop stays active unless it is the one being edited.</summary>
    void BeginCapture(HotkeyAction editing);

    void EndCapture();
}
