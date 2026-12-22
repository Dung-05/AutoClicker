using AutoClicker.Application.Automation;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Settings;
using Microsoft.Extensions.Logging;

namespace AutoClicker.Application.Hotkeys;

/// <summary>
/// Owns every global hotkey: validation, duplicate detection, registration through <see cref="IHotkeyRegistrar"/>
/// and dispatching presses to <see cref="IAutomationController"/>. All state changes are serialised by one lock;
/// the registrar thread never takes that lock, so a key press cannot deadlock a reconfiguration.
/// </summary>
public sealed class HotkeyManager : IHotkeyManager
{
    private const int IdBase = 0x4C00;
    private const int ProbeId = IdBase + 0x10;

    private static readonly HotkeyAction[] Actions = Enum.GetValues<HotkeyAction>();

    private readonly IHotkeyRegistrar _registrar;
    private readonly IAutomationController _controller;
    private readonly ILogger<HotkeyManager> _logger;
    private readonly SynchronizationContext? _uiContext;
    private readonly Action<HotkeyAction>? _customActionHandler;
    private readonly object _sync = new();
    private readonly Slot[] _slots;
    private readonly int[] _armed = new int[Actions.Length];
    private HotkeyAction? _capturing;
    private bool _captureActive;
    private bool _disposed;

    public HotkeyManager(
        IHotkeyRegistrar registrar,
        IAutomationController controller,
        ILogger<HotkeyManager> logger,
        SynchronizationContext? uiContext = null,
        Action<HotkeyAction>? customActionHandler = null)
    {
        _registrar = registrar;
        _controller = controller;
        _logger = logger;
        _uiContext = uiContext;
        _customActionHandler = customActionHandler;
        _slots = Actions.Select(action => new Slot(action)).ToArray();
        _registrar.HotkeyPressed += OnHotkeyPressed;
    }

    public event EventHandler? Changed;

    public IReadOnlyList<HotkeyEntry> Entries
    {
        get { lock (_sync) { return _slots.Select(Snapshot).ToArray(); } }
    }

    public HotkeyEntry Get(HotkeyAction action)
    {
        lock (_sync) { return Snapshot(_slots[(int)action]); }
    }

