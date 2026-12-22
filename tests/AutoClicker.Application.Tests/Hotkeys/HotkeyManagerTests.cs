using AutoClicker.Application.Hotkeys;
using AutoClicker.Core.Enums;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.Application.Tests.Hotkeys;

public sealed class HotkeyManagerTests
{
    private static readonly HotkeyBinding Equals_ = new(HotkeyModifiers.None, 0xBB);
    private static readonly HotkeyBinding F8 = new(HotkeyModifiers.None, 0x77);
    private static readonly HotkeyBinding F9 = new(HotkeyModifiers.None, HotkeyDefaults.VkF9);
    private static readonly HotkeyBinding F12 = new(HotkeyModifiers.None, HotkeyDefaults.VkF12);
    private static readonly HotkeyBinding CtrlF5 = new(HotkeyModifiers.Control, 0x74);
    private static readonly HotkeyBinding CtrlAltF6 = new(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x75);

    private sealed class Fixture : IDisposable
    {
        public FakeHotkeyRegistrar Registrar { get; } = new();

        public FakeAutomationController Controller { get; } = new();

        public HotkeyManager Manager { get; }

        public Fixture(bool initialize = true)
        {
            Manager = new HotkeyManager(Registrar, Controller, NullLogger<HotkeyManager>.Instance);
            if (initialize)
            {
                Manager.Initialize();
            }
        }

        public void Dispose() => Manager.Dispose();
    }

    [Fact]
    public void Initialize_RegistersOnlyTheDefaults()
    {
        using var f = new Fixture();

        Assert.Equal(6, f.Registrar.Registered.Count);
        Assert.Equal(HotkeyStatus.Registered, f.Manager.Get(HotkeyAction.StartStop).Status);
        Assert.Equal(HotkeyStatus.Registered, f.Manager.Get(HotkeyAction.EmergencyStop).Status);
        Assert.Equal(HotkeyStatus.Unassigned, f.Manager.Get(HotkeyAction.PauseResume).Status);
        Assert.Null(f.Manager.Get(HotkeyAction.PauseResume).Binding);
    }

    [Fact]
    public void EqualsKey_StartsAndStops_ThroughTheController()
    {
        using var f = new Fixture();

        Assert.True(f.Registrar.Press(Equals_));

        Assert.Equal(1, f.Controller.StartStopCalls);
        Assert.Equal(0, f.Controller.EmergencyCalls);
    }

    [Fact]
    public void F9_InvokesEmergencyStop()
    {
        using var f = new Fixture();

        Assert.Equal(F9, f.Manager.Get(HotkeyAction.EmergencyStop).Binding);
        Assert.NotEqual(F12, f.Manager.Get(HotkeyAction.EmergencyStop).Binding);
        f.Registrar.Press(F9);

        Assert.Equal(1, f.Controller.EmergencyCalls);
    }

    [Fact]
    public void Hotkeys_DoNotDependOnAnyWindow_SoTheyWorkWhileMinimized()
    {
        // The manager is driven only by registrar callbacks; no window or focus is involved.
        using var f = new Fixture();

        f.Registrar.Press(F9);
        f.Registrar.Press(Equals_);

        Assert.Equal(1, f.Controller.EmergencyCalls);
        Assert.Equal(1, f.Controller.StartStopCalls);
    }

    [Fact]
    public void Assign_PauseHotkey_RegistersAndDispatchesPauseResume()
    {
        using var f = new Fixture();

        var result = f.Manager.Assign(HotkeyAction.PauseResume, CtrlF5);
        f.Registrar.Press(CtrlF5);

        Assert.True(result.Success);
        Assert.Equal(1, f.Controller.PauseCalls);
        Assert.Equal(CtrlF5, f.Manager.Get(HotkeyAction.PauseResume).Binding);
    }

    [Fact]
    public void Assign_ModifierCombination_IsRegistered()
    {
        using var f = new Fixture();

        Assert.True(f.Manager.Assign(HotkeyAction.PauseResume, CtrlAltF6).Success);
        Assert.Contains(CtrlAltF6, f.Registrar.Registered.Values);
    }

