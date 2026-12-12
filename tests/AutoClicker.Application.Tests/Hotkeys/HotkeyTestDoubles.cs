using AutoClicker.Application.Hotkeys;
using AutoClicker.Core.Hotkeys;

namespace AutoClicker.Application.Tests.Hotkeys;

/// <summary>Mock of the Windows hotkey API. Never registers anything on the real desktop.</summary>
internal sealed class FakeHotkeyRegistrar : IHotkeyRegistrar
{
    private readonly object _lock = new();
    private readonly Dictionary<int, HotkeyBinding> _registered = [];

    /// <summary>Combinations that another application "owns".</summary>
    public HashSet<HotkeyBinding> Taken { get; } = [];

    public bool Unavailable { get; set; }

    public bool Disposed { get; private set; }

    public int RegisterCalls { get; private set; }

    public int UnregisterCalls { get; private set; }

    public IReadOnlyDictionary<int, HotkeyBinding> Registered
    {
        get { lock (_lock) { return new Dictionary<int, HotkeyBinding>(_registered); } }
    }

    public event EventHandler<int>? HotkeyPressed;

    public HotkeyRegistrationResult Register(int id, HotkeyBinding binding)
    {
        lock (_lock)
        {
            RegisterCalls++;
            if (Unavailable)
            {
                return new HotkeyRegistrationResult(false, HotkeyRegistrationFailure.Unavailable, 5);
            }

            if (Taken.Contains(binding) || _registered.ContainsValue(binding))
            {
                return new HotkeyRegistrationResult(false, HotkeyRegistrationFailure.AlreadyRegistered, 1409);
            }

            _registered[id] = binding;
            return HotkeyRegistrationResult.Ok;
        }
    }

    public bool Unregister(int id)
    {
        lock (_lock)
        {
            UnregisterCalls++;
            return _registered.Remove(id);
        }
    }

    /// <summary>Simulates WM_HOTKEY for a registered binding, as Windows would deliver it.</summary>
    public bool Press(HotkeyBinding binding)
    {
        int? id;
        lock (_lock)
        {
            id = _registered.Where(pair => pair.Value == binding).Select(pair => (int?)pair.Key).FirstOrDefault();
        }

        if (id is null)
        {
            return false;
        }

        HotkeyPressed?.Invoke(this, id.Value);
        return true;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _registered.Clear();
            Disposed = true;
        }
    }
}

internal sealed class FakeAutomationController : AutoClicker.Application.Automation.IAutomationController
{
    public int StartStopCalls { get; private set; }

    public int PauseCalls { get; private set; }

    public int EmergencyCalls { get; private set; }

    public bool IsEmergencyStopInProgress => false;

    public event EventHandler<AutoClicker.Application.Automation.AutomationNotice>? NoticePublished;

    public AutoClicker.Application.Automation.ControlOutcome ToggleStartStop()
    {
        StartStopCalls++;
        return AutoClicker.Application.Automation.ControlOutcome.DashboardStarted;
    }

    public AutoClicker.Application.Automation.ControlOutcome TogglePauseResume()
    {
        PauseCalls++;
        return AutoClicker.Application.Automation.ControlOutcome.Paused;
    }

    public Task<AutoClicker.Application.Automation.AutomationNotice> EmergencyStopAsync()
    {
        EmergencyCalls++;
        var notice = new AutoClicker.Application.Automation.AutomationNotice(AutoClicker.Application.Automation.ControlOutcome.EmergencyStopped);
        NoticePublished?.Invoke(this, notice);
        return Task.FromResult(notice);
    }
}
