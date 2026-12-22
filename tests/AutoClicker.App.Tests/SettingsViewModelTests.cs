using System.IO;
using System.IO.Packaging;
using System.Text;
using System.Windows;
using AutoClicker.App.Services;
using AutoClicker.App.ViewModels;
using AutoClicker.App.Views;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Application.Localization;
using AutoClicker.Application.Storage;
using AutoClicker.Core.Enums;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Settings;
using AutoClicker.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.App.Tests;

[Collection("WpfApplication")]
public sealed class SettingsViewModelTests : IDisposable
{
    private static readonly HotkeyBinding CtrlF5 = new(HotkeyModifiers.Control, 0x74);
    private static readonly HotkeyBinding CtrlAltF6 = new(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x75);
    private static readonly HotkeyBinding F9 = new(HotkeyModifiers.None, HotkeyDefaults.VkF9);

    private readonly string _tempDir;

    public SettingsViewModelTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerSettingsVmTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class TestPathProvider(string dataDirectory) : IStoragePathProvider
    {
        public bool IsPortable => false;

        public string DataDirectory => dataDirectory;

        public string GetDatabasePath() => Path.Combine(dataDirectory, "autoclicker.db");
    }

    private sealed class FakeThemeService : IThemeService
    {
        public AppTheme CurrentTheme { get; private set; } = AppTheme.Light;

        public event EventHandler? ThemeChanged;