    [Fact]
    public void Assign_DuplicateInsideApplication_IsRejectedWithoutTouchingWindows()
    {
        using var f = new Fixture();
        var calls = f.Registrar.RegisterCalls;

        var result = f.Manager.Assign(HotkeyAction.PauseResume, Equals_);

        Assert.False(result.Success);
        Assert.Equal(HotkeyError.DuplicateInApplication, result.Error);
        Assert.Equal(HotkeyAction.StartStop, result.ConflictsWith);
        Assert.Equal(calls, f.Registrar.RegisterCalls);
    }

    [Fact]
    public void Assign_InvalidCombination_IsRejected()
    {
        using var f = new Fixture();

        var result = f.Manager.Assign(HotkeyAction.PauseResume, new HotkeyBinding(HotkeyModifiers.Alt, 0x73));

        Assert.Equal(HotkeyError.InvalidCombination, result.Error);
        Assert.Equal(HotkeyValidationIssue.ReservedByWindows, result.Issue);
    }

    [Fact]
    public void Assign_ComboOwnedByAnotherApp_FailsAndKeepsThePreviousBinding()
    {
        using var f = new Fixture();
        f.Manager.Assign(HotkeyAction.PauseResume, CtrlF5);
        f.Registrar.Taken.Add(CtrlAltF6);

        var result = f.Manager.Assign(HotkeyAction.PauseResume, CtrlAltF6);

        Assert.Equal(HotkeyError.RegistrationFailed, result.Error);
        Assert.Equal(HotkeyRegistrationFailure.AlreadyRegistered, result.Failure);
        Assert.Equal(CtrlF5, f.Manager.Get(HotkeyAction.PauseResume).Binding);
        Assert.Equal(HotkeyStatus.Registered, f.Manager.Get(HotkeyAction.PauseResume).Status);
        Assert.Contains(CtrlF5, f.Registrar.Registered.Values);
    }

    [Fact]
    public void Assign_ReplacesOldRegistration()
    {
        using var f = new Fixture();
        f.Manager.Assign(HotkeyAction.PauseResume, CtrlF5);
        f.Manager.Assign(HotkeyAction.PauseResume, CtrlAltF6);

        Assert.DoesNotContain(CtrlF5, f.Registrar.Registered.Values);
        Assert.Contains(CtrlAltF6, f.Registrar.Registered.Values);
        Assert.Equal(7, f.Registrar.Registered.Count);
    }

    [Fact]
    public void Initialize_WhenDefaultIsTaken_ReportsFailureAndKeepsTheOtherHotkeys()
    {
        var f = new Fixture(initialize: false);
        using var _ = f;
        f.Registrar.Taken.Add(F9);

        f.Manager.Initialize();

        var emergency = f.Manager.Get(HotkeyAction.EmergencyStop);
        Assert.Equal(HotkeyStatus.Failed, emergency.Status);
        Assert.Equal(HotkeyRegistrationFailure.AlreadyRegistered, emergency.Failure);
        Assert.Equal(1409, emergency.NativeError);
        Assert.Equal(HotkeyStatus.Registered, f.Manager.Get(HotkeyAction.StartStop).Status);
    }

    [Fact]
    public void Retry_RegistersOnceTheConflictIsGone()
    {
        var f = new Fixture(initialize: false);
        using var _ = f;
        f.Registrar.Taken.Add(F9);
        f.Manager.Initialize();
        f.Registrar.Taken.Clear();

        var result = f.Manager.Retry(HotkeyAction.EmergencyStop);

        Assert.True(result.Success);
        Assert.Equal(HotkeyStatus.Registered, f.Manager.Get(HotkeyAction.EmergencyStop).Status);
    }

    [Fact]
    public void Initialize_WhenServiceUnavailable_ReportsEveryFailureWithoutThrowing()
    {
        var f = new Fixture(initialize: false);
        using var _ = f;
        f.Registrar.Unavailable = true;

        f.Manager.Initialize();

        Assert.All(
            new[] { HotkeyAction.StartStop, HotkeyAction.EmergencyStop },
            action => Assert.Equal(HotkeyStatus.Failed, f.Manager.Get(action).Status));
    }

