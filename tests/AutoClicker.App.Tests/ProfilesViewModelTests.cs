using System.IO;
using AutoClicker.App.Services;
using AutoClicker.App.ViewModels;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Application.Localization;
using AutoClicker.Application.Storage;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Enums;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Profiles;
using AutoClicker.Core.Settings;
using AutoClicker.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.App.Tests;

public sealed class ProfilesViewModelTests : IDisposable
{
    private readonly string _tempDir;

    public ProfilesViewModelTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerProfilesVmTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class TestPathProvider(string dir) : IStoragePathProvider
    {
        public bool IsPortable => false;
        public string DataDirectory => dir;
        public string GetDatabasePath() => Path.Combine(dir, "autoclicker.db");
    }

    private sealed class FakeThemeService : IThemeService
    {
        public AppTheme CurrentTheme { get; private set; } = AppTheme.Light;
        public event EventHandler? ThemeChanged;
        public void SetTheme(AppTheme theme)
        {
            if (CurrentTheme != theme)
            {
                CurrentTheme = theme;
                ThemeChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private sealed class StubClickEngine : IAutoClickEngine
    {
        public AutomationState State => AutomationState.Idle;
        public string? LastError => null;
#pragma warning disable CS0067
        public event EventHandler<AutomationStateChangedEventArgs>? StateChanged;
#pragma warning restore CS0067
        public ClickStatistics GetStatistics() => default!;
        public Task StartAsync(ClickSettings settings) => Task.CompletedTask;
        public bool Pause() => false;
        public bool Resume() => false;
        public bool Stop() => false;
        public void Dispose() { }
    }

    private sealed class StubSequenceEngine : ISequenceEngine
    {
        public AutomationState State => AutomationState.Idle;
        public string? LastError => null;
#pragma warning disable CS0067
        public event EventHandler<AutomationStateChangedEventArgs>? StateChanged;
#pragma warning restore CS0067
        public SequenceProgress GetProgress() => default!;
        public Task StartAsync(SequenceRunSettings settings) => Task.CompletedTask;
        public bool Pause() => false;
        public bool Resume() => false;
        public bool Stop() => false;
        public void Dispose() { }
    }

    private sealed class StubMouseInput : IMouseInput
    {
        public ScreenPoint GetCursorPosition() => new(0, 0);
        public void MoveTo(ScreenPoint point) { }
        public void ButtonDown(MouseButton button) { }
        public void ButtonUp(MouseButton button) { }
    }

    private sealed class StubScreenInfo : IScreenInfo
    {
        public ScreenBounds GetVirtualScreenBounds() => new(0, 0, 1920, 1080);
    }

    private sealed class StubPicker : IPositionPicker
    {
        public Task<ScreenPoint?> PickAsync(CancellationToken cancellationToken = default) => Task.FromResult<ScreenPoint?>(null);
    }

    private sealed class StubPreview : IPositionPreview
    {
        public Task ShowAsync(ScreenPoint point, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubRegistrar : IHotkeyRegistrar
    {
#pragma warning disable CS0067
        public event EventHandler<int>? HotkeyPressed;
#pragma warning restore CS0067
        public HotkeyRegistrationResult Register(int id, HotkeyBinding binding) => HotkeyRegistrationResult.Ok;
        public bool Unregister(int id) => true;
        public void Dispose() { }
    }

    private sealed class StubController : IAutomationController
    {
        public bool IsEmergencyStopInProgress => false;
#pragma warning disable CS0067
        public event EventHandler<AutomationNotice>? NoticePublished;
#pragma warning restore CS0067
        public ControlOutcome ToggleStartStop() => ControlOutcome.NothingActive;
        public ControlOutcome TogglePauseResume() => ControlOutcome.NothingActive;
        public Task<AutomationNotice> EmergencyStopAsync() => Task.FromResult(new AutomationNotice(ControlOutcome.EmergencyStopped));
    }

    private sealed class StubReleaser : IHeldInputReleaser
    {
        public bool HasHeldInputs { get; set; }
        public int ReleaseAll() => 0;
    }

    private sealed class ConfigurableProfileStore(IProfileStore inner) : IProfileStore
    {
        public bool FailSaveProfile { get; set; }
        public bool FailSaveIndex { get; set; }
        public string ProfilesDirectory => inner.ProfilesDirectory;
        public string IndexPath => inner.IndexPath;
        public string GetProfilePath(Guid profileId) => inner.GetProfilePath(profileId);
        public ProfileIndex? LoadIndex() => inner.LoadIndex();
        public void SaveIndex(ProfileIndex index)
        {
            if (FailSaveIndex)
            {
                throw new IOException("Simulated SaveIndex failure.");
            }

            inner.SaveIndex(index);
        }

        public IReadOnlyList<AutomationProfile> ListProfiles() => inner.ListProfiles();
        public AutomationProfile? LoadProfile(Guid profileId) => inner.LoadProfile(profileId);
        public void SaveProfile(AutomationProfile profile)
        {
            if (FailSaveProfile)
            {
                throw new IOException("Simulated SaveProfile failure.");
            }

            inner.SaveProfile(profile);
        }

        public bool DeleteProfile(Guid profileId) => inner.DeleteProfile(profileId);
    }

    private sealed class NullSettingsStore(string path) : ISettingsStore
    {
        public string SettingsPath => path;
        public ApplicationSettings Load() => ApplicationSettings.CreateDefault();
        public void Save(ApplicationSettings settings) { }
    }

    private static (
        ProfilesViewModel ViewModel,
        ProfileCoordinator Coordinator,
        ConfigurableProfileStore Store,
        AutomationSessionGate Gate,
        LocalizationService Localization,
        DashboardViewModel Dashboard,
        AdvancedViewModel Advanced,
        ApplicationSettingsCoordinator SettingsCoordinator,
        HotkeyManager Hotkeys) CreateHarness(string dataDir)
    {
        var store = new ConfigurableProfileStore(new JsonProfileStore(new TestPathProvider(dataDir)));
        var settingsStore = new NullSettingsStore(Path.Combine(dataDir, "settings.json"));
        var theme = new FakeThemeService();
        var localization = new LocalizationService();
        var gate = new AutomationSessionGate();
        var releaser = new StubReleaser();
        var hotkeys = new HotkeyManager(new StubRegistrar(), new StubController(), NullLogger<HotkeyManager>.Instance);
        var settingsCoordinator = new ApplicationSettingsCoordinator(settingsStore, theme, localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        settingsCoordinator.Initialize();

        var dashboard = new DashboardViewModel(new StubClickEngine(), new StubMouseInput(), new StubScreenInfo(), new StubPicker(), localization, gate: gate);
        var advanced = new AdvancedViewModel(new StubSequenceEngine(), new StubScreenInfo(), new StubPicker(), new StubPreview(), localization, gate);
        var coordinator = new ProfileCoordinator(store, gate, [releaser], dashboard, advanced, settingsCoordinator, NullLogger<ProfileCoordinator>.Instance);
        coordinator.Initialize();

        var vm = new ProfilesViewModel(coordinator, localization);
        return (vm, coordinator, store, gate, localization, dashboard, advanced, settingsCoordinator, hotkeys);
    }

    [Fact]
    public void Initialize_DisplaysSingleDefaultProfileAndProtectsLastProfileFromDeletion()
    {
        var (vm, coordinator, _, _, _, dashboard, advanced, settings, hotkeys) = CreateHarness(Path.Combine(_tempDir, "init"));
        using var _ = vm;
        using var __ = coordinator;
        using var ___ = dashboard;
        using var ____ = advanced;
        using var _____ = settings;
        using var ______ = hotkeys;

        var item = Assert.Single(vm.Profiles);
        Assert.Equal("Default", item.Name);
        Assert.True(item.IsActive);
        Assert.True(item.IsDefault);
        Assert.False(item.CanActivate);
        Assert.False(item.CanSetDefault);
        Assert.False(item.CanDelete);
        Assert.False(item.RequestDeleteCommand.CanExecute(null));
        Assert.Equal("Default", vm.ActiveProfileName);
        Assert.Equal("Default", vm.DefaultProfileName);
    }

    [Fact]
    public async Task LifecycleActions_CreateDuplicateRenameSetDefaultSwitchAndDelete_UpdateListAndStatus()
    {
        var (vm, coordinator, _, _, _, dashboard, advanced, settings, hotkeys) = CreateHarness(Path.Combine(_tempDir, "actions"));
        using var _ = vm;
        using var __ = coordinator;
        using var ___ = dashboard;
        using var ____ = advanced;
        using var _____ = settings;
        using var ______ = hotkeys;

        // Create
        vm.NewProfileName = "Farming";
        await vm.CreateProfileAsync();
        Assert.Equal(string.Empty, vm.NewProfileName);
        Assert.Equal(2, vm.Profiles.Count);
        Assert.Equal("Farming", vm.ActiveProfileName);
        Assert.False(vm.IsStatusError);
        Assert.Contains("Farming", vm.StatusMessage);

        // Duplicate
        var farming = vm.Profiles.First(p => p.Name == "Farming");
        farming.DuplicateCommand.Execute(null);
        Assert.Equal(3, vm.Profiles.Count);
        Assert.Contains(vm.Profiles, p => p.Name == "Farming (Copy)");

        // Rename
        var copy = vm.Profiles.First(p => p.Name == "Farming (Copy)");
        copy.BeginRenameCommand.Execute(null);
        Assert.True(copy.IsRenaming);
        copy.RenameDraft = "Boss";
        copy.CommitRenameCommand.Execute(null);
        Assert.Equal("Boss", vm.Profiles.First(p => p.Id == copy.Id).Name);

        // Set Default
        var boss = vm.Profiles.First(p => p.Name == "Boss");
        boss.SetDefaultCommand.Execute(null);
        Assert.Equal("Boss", vm.DefaultProfileName);
        Assert.True(vm.Profiles.First(p => p.Id == boss.Id).IsDefault);

        // Switch To
        var defaultProfile = vm.Profiles.First(p => p.Name == "Default");
        await vm.ActivateProfileAsync(defaultProfile);
        Assert.Equal("Default", vm.ActiveProfileName);

        // Delete with confirmation
        var farmingToDelete = vm.Profiles.First(p => p.Name == "Farming");
        farmingToDelete.RequestDeleteCommand.Execute(null);
        Assert.True(farmingToDelete.IsConfirmingDelete);
        farmingToDelete.CancelDeleteCommand.Execute(null);
        Assert.False(farmingToDelete.IsConfirmingDelete);

        farmingToDelete.RequestDeleteCommand.Execute(null);
        await vm.ConfirmDeleteProfileAsync(farmingToDelete);
        Assert.Equal(2, vm.Profiles.Count);
        Assert.DoesNotContain(vm.Profiles, p => p.Id == farmingToDelete.Id);
    }

    [Fact]
    public async Task ProfilesChanged_FromCoordinator_RefreshesViewModel()
    {
        var (vm, coordinator, _, _, _, dashboard, advanced, settings, hotkeys) = CreateHarness(Path.Combine(_tempDir, "refresh"));
        using var _ = vm;
        using var __ = coordinator;
        using var ___ = dashboard;
        using var ____ = advanced;
        using var _____ = settings;
        using var ______ = hotkeys;

        var created = await coordinator.CreateProfileAsync("External");
        Assert.True(created.Succeeded);

        Assert.Equal(2, vm.Profiles.Count);
        Assert.Equal("External", vm.ActiveProfileName);
        Assert.True(vm.Profiles.First(p => p.Id == created.Profile!.Id).IsActive);
    }

    [Fact]
    public async Task ErrorHandling_CoversBusyValidationNotFoundCannotDeleteLastAndPersistenceFailed()
    {
        var (vm, coordinator, store, gate, _, dashboard, advanced, settings, hotkeys) = CreateHarness(Path.Combine(_tempDir, "errors"));
        using var _ = vm;
        using var __ = coordinator;
        using var ___ = dashboard;
        using var ____ = advanced;
        using var _____ = settings;
        using var ______ = hotkeys;

        // Validation error on empty name
        vm.NewProfileName = "   ";
        await vm.CreateProfileAsync();
        Assert.True(vm.IsStatusError);
        Assert.Equal(vm["Profiles.Error.Validation"], vm.StatusMessage);

        // CannotDeleteLastProfile when invoked directly
        var only = Assert.Single(vm.Profiles);
        await vm.ConfirmDeleteProfileAsync(only);
        Assert.True(vm.IsStatusError);
        Assert.Equal(vm["Profiles.Error.CannotDeleteLast"], vm.StatusMessage);

        // Busy error while automation gate is active
        Assert.True(gate.TryAcquire());
        vm.NewProfileName = "Blocked";
        await vm.CreateProfileAsync();
        Assert.True(vm.IsStatusError);
        Assert.Equal(vm["Profiles.Error.Busy"], vm.StatusMessage);
        gate.Release();

        // PersistenceFailed when SaveIndex fails
        store.FailSaveIndex = true;
        vm.NewProfileName = "DiskFail";
        await vm.CreateProfileAsync();
        Assert.True(vm.IsStatusError);
        Assert.Equal(vm["Profiles.Error.PersistenceFailed"], vm.StatusMessage);
        store.FailSaveIndex = false;

        // NotFound when deleting an already-removed profile item
        await coordinator.CreateProfileAsync("Temp");
        var tempItem = vm.Profiles.First(p => p.Name == "Temp");
        await coordinator.DeleteProfileAsync(tempItem.Id);
        await vm.ConfirmDeleteProfileAsync(tempItem);
        Assert.True(vm.IsStatusError);
        Assert.Equal(vm["Profiles.Error.NotFound"], vm.StatusMessage);
    }

    [Fact]
    public void Localization_SwitchesBetweenEnglishAndVietnameseDynamically()
    {
        var (vm, coordinator, _, _, localization, dashboard, advanced, settings, hotkeys) = CreateHarness(Path.Combine(_tempDir, "i18n"));
        using var _ = vm;
        using var __ = coordinator;
        using var ___ = dashboard;
        using var ____ = advanced;
        using var _____ = settings;
        using var ______ = hotkeys;

        Assert.Equal("Create Profile", vm["Profiles.Create.Button"]);
        vm.DuplicateProfile(vm.Profiles[0]);
        Assert.Contains("Duplicated profile", vm.StatusMessage);

        localization.SetLanguage(AppLanguage.Vietnamese);
        Assert.Equal("Tạo hồ sơ", vm["Profiles.Create.Button"]);
        Assert.Contains("Đã nhân bản", vm.StatusMessage);
        Assert.Contains("Đã tạo:", vm.Profiles[0].CreatedText);
        Assert.Contains("Xóa hồ sơ", vm.Profiles[0].DeleteConfirmPrompt);
    }

    [Fact]
    public async Task Dispose_UnsubscribesFromCoordinatorAndLocalizationEvents()
    {
        var (vm, coordinator, _, _, localization, dashboard, advanced, settings, hotkeys) = CreateHarness(Path.Combine(_tempDir, "dispose"));
        using var __ = coordinator;
        using var ___ = dashboard;
        using var ____ = advanced;
        using var _____ = settings;
        using var ______ = hotkeys;

        var propertyChanges = 0;
        vm.PropertyChanged += (_, _) => propertyChanges++;

        vm.Dispose();
        vm.Dispose(); // idempotent

        await coordinator.CreateProfileAsync("AfterDispose");
        localization.SetLanguage(AppLanguage.Vietnamese);

        Assert.Equal(0, propertyChanges);
    }
}