    public void Initialize()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            foreach (var slot in _slots)
            {
                slot.Binding = HotkeyDefaults.For(slot.Action);
                slot.Enabled = true;
                Apply(slot);
            }
        }

        RaiseChanged();
    }

    public void Initialize(ApplicationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = settings.NormalizeAndValidate();

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            foreach (var slot in _slots)
            {
                var configured = normalized.Hotkeys[slot.Action];
                slot.Binding = configured.Binding;
                slot.Enabled = configured.Enabled;
                Apply(slot);
            }
        }

        RaiseChanged();
    }

    public HotkeyOperationResult Assign(HotkeyAction action, HotkeyBinding binding)
    {
        HotkeyOperationResult result;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            result = AssignCore(_slots[(int)action], binding);
        }

        RaiseChanged();
        return result;
    }

    public HotkeyOperationResult Clear(HotkeyAction action)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!HotkeyDefaults.CanBeDisabled(action))
            {
                return new HotkeyOperationResult(false, HotkeyError.CannotClearEmergencyStop);
            }

            var slot = _slots[(int)action];
            slot.Binding = null;
            Apply(slot);
        }

        RaiseChanged();
        return new HotkeyOperationResult(true);
    }

    public HotkeyOperationResult SetEnabled(HotkeyAction action, bool enabled)
    {
        HotkeyOperationResult result;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!enabled && !HotkeyDefaults.CanBeDisabled(action))
            {
                return new HotkeyOperationResult(false, HotkeyError.CannotDisableEmergencyStop);
            }

            var slot = _slots[(int)action];
            slot.Enabled = enabled;
            Apply(slot);
            result = ResultOf(slot);
        }

        RaiseChanged();
        return result;
    }

    public void ResetDefaults()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // Release configurable shortcuts first so they cannot block default bindings (including F9),
            // while keeping EmergencyStop armed until F9 is confirmed available.
            foreach (var slot in _slots)
            {
                if (slot.Action == HotkeyAction.EmergencyStop)
                {
                    continue;
                }

                Unregister(slot);
                slot.Binding = HotkeyDefaults.For(slot.Action);
                slot.Enabled = true;
            }

            foreach (var slot in _slots)
            {
                if (slot.Action == HotkeyAction.EmergencyStop)
                {
                    continue;
                }

                Apply(slot);
            }

            ResetEmergencyStopSlot();
        }

        RaiseChanged();
    }

    private void ResetEmergencyStopSlot()
    {
        var emergencySlot = _slots[(int)HotkeyAction.EmergencyStop];
        var defaultEmergency = HotkeyDefaults.For(HotkeyAction.EmergencyStop)
            ?? throw new InvalidOperationException("Emergency Stop must have a default hotkey binding.");

        if (emergencySlot.Registered && emergencySlot.Binding is { } previousBinding)
        {
            if (previousBinding == defaultEmergency && emergencySlot.Enabled)
            {
                return;
            }

            var probe = _registrar.Register(ProbeId, defaultEmergency);
            if (!probe.Success)
            {
                _logger.LogWarning(
                    "Could not reset EmergencyStop to {DefaultBinding} ({Failure}, error {Error}); keeping active binding {PreviousBinding}.",
                    defaultEmergency, probe.Failure, probe.NativeError, previousBinding);
                emergencySlot.Enabled = true;
                emergencySlot.Status = HotkeyStatus.Registered;
                emergencySlot.Failure = HotkeyRegistrationFailure.None;
                emergencySlot.NativeError = 0;
                SetArmed(emergencySlot);
                return;
            }

            _registrar.Unregister(ProbeId);
            Unregister(emergencySlot);
            emergencySlot.Binding = defaultEmergency;
            emergencySlot.Enabled = true;
            Apply(emergencySlot);

            if (emergencySlot.Status == HotkeyStatus.Registered)
            {
                return;
            }

            var newFailure = emergencySlot.Failure;
            var newNativeError = emergencySlot.NativeError;
            var rollback = _registrar.Register(Id(HotkeyAction.EmergencyStop), previousBinding);
            if (rollback.Success)
            {
                _logger.LogWarning(
                    "Resetting EmergencyStop to {DefaultBinding} failed ({NewFailure}, error {NewError}); restored previous binding {PreviousBinding}.",
                    defaultEmergency, newFailure, newNativeError, previousBinding);
                emergencySlot.Binding = previousBinding;
                emergencySlot.Enabled = true;
                emergencySlot.Registered = true;
                emergencySlot.Status = HotkeyStatus.Registered;
                emergencySlot.Failure = HotkeyRegistrationFailure.None;
                emergencySlot.NativeError = 0;
                SetArmed(emergencySlot);
                return;
            }

            _logger.LogError(
                "Critical: Resetting EmergencyStop to {DefaultBinding} failed ({NewFailure}, error {NewError}) and restoring {PreviousBinding} also failed ({RollbackFailure}, error {RollbackError}).",
                defaultEmergency, newFailure, newNativeError, previousBinding, rollback.Failure, rollback.NativeError);
            emergencySlot.Binding = previousBinding;
            emergencySlot.Enabled = true;
            emergencySlot.Registered = false;
            emergencySlot.Status = HotkeyStatus.Failed;
            emergencySlot.Failure = rollback.Failure;
            emergencySlot.NativeError = rollback.NativeError;
            SetArmed(emergencySlot);
            return;
        }

        Unregister(emergencySlot);
        emergencySlot.Binding = defaultEmergency;
        emergencySlot.Enabled = true;
        Apply(emergencySlot);
    }

    public HotkeyOperationResult Retry(HotkeyAction action)
    {
        HotkeyOperationResult result;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var slot = _slots[(int)action];
            Apply(slot);
            result = ResultOf(slot);
        }

        RaiseChanged();
        return result;
    }

    public void BeginCapture(HotkeyAction editing)
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _captureActive = true;
            _capturing = editing;
            foreach (var slot in _slots)
            {
                Apply(slot);
            }
        }

        RaiseChanged();
    }

    public void EndCapture()
    {
        lock (_sync)
        {
            if (_disposed || !_captureActive)
            {
                return;
            }

            _captureActive = false;
            _capturing = null;
            foreach (var slot in _slots)
            {
                if (slot.Status == HotkeyStatus.Suspended)
                {
                    Apply(slot);
                }
            }
        }

        RaiseChanged();
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _registrar.HotkeyPressed -= OnHotkeyPressed;
            foreach (var slot in _slots)
            {
                Unregister(slot);
            }
        }

        _registrar.Dispose();
    }

    private HotkeyOperationResult AssignCore(Slot slot, HotkeyBinding binding)
    {
        var issue = HotkeyKeys.Validate(binding);
        if (issue != HotkeyValidationIssue.None)
        {
            return new HotkeyOperationResult(false, HotkeyError.InvalidCombination, issue);
        }

        var duplicate = _slots.FirstOrDefault(other => other != slot && other.Binding == binding);
        if (duplicate is not null)
        {
            return new HotkeyOperationResult(false, HotkeyError.DuplicateInApplication, ConflictsWith: duplicate.Action);
        }

        var before = slot.Capture();
        Unregister(slot);
        slot.Binding = binding;
        Apply(slot);

        if (slot.Status == HotkeyStatus.Failed)
        {
            var failure = new HotkeyOperationResult(false, HotkeyError.RegistrationFailed, Failure: slot.Failure, NativeError: slot.NativeError);

            // Keep the previous shortcut working rather than leaving the action without one.
            slot.Restore(before);
            if (before.Registered && before.Binding is { } previous)
            {
                slot.Registered = _registrar.Register(Id(slot.Action), previous).Success;
                slot.Status = slot.Registered ? HotkeyStatus.Registered : HotkeyStatus.Failed;
                SetArmed(slot);
            }

            return failure;
        }

        return new HotkeyOperationResult(true, TypingKeyWarning: HotkeyKeys.HasTypingWarning(binding));
    }

    // Registers or unregisters the slot so that it matches its configured binding, enabled flag and capture state.
    private void Apply(Slot slot)
    {
        Unregister(slot);
        slot.Failure = HotkeyRegistrationFailure.None;
        slot.NativeError = 0;

        if (slot.Binding is not { } binding)
        {
            slot.Status = HotkeyStatus.Unassigned;
        }
        else if (!slot.Enabled)
        {
            slot.Status = HotkeyStatus.Disabled;
        }
        else if (_captureActive && (slot.Action != HotkeyAction.EmergencyStop || _capturing == HotkeyAction.EmergencyStop))
        {
            slot.Status = HotkeyStatus.Suspended;
        }
        else
        {
            var result = _registrar.Register(Id(slot.Action), binding);
            slot.Registered = result.Success;
            slot.Status = result.Success ? HotkeyStatus.Registered : HotkeyStatus.Failed;
            slot.Failure = result.Failure;
            slot.NativeError = result.NativeError;
            if (!result.Success)
            {
                _logger.LogWarning(
                    "The {Action} hotkey {Binding} could not be registered ({Failure}, error {Error}).",
                    slot.Action, binding, result.Failure, result.NativeError);
            }
        }

        SetArmed(slot);
    }

    private void Unregister(Slot slot)
    {
        if (slot.Registered)
        {
            _registrar.Unregister(Id(slot.Action));
            slot.Registered = false;
        }

        SetArmed(slot);
    }

    private void SetArmed(Slot slot) => Volatile.Write(ref _armed[(int)slot.Action], slot.Registered ? 1 : 0);

    private HotkeyOperationResult ResultOf(Slot slot) => slot.Status == HotkeyStatus.Failed
        ? new HotkeyOperationResult(false, HotkeyError.RegistrationFailed, Failure: slot.Failure, NativeError: slot.NativeError)
        : new HotkeyOperationResult(true);

    private HotkeyEntry Snapshot(Slot slot) =>
        new(slot.Action, slot.Binding, slot.Enabled, slot.Status, slot.Failure, slot.NativeError);

    private void OnHotkeyPressed(object? sender, int id)
    {
        var index = id - IdBase;
        if (index < 0 || index >= Actions.Length || Volatile.Read(ref _armed[index]) == 0)
        {
            return;
        }

        var action = Actions[index];
        try
        {
            if (action == HotkeyAction.EmergencyStop)
            {
                // Runs on the hotkey thread so the emergency stop never waits for the UI thread.
                _controller.EmergencyStopAsync().ContinueWith(
                    task => _logger.LogError(task.Exception, "The emergency stop failed."),
                    TaskContinuationOptions.OnlyOnFaulted);
                return;
            }

            if (_uiContext is null)
            {
                Dispatch(action);
            }
            else
            {
                _uiContext.Post(_ => Dispatch(action), null);
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Handling the {Action} hotkey failed.", action);
        }
    }

    private void Dispatch(HotkeyAction action)
    {
        try
        {
            if (Volatile.Read(ref _armed[(int)action]) == 0)
            {
                return;
            }

            if (action == HotkeyAction.StartStop)
            {
                _controller.ToggleStartStop();
            }
            else if (action == HotkeyAction.PauseResume)
            {
                _controller.TogglePauseResume();
            }
            else
            {
                _customActionHandler?.Invoke(action);
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Handling the {Action} hotkey failed.", action);
        }
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private static int Id(HotkeyAction action) => IdBase + (int)action;

    private sealed class Slot(HotkeyAction action)
    {
        public HotkeyAction Action { get; } = action;

        public HotkeyBinding? Binding { get; set; }

        public bool Enabled { get; set; } = true;

        public bool Registered { get; set; }

        public HotkeyStatus Status { get; set; } = HotkeyStatus.Unassigned;

        public HotkeyRegistrationFailure Failure { get; set; }

        public int NativeError { get; set; }

        public State Capture() => new(Binding, Registered, Status, Failure, NativeError);

        public void Restore(State state)
        {
            Binding = state.Binding;
            Registered = false;
            Status = state.Status;
            Failure = state.Failure;
            NativeError = state.NativeError;
        }

        public readonly record struct State(HotkeyBinding? Binding, bool Registered, HotkeyStatus Status, HotkeyRegistrationFailure Failure, int NativeError);
    }
}