    [Fact]
    public void Clear_UnregistersTheHotkey()
    {
        using var f = new Fixture();
        f.Manager.Assign(HotkeyAction.PauseResume, CtrlF5);

        Assert.True(f.Manager.Clear(HotkeyAction.PauseResume).Success);

        Assert.DoesNotContain(CtrlF5, f.Registrar.Registered.Values);
        Assert.Equal(HotkeyStatus.Unassigned, f.Manager.Get(HotkeyAction.PauseResume).Status);
    }

    [Fact]
    public void Disable_UnregistersAndEnable_RegistersAgain()
    {
        using var f = new Fixture();

        f.Manager.SetEnabled(HotkeyAction.StartStop, false);
        Assert.DoesNotContain(Equals_, f.Registrar.Registered.Values);
        Assert.Equal(HotkeyStatus.Disabled, f.Manager.Get(HotkeyAction.StartStop).Status);
        Assert.False(f.Registrar.Press(Equals_));

        f.Manager.SetEnabled(HotkeyAction.StartStop, true);
        Assert.Contains(Equals_, f.Registrar.Registered.Values);
    }

    [Fact]
    public void EmergencyStop_CannotBeClearedOrDisabled()
    {
        using var f = new Fixture();

        Assert.Equal(HotkeyError.CannotClearEmergencyStop, f.Manager.Clear(HotkeyAction.EmergencyStop).Error);
        Assert.Equal(HotkeyError.CannotDisableEmergencyStop, f.Manager.SetEnabled(HotkeyAction.EmergencyStop, false).Error);
        Assert.Contains(F9, f.Registrar.Registered.Values);
    }

    [Fact]
    public void EmergencyStop_CanBeReassigned_AndIsIndependentOfOtherHotkeys()
    {
        using var f = new Fixture();
        f.Manager.Assign(HotkeyAction.PauseResume, CtrlF5);

        Assert.True(f.Manager.Assign(HotkeyAction.EmergencyStop, CtrlAltF6).Success);
        f.Manager.Clear(HotkeyAction.PauseResume);
        f.Manager.SetEnabled(HotkeyAction.StartStop, false);

        f.Registrar.Press(CtrlAltF6);
        Assert.Equal(1, f.Controller.EmergencyCalls);
    }

    [Fact]
    public void ResetDefaults_RestoresBindingsAndEnablesEverything()
    {
        using var f = new Fixture();
        f.Manager.Assign(HotkeyAction.StartStop, CtrlF5);
        f.Manager.Assign(HotkeyAction.PauseResume, CtrlAltF6);
        f.Manager.SetEnabled(HotkeyAction.StartStop, false);

        f.Manager.ResetDefaults();

        Assert.Equal(Equals_, f.Manager.Get(HotkeyAction.StartStop).Binding);
        Assert.True(f.Manager.Get(HotkeyAction.StartStop).IsEnabled);
        Assert.Null(f.Manager.Get(HotkeyAction.PauseResume).Binding);
        Assert.Equal(6, f.Registrar.Registered.Count);
    }

    [Fact]
    public void Capture_SuspendsConfigurableHotkeys_ButKeepsEmergencyStop()
    {
        using var f = new Fixture();

        f.Manager.BeginCapture(HotkeyAction.StartStop);

        Assert.False(f.Registrar.Press(Equals_));
        Assert.True(f.Registrar.Press(F9));
        Assert.Equal(HotkeyStatus.Suspended, f.Manager.Get(HotkeyAction.StartStop).Status);

        f.Manager.EndCapture();

        Assert.True(f.Registrar.Press(Equals_));
        Assert.Equal(HotkeyStatus.Registered, f.Manager.Get(HotkeyAction.StartStop).Status);
    }

    [Fact]
    public void Capture_OfEmergencyStop_SuspendsItSoItsKeyReachesTheCaptureBox()
    {
        using var f = new Fixture();

        f.Manager.BeginCapture(HotkeyAction.EmergencyStop);
        Assert.False(f.Registrar.Press(F9));

        f.Manager.EndCapture();
        Assert.True(f.Registrar.Press(F9));
    }

