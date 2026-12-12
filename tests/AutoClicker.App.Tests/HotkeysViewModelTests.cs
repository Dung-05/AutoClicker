using AutoClicker.App.ViewModels;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Enums;
using AutoClicker.Core.Hotkeys;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.App.Tests;

public sealed class HotkeysViewModelTests
{
    private sealed class Registrar : IHotkeyRegistrar
    {
        public HashSet<HotkeyBinding> Taken { get; } = [];

        public event EventHandler<int>? HotkeyPressed
        {
            add { }
            remove { }
        }

        public HotkeyRegistrationResult Register(int id, HotkeyBinding binding) =>
            Taken.Contains(binding) ? new(false, HotkeyRegistrationFailure.AlreadyRegistered, 1409) : HotkeyRegistrationResult.Ok;

        public bool Unregister(int id) => true;

        public void Dispose()
        {
        }
    }

    private sealed class Controller : IAutomationController
    {
        public bool IsEmergencyStopInProgress => false;

        public event EventHandler<AutomationNotice>? NoticePublished
        {
            add { }
            remove { }
        }

        public ControlOutcome ToggleStartStop() => ControlOutcome.NothingActive;

        public ControlOutcome TogglePauseResume() => ControlOutcome.NothingActive;

        public Task<AutomationNotice> EmergencyStopAsync() => Task.FromResult(new AutomationNotice(ControlOutcome.EmergencyStopped));
    }

    private static (HotkeysViewModel Vm, HotkeyManager Manager, Registrar Registrar, LocalizationService Localization) Create()
    {
        var registrar = new Registrar();
        var manager = new HotkeyManager(registrar, new Controller(), NullLogger<HotkeyManager>.Instance);
        manager.Initialize();
        var localization = new LocalizationService();
        return (new HotkeysViewModel(manager, localization), manager, registrar, localization);
    }

    private static HotkeyRowViewModel Row(HotkeysViewModel vm, HotkeyAction action) => vm.Rows.Single(row => row.Action == action);

    [Fact]
    public void ShowsDefaultsAndLeavesOtherHotkeysUnassigned()
    {
        var (vm, _, _, _) = Create();

        Assert.Equal("=", Row(vm, HotkeyAction.StartStop).BindingText);
        Assert.Equal("F9", Row(vm, HotkeyAction.EmergencyStop).BindingText);
        Assert.False(Row(vm, HotkeyAction.PauseResume).HasBinding);
        Assert.False(Row(vm, HotkeyAction.EmergencyStop).CanClear);
    }

    [Fact]
    public void Capture_AssignsTheRecordedShortcut_AndRestoresRegistrations()
    {
        var (vm, manager, _, _) = Create();
        var row = Row(vm, HotkeyAction.PauseResume);

        row.EditCommand.Execute(null);
        Assert.True(row.IsCapturing);
        Assert.Equal(HotkeyStatus.Suspended, manager.Get(HotkeyAction.StartStop).Status);

        row.CaptureCommand.Execute(HotkeyCapture.Process(0x74, HotkeyModifiers.Control));

        Assert.False(row.IsCapturing);
        Assert.Equal("Ctrl + F5", row.BindingText);
        Assert.Equal(HotkeyStatus.Registered, manager.Get(HotkeyAction.StartStop).Status);
    }

    [Fact]
    public void Capture_Duplicate_ShowsAnErrorAndKeepsTheOldValue()
    {
        var (vm, _, _, _) = Create();
        var row = Row(vm, HotkeyAction.PauseResume);
        row.EditCommand.Execute(null);

        row.CaptureCommand.Execute(HotkeyCapture.Process(0xBB, HotkeyModifiers.None));

        Assert.True(row.HasMessage);
        Assert.False(row.IsWarning);
        Assert.False(row.HasBinding);
    }

    [Fact]
    public void Capture_Rejected_ShowsReasonAndStaysInCaptureMode()
    {
        var (vm, _, _, _) = Create();
        var row = Row(vm, HotkeyAction.PauseResume);
        row.EditCommand.Execute(null);

        row.CaptureCommand.Execute(HotkeyCapture.Process(0x20, HotkeyModifiers.None));

        Assert.True(row.IsCapturing);
        Assert.True(row.HasMessage);
    }

    [Fact]
    public void Capture_Escape_CancelsAndRestoresRegistrations()
    {
        var (vm, manager, _, _) = Create();
        var row = Row(vm, HotkeyAction.StartStop);
        row.EditCommand.Execute(null);

        row.CaptureCommand.Execute(HotkeyCapture.Process(0x1B, HotkeyModifiers.None));

        Assert.False(row.IsCapturing);
        Assert.Equal(HotkeyStatus.Registered, manager.Get(HotkeyAction.StartStop).Status);
    }

    [Fact]
    public void RegistrationFailure_IsShownWithRetry()
    {
        var registrar = new Registrar();
        registrar.Taken.Add(new HotkeyBinding(HotkeyModifiers.None, HotkeyDefaults.VkF9));
        var manager = new HotkeyManager(registrar, new Controller(), NullLogger<HotkeyManager>.Instance);
        manager.Initialize();
        var vm = new HotkeysViewModel(manager, new LocalizationService());
        var row = Row(vm, HotkeyAction.EmergencyStop);

        Assert.True(row.IsFailed);
        Assert.True(row.HasMessage);

        registrar.Taken.Clear();
        row.RetryCommand.Execute(null);
        Assert.True(row.IsActive);
    }

    [Fact]
    public void ResetDefaults_RestoresTheDefaultShortcuts()
    {
        var (vm, _, _, _) = Create();
        var row = Row(vm, HotkeyAction.StartStop);
        row.EditCommand.Execute(null);
        row.CaptureCommand.Execute(HotkeyCapture.Process(0x74, HotkeyModifiers.Control));

        vm.ResetDefaultsCommand.Execute(null);

        Assert.Equal("=", row.BindingText);
    }

    [Fact]
    public void SwitchingLanguage_RelocalizesTheRows()
    {
        var (vm, _, _, localization) = Create();
        var english = Row(vm, HotkeyAction.StartStop).Name;

        localization.SetLanguage(AppLanguage.Vietnamese);

        Assert.NotEqual(english, Row(vm, HotkeyAction.StartStop).Name);
    }
}