        public void SetTheme(AppTheme theme)
        {
            if (CurrentTheme == theme)
            {
                return;
            }

            CurrentTheme = theme;
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class FakeRegistrar : IHotkeyRegistrar
    {
        public HashSet<HotkeyBinding> Taken { get; } = [];

        public event EventHandler<int>? HotkeyPressed
        {
            add { }
            remove { }
        }

        public HotkeyRegistrationResult Register(int id, HotkeyBinding binding) =>
            Taken.Contains(binding)
                ? new(false, HotkeyRegistrationFailure.AlreadyRegistered, 1409)
                : HotkeyRegistrationResult.Ok;

        public bool Unregister(int id) => true;

        public void Dispose() { }
    }

    private sealed class FakeController : IAutomationController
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

    private sealed class FailingSaveStore(string settingsPath, IOException saveError) : ISettingsStore
    {
        public string SettingsPath => settingsPath;

        public ApplicationSettings Load() => ApplicationSettings.CreateDefault();

        public void Save(ApplicationSettings settings) => throw saveError;
    }

    private static (
        SettingsViewModel ViewModel,
        ApplicationSettingsCoordinator Coordinator,
        FakeThemeService Theme,
        LocalizationService Localization,
        HotkeyManager Manager,
        FakeRegistrar Registrar,
        JsonSettingsStore Store) Create(string dataDir)
    {
        var store = new JsonSettingsStore(new TestPathProvider(dataDir));
        var theme = new FakeThemeService();
        var localization = new LocalizationService();
        var registrar = new FakeRegistrar();
        var manager = new HotkeyManager(registrar, new FakeController(), NullLogger<HotkeyManager>.Instance);
        var coordinator = new ApplicationSettingsCoordinator(store, theme, localization, manager, NullLogger<ApplicationSettingsCoordinator>.Instance);
        coordinator.Initialize();
        var hotkeysVm = new HotkeysViewModel(manager, localization);
        var settingsVm = new SettingsViewModel(theme, localization, hotkeysVm, coordinator);
        return (settingsVm, coordinator, theme, localization, manager, registrar, store);
    }

    private static HotkeyRowViewModel Row(SettingsViewModel vm, HotkeyAction action) =>
        vm.Hotkeys.Rows.Single(r => r.Action == action);

    [Fact]
    public void Initialization_ReflectsDefaultsAndProtectsF9EmergencyStop()
    {
        var (vm, coordinator, _, _, manager, _, _) = Create(Path.Combine(_tempDir, "init"));
        using var _ = vm;
        using var __ = coordinator;
        using var ___ = manager;

        Assert.Equal(AppTheme.Light, vm.SelectedTheme);
        Assert.Equal(AppLanguage.English, vm.SelectedLanguage);
        Assert.False(vm.HasPersistenceError);
        Assert.Equal("F9", Row(vm, HotkeyAction.EmergencyStop).BindingText);
        Assert.False(Row(vm, HotkeyAction.EmergencyStop).CanToggleEnabled);
        Assert.False(Row(vm, HotkeyAction.EmergencyStop).CanClear);
        Assert.True(Row(vm, HotkeyAction.EmergencyStop).IsEnabled);

        Row(vm, HotkeyAction.EmergencyStop).ClearCommand.Execute(null);
        Assert.Equal("F9", Row(vm, HotkeyAction.EmergencyStop).BindingText);
    }

    [Fact]
    public async Task SelectingThemeAndLanguage_UpdatesServicesCoordinatorAndVisibleLabels()
    {
        var (vm, coordinator, theme, localization, manager, _, store) = Create(Path.Combine(_tempDir, "theme-lang"));
        using var _ = vm;
        using var __ = coordinator;
        using var ___ = manager;

        var changedProperties = new List<string?>();
        vm.PropertyChanged += (_, e) => changedProperties.Add(e.PropertyName);

        vm.SelectedTheme = AppTheme.Dark;
        vm.SelectedLanguage = AppLanguage.Vietnamese;
        await coordinator.FlushAsync();

        Assert.Equal(AppTheme.Dark, theme.CurrentTheme);
        Assert.Equal(AppLanguage.Vietnamese, localization.CurrentLanguage);
        Assert.Equal(AppTheme.Dark, coordinator.CurrentSettings.Theme);
        Assert.Equal(AppLanguage.Vietnamese, coordinator.CurrentSettings.Language);
        Assert.Equal("Giao diện", vm["Settings.Section.Appearance"]);
        Assert.Equal("Tối", vm.ThemeOptions.Single(o => o.Value == AppTheme.Dark).DisplayName);
        Assert.Contains("Item[]", changedProperties);

        var persisted = store.Load();
        Assert.Equal(AppTheme.Dark, persisted.Theme);
        Assert.Equal(AppLanguage.Vietnamese, persisted.Language);
    }

    [Fact]
    public async Task HotkeyAssignment_ValidPersists_AndFailedOrDuplicateDoesNotPersist()
    {
        var (vm, coordinator, _, _, manager, registrar, store) = Create(Path.Combine(_tempDir, "hotkeys"));
        using var _ = vm;
        using var __ = coordinator;
        using var ___ = manager;

        var pauseRow = Row(vm, HotkeyAction.PauseResume);
        pauseRow.EditCommand.Execute(null);
        pauseRow.CaptureCommand.Execute(HotkeyCapture.Process(CtrlF5.VirtualKey, CtrlF5.Modifiers));
        await coordinator.FlushAsync();

        Assert.Equal("Ctrl + F5", pauseRow.BindingText);
        Assert.Equal(CtrlF5, store.Load().Hotkeys[HotkeyAction.PauseResume].Binding);

        // Duplicate with StartStop ('=')
        pauseRow.EditCommand.Execute(null);
        pauseRow.CaptureCommand.Execute(HotkeyCapture.Process(HotkeyDefaults.VkOemPlus, HotkeyModifiers.None));
        await coordinator.FlushAsync();

        Assert.True(pauseRow.HasMessage);
        Assert.Equal("Ctrl + F5", pauseRow.BindingText);
        Assert.Equal(CtrlF5, store.Load().Hotkeys[HotkeyAction.PauseResume].Binding);

        // Windows registration failure
        registrar.Taken.Add(CtrlAltF6);
        pauseRow.EditCommand.Execute(null);
        pauseRow.CaptureCommand.Execute(HotkeyCapture.Process(CtrlAltF6.VirtualKey, CtrlAltF6.Modifiers));
        await coordinator.FlushAsync();

        Assert.True(pauseRow.HasMessage);
        Assert.Equal("Ctrl + F5", pauseRow.BindingText);
        Assert.Equal(CtrlF5, store.Load().Hotkeys[HotkeyAction.PauseResume].Binding);
    }

    [Fact]
    public async Task StartupLoadFailure_IsSurfacedInSettingsViewModelWithoutExposingFilePaths()
    {
        var dataDir = Path.Combine(_tempDir, "load-fail");
        Directory.CreateDirectory(dataDir);
        File.WriteAllText(Path.Combine(dataDir, JsonSettingsStore.SettingsFileName), "{bad", Encoding.UTF8);

        var (vm, coordinator, _, localization, manager, _, _) = Create(dataDir);
        using var _ = vm;
        using var __ = coordinator;
        using var ___ = manager;

        Assert.True(vm.HasPersistenceError);
        Assert.Contains("load", vm.PersistenceErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(dataDir, vm.PersistenceErrorMessage, StringComparison.OrdinalIgnoreCase);

        localization.SetLanguage(AppLanguage.Vietnamese);
        Assert.Contains("tải", vm.PersistenceErrorMessage, StringComparison.OrdinalIgnoreCase);
        await coordinator.FlushAsync();
    }

    [Fact]
    public async Task SaveFailure_IsSurfacedInSettingsViewModel()
    {
        var theme = new FakeThemeService();
        var localization = new LocalizationService();
        var registrar = new FakeRegistrar();
        using var manager = new HotkeyManager(registrar, new FakeController(), NullLogger<HotkeyManager>.Instance);
        var secretPath = Path.Combine(_tempDir, "secret-dir", "settings.json");
        var store = new FailingSaveStore(secretPath, new IOException("Disk full."));
        using var coordinator = new ApplicationSettingsCoordinator(store, theme, localization, manager, NullLogger<ApplicationSettingsCoordinator>.Instance);
        coordinator.Initialize();
        using var hotkeysVm = new HotkeysViewModel(manager, localization);
        using var vm = new SettingsViewModel(theme, localization, hotkeysVm, coordinator);

        vm.SelectedTheme = AppTheme.Dark;
        await coordinator.FlushAsync();

        Assert.True(vm.HasPersistenceError);
        Assert.Contains("save", vm.PersistenceErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(secretPath, vm.PersistenceErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Dispose_UnsubscribesFromEventsAndCancelsCapture()
    {
        var (vm, coordinator, theme, localization, manager, _, _) = Create(Path.Combine(_tempDir, "dispose"));
        using var _ = coordinator;
        using var __ = manager;

        Row(vm, HotkeyAction.PauseResume).EditCommand.Execute(null);
        Assert.True(vm.Hotkeys.IsCapturing);

        vm.Dispose();

        Assert.False(vm.Hotkeys.IsCapturing);
        theme.SetTheme(AppTheme.Dark);
        localization.SetLanguage(AppLanguage.Vietnamese);

        Assert.Equal(AppTheme.Light, vm.SelectedTheme);
        Assert.Equal(AppLanguage.English, vm.SelectedLanguage);
    }

    [Fact]
    public async Task RevisitingSettingsViewModel_PreservesCustomSettings()
    {
        var dataDir = Path.Combine(_tempDir, "revisit");
        var (vm1, coordinator, theme, localization, manager, _, _) = Create(dataDir);
        using var _ = coordinator;
        using var __ = manager;

        vm1.SelectedTheme = AppTheme.Dark;
        vm1.SelectedLanguage = AppLanguage.Vietnamese;
        var pauseRow = Row(vm1, HotkeyAction.PauseResume);
        pauseRow.EditCommand.Execute(null);
        pauseRow.CaptureCommand.Execute(HotkeyCapture.Process(CtrlF5.VirtualKey, CtrlF5.Modifiers));
        await coordinator.FlushAsync();
        vm1.Dispose();

        using var hotkeysVm2 = new HotkeysViewModel(manager, localization);
        using var vm2 = new SettingsViewModel(theme, localization, hotkeysVm2, coordinator);

        Assert.Equal(AppTheme.Dark, vm2.SelectedTheme);
        Assert.Equal(AppLanguage.Vietnamese, vm2.SelectedLanguage);
        Assert.Equal("Ctrl + F5", Row(vm2, HotkeyAction.PauseResume).BindingText);
        Assert.Equal("F9", Row(vm2, HotkeyAction.EmergencyStop).BindingText);
    }

    [Fact]
    public async Task Reset_CancelDoesNotChangeSettings_AndConfirmResetsAndPersists()
    {
        var dataDir = Path.Combine(_tempDir, "reset-confirm");
        var (vm, coordinator, theme, localization, manager, _, store) = Create(dataDir);
        using var _ = vm;
        using var __ = coordinator;
        using var ___ = manager;

        vm.SelectedTheme = AppTheme.Dark;
        vm.SelectedLanguage = AppLanguage.Vietnamese;
        var startRow = Row(vm, HotkeyAction.StartStop);
        startRow.EditCommand.Execute(null);
        startRow.CaptureCommand.Execute(HotkeyCapture.Process(CtrlF5.VirtualKey, CtrlF5.Modifiers));
        await coordinator.FlushAsync();

        // Request then Cancel
        vm.RequestResetCommand.Execute(null);
        Assert.True(vm.IsResetConfirmationVisible);
        Assert.True(vm.ConfirmResetCommand.CanExecute(null));
        vm.CancelResetCommand.Execute(null);

        Assert.False(vm.IsResetConfirmationVisible);
        Assert.False(vm.ConfirmResetCommand.CanExecute(null));
        Assert.Equal(AppTheme.Dark, vm.SelectedTheme);
        Assert.Equal(AppLanguage.Vietnamese, vm.SelectedLanguage);
        Assert.Equal("Ctrl + F5", startRow.BindingText);

        // Request then Confirm
        vm.RequestResetCommand.Execute(null);
        await vm.ConfirmResetAsync();
        // Repeated confirmation after completion is a safe no-op
        await vm.ConfirmResetAsync();

        Assert.False(vm.IsResetConfirmationVisible);
        Assert.True(vm.HasResetStatus);
        Assert.False(vm.IsResetStatusError);
        Assert.Equal(AppTheme.Light, vm.SelectedTheme);
        Assert.Equal(AppTheme.Light, theme.CurrentTheme);
        Assert.Equal(AppLanguage.English, vm.SelectedLanguage);
        Assert.Equal(AppLanguage.English, localization.CurrentLanguage);
        Assert.Equal("=", Row(vm, HotkeyAction.StartStop).BindingText);
        Assert.False(Row(vm, HotkeyAction.PauseResume).HasBinding);
        Assert.Equal("F9", Row(vm, HotkeyAction.EmergencyStop).BindingText);
        Assert.True(Row(vm, HotkeyAction.EmergencyStop).IsEnabled);

        var persisted = store.Load();
        Assert.Equal(AppTheme.Light, persisted.Theme);
        Assert.Equal(AppLanguage.English, persisted.Language);
        Assert.Equal(F9, persisted.Hotkeys[HotkeyAction.EmergencyStop].Binding);
    }

    [Fact]
    public async Task Reset_WhenDefaultHotkeyFails_ShowsErrorAndTruthfulHotkeyState()
    {
        var dataDir = Path.Combine(_tempDir, "reset-partial-fail");
        var (vm, coordinator, _, _, manager, registrar, store) = Create(dataDir);
        using var _ = vm;
        using var __ = coordinator;
        using var ___ = manager;

        Assert.True(manager.Assign(HotkeyAction.EmergencyStop, CtrlAltF6).Success);
        await coordinator.FlushAsync();
        registrar.Taken.Add(F9);

        vm.RequestResetCommand.Execute(null);
        await vm.ConfirmResetAsync();

        Assert.True(vm.HasResetStatus);
        Assert.True(vm.IsResetStatusError);
        Assert.Equal("Ctrl + Alt + F6", Row(vm, HotkeyAction.EmergencyStop).BindingText);
        Assert.False(Row(vm, HotkeyAction.EmergencyStop).IsFailed);
        Assert.False(Row(vm, HotkeyAction.EmergencyStop).CanToggleEnabled);
        Assert.Equal(CtrlAltF6, store.Load().Hotkeys[HotkeyAction.EmergencyStop].Binding);
    }

    [Fact]
    public async Task Reset_WhenF9AndRollbackBothFail_ShowsCriticalEmergencyStopFailure()
    {
        var dataDir = Path.Combine(_tempDir, "reset-critical-fail");
        var store = new JsonSettingsStore(new TestPathProvider(dataDir));
        var theme = new FakeThemeService();
        var localization = new LocalizationService();
        var registrar = new CriticalFailureRegistrar();
        using var manager = new HotkeyManager(registrar, new FakeController(), NullLogger<HotkeyManager>.Instance);
        using var coordinator = new ApplicationSettingsCoordinator(store, theme, localization, manager, NullLogger<ApplicationSettingsCoordinator>.Instance);
        coordinator.Initialize();
        using var hotkeysVm = new HotkeysViewModel(manager, localization);
        using var vm = new SettingsViewModel(theme, localization, hotkeysVm, coordinator);

        Assert.True(manager.Assign(HotkeyAction.EmergencyStop, CtrlAltF6).Success);
        await coordinator.FlushAsync();

        registrar.FailAfterProbe = true;
        vm.RequestResetCommand.Execute(null);
        await vm.ConfirmResetAsync();

        Assert.True(vm.HasResetStatus);
        Assert.True(vm.IsResetStatusError);
        Assert.Contains("Critical", vm.ResetStatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.True(Row(vm, HotkeyAction.EmergencyStop).IsFailed);
        Assert.Equal(CtrlAltF6, store.Load().Hotkeys[HotkeyAction.EmergencyStop].Binding);
    }

    private sealed class CriticalFailureRegistrar : IHotkeyRegistrar
    {
        private int _f9Calls;

        public bool FailAfterProbe { get; set; }

        public event EventHandler<int>? HotkeyPressed
        {
            add { }
            remove { }
        }

        public HotkeyRegistrationResult Register(int id, HotkeyBinding binding)
        {
            if (FailAfterProbe && binding == F9)
            {
                _f9Calls++;
                if (_f9Calls >= 2)
                {
                    return new HotkeyRegistrationResult(false, HotkeyRegistrationFailure.AlreadyRegistered, 1409);
                }
            }

            if (FailAfterProbe && binding == CtrlAltF6 && _f9Calls >= 2)
            {
                return new HotkeyRegistrationResult(false, HotkeyRegistrationFailure.Unavailable, 1409);
            }

            return HotkeyRegistrationResult.Ok;
        }

        public bool Unregister(int id) => true;

        public void Dispose() { }
    }

    [Fact]
    public async Task Reset_WhenPersistenceFails_SurfacesSaveErrorAndKeepsRuntimeDefaults()
    {
        var theme = new FakeThemeService();
        var localization = new LocalizationService();
        var registrar = new FakeRegistrar();
        using var manager = new HotkeyManager(registrar, new FakeController(), NullLogger<HotkeyManager>.Instance);
        var store = new FailingSaveStore(Path.Combine(_tempDir, "fail-save", "settings.json"), new IOException("Read-only media."));
        using var coordinator = new ApplicationSettingsCoordinator(store, theme, localization, manager, NullLogger<ApplicationSettingsCoordinator>.Instance);
        coordinator.Initialize();
        using var hotkeysVm = new HotkeysViewModel(manager, localization);
        using var vm = new SettingsViewModel(theme, localization, hotkeysVm, coordinator);

        vm.SelectedTheme = AppTheme.Dark;
        vm.RequestResetCommand.Execute(null);
        await vm.ConfirmResetAsync();

        Assert.True(vm.HasResetStatus);
        Assert.True(vm.IsResetStatusError);
        Assert.Equal(AppTheme.Light, vm.SelectedTheme);
        Assert.Equal(AppTheme.Light, theme.CurrentTheme);
    }

    [Fact]
    public void SettingsView_CanBeInstantiatedWithoutXamlParseException()
    {
        Exception? threadException = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (!UriParser.IsKnownScheme(PackUriHelper.UriSchemePack))
                {
                    var scheme = PackUriHelper.UriSchemePack;
                }

                if (System.Windows.Application.ResourceAssembly is null)
                {
                    System.Windows.Application.ResourceAssembly = typeof(SettingsView).Assembly;
                }

                var (vm, coordinator, _, _, manager, _, _) = Create(Path.Combine(_tempDir, "xaml-smoke"));
                using var _ = vm;
                using var __ = coordinator;
                using var ___ = manager;

                var view = new SettingsView { DataContext = vm };
                Assert.NotNull(view.Content);
            }
            catch (Exception ex)
            {
                threadException = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(threadException);
    }
}