    [Fact]
    public void Changed_IsRaisedForConfigurationChanges()
    {
        using var f = new Fixture();
        var raised = 0;
        f.Manager.Changed += (_, _) => raised++;

        f.Manager.Assign(HotkeyAction.PauseResume, CtrlF5);

        Assert.True(raised > 0);
    }

    [Fact]
    public void Dispose_UnregistersEverythingAndStopsListening()
    {
        var f = new Fixture();

        f.Manager.Dispose();

        Assert.Empty(f.Registrar.Registered);
        Assert.True(f.Registrar.Disposed);
        Assert.False(f.Registrar.Press(F9));
        Assert.Equal(0, f.Controller.EmergencyCalls);
    }

    [Fact]
    public void Dispose_CanBeCalledTwice()
    {
        var f = new Fixture();
        f.Manager.Dispose();

        f.Manager.Dispose();
    }

    [Fact]
    public void Initialize_WithCustomSettings_PreservesCustomHotkeysWithoutOverwritingWithDefaults()
    {
        var f = new Fixture(initialize: false);
        using var _ = f;
        var settings = new ApplicationSettings
        {
            Theme = AppTheme.Dark,
            Language = AppLanguage.Vietnamese,
            Hotkeys = new Dictionary<HotkeyAction, HotkeySetting>
            {
                [HotkeyAction.StartStop] = new(CtrlF5, Enabled: false),
                [HotkeyAction.PauseResume] = new(CtrlAltF6, Enabled: true),
                [HotkeyAction.EmergencyStop] = new(F12, Enabled: true)
            }
        };

        f.Manager.Initialize(settings);

        Assert.Equal(CtrlF5, f.Manager.Get(HotkeyAction.StartStop).Binding);
        Assert.False(f.Manager.Get(HotkeyAction.StartStop).IsEnabled);
        Assert.Equal(CtrlAltF6, f.Manager.Get(HotkeyAction.PauseResume).Binding);
        Assert.Equal(F12, f.Manager.Get(HotkeyAction.EmergencyStop).Binding);
        Assert.True(f.Manager.Get(HotkeyAction.EmergencyStop).IsEnabled);
    }

    [Fact]
    public void Assign_DuplicateWithDefaultF9_RejectsWithDuplicateInApplication()
    {
        using var f = new Fixture();

        var result = f.Manager.Assign(HotkeyAction.PauseResume, F9);

        Assert.False(result.Success);
        Assert.Equal(HotkeyError.DuplicateInApplication, result.Error);
        Assert.Equal(HotkeyAction.EmergencyStop, result.ConflictsWith);
    }

    [Fact]
    public void ResetDefaults_FromF8_WhenF9Succeeds_SwitchesEmergencyStopToF9()
    {
        using var f = new Fixture();
        Assert.True(f.Manager.Assign(HotkeyAction.EmergencyStop, F8).Success);

        f.Manager.ResetDefaults();

        Assert.Equal(F9, f.Manager.Get(HotkeyAction.EmergencyStop).Binding);
        Assert.Equal(HotkeyStatus.Registered, f.Manager.Get(HotkeyAction.EmergencyStop).Status);
        Assert.False(f.Registrar.Press(F8));
        Assert.True(f.Registrar.Press(F9));
        Assert.Equal(1, f.Controller.EmergencyCalls);
    }

    [Fact]
    public void ResetDefaults_FromF8_WhenF9Fails_PreservesF8AndKeepsItOperational()
    {
        using var f = new Fixture();
        Assert.True(f.Manager.Assign(HotkeyAction.EmergencyStop, F8).Success);
        f.Registrar.Taken.Add(F9);

        f.Manager.ResetDefaults();

        var emergency = f.Manager.Get(HotkeyAction.EmergencyStop);
        Assert.Equal(F8, emergency.Binding);
        Assert.Equal(HotkeyStatus.Registered, emergency.Status);
        Assert.True(f.Registrar.Press(F8));
        Assert.Equal(1, f.Controller.EmergencyCalls);
    }

    [Fact]
    public void ResetDefaults_FromF8_WhenF9FailsAfterProbeAndRollbackSucceeds_RestoresF8()
    {
        var registrar = new StagedFailureRegistrar(F9, failF9AfterProbe: true, failRollbackToF8: false);
        var controller = new FakeAutomationController();
        using var manager = new HotkeyManager(registrar, controller, NullLogger<HotkeyManager>.Instance);
        manager.Initialize();
        Assert.True(manager.Assign(HotkeyAction.EmergencyStop, F8).Success);
        registrar.Armed = true;

        manager.ResetDefaults();

        var emergency = manager.Get(HotkeyAction.EmergencyStop);
        Assert.Equal(F8, emergency.Binding);
        Assert.Equal(HotkeyStatus.Registered, emergency.Status);
        Assert.Contains(F8, registrar.Registered.Values);
    }

    [Fact]
    public void ResetDefaults_FromF8_WhenF9AndRollbackBothFail_ReportsFailedEmergencyStop()
    {
        var registrar = new StagedFailureRegistrar(F9, failF9AfterProbe: true, failRollbackToF8: true);
        var controller = new FakeAutomationController();
        using var manager = new HotkeyManager(registrar, controller, NullLogger<HotkeyManager>.Instance);
        manager.Initialize();
        Assert.True(manager.Assign(HotkeyAction.EmergencyStop, F8).Success);
        registrar.Armed = true;

        manager.ResetDefaults();

        var emergency = manager.Get(HotkeyAction.EmergencyStop);
        Assert.Equal(HotkeyStatus.Failed, emergency.Status);
        Assert.Equal(HotkeyRegistrationFailure.Unavailable, emergency.Failure);
        Assert.DoesNotContain(F8, registrar.Registered.Values);
        Assert.DoesNotContain(F9, registrar.Registered.Values);
    }

    [Fact]
    public void CustomActionHandler_DispatchesNewHotkeyActions()
    {
        var dispatched = new List<HotkeyAction>();
        var registrar = new FakeHotkeyRegistrar();
        var controller = new FakeAutomationController();
        using var manager = new HotkeyManager(
            registrar,
            controller,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<HotkeyManager>.Instance,
            customActionHandler: dispatched.Add);

        manager.Initialize();

        Assert.True(registrar.Press(HotkeyDefaults.For(HotkeyAction.MacroPlaybackStartStop)!.Value));
        Assert.True(registrar.Press(HotkeyDefaults.For(HotkeyAction.MacroPlaybackPauseResume)!.Value));
        Assert.True(registrar.Press(HotkeyDefaults.For(HotkeyAction.MacroRecordingToggle)!.Value));
        Assert.True(registrar.Press(HotkeyDefaults.For(HotkeyAction.OverlayShowHide)!.Value));

        Assert.Equal(
            [
                HotkeyAction.MacroPlaybackStartStop,
                HotkeyAction.MacroPlaybackPauseResume,
                HotkeyAction.MacroRecordingToggle,
                HotkeyAction.OverlayShowHide
            ],
            dispatched);
    }

    private sealed class StagedFailureRegistrar(HotkeyBinding f9, bool failF9AfterProbe, bool failRollbackToF8) : IHotkeyRegistrar
    {
        private int _f9Attempts;

        public bool Armed { get; set; }

        public Dictionary<int, HotkeyBinding> Registered { get; } = [];

        public event EventHandler<int>? HotkeyPressed
        {
            add { }
            remove { }
        }

        public HotkeyRegistrationResult Register(int id, HotkeyBinding binding)
        {
            if (Armed && binding == f9)
            {
                _f9Attempts++;
                if (failF9AfterProbe && _f9Attempts >= 2)
                {
                    return new HotkeyRegistrationResult(false, HotkeyRegistrationFailure.AlreadyRegistered, 1409);
                }
            }

            if (Armed && binding == F8 && failRollbackToF8 && _f9Attempts >= 2)
            {
                return new HotkeyRegistrationResult(false, HotkeyRegistrationFailure.Unavailable, 1409);
            }

            Registered[id] = binding;
            return HotkeyRegistrationResult.Ok;
        }

        public bool Unregister(int id) => Registered.Remove(id);

        public void Dispose() => Registered.Clear();
    }
}
