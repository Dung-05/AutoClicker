using System.IO;
using AutoClicker.App.Services;
using AutoClicker.App.ViewModels;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Application.Localization;
using AutoClicker.Application.Macros;
using AutoClicker.Application.Storage;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Enums;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Macros;
using AutoClicker.Core.Profiles;
using AutoClicker.Core.Settings;
using AutoClicker.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.App.Tests;

public sealed class SidebarProfileSelectorTests : IDisposable
{
    private readonly string _tempDir;

    public SidebarProfileSelectorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerSidebarProfileTests", Guid.NewGuid().ToString("N"));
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

    private sealed class StubMacroRecorder : IMacroRecorder
    {
        public RecordingState State => RecordingState.Idle;
        public TimeSpan Elapsed => TimeSpan.Zero;
        public int ActionCount => 0;
        public string? LastError => null;
        public MacroDocument? LastRecording => null;
#pragma warning disable CS0067
        public event EventHandler? StateChanged;
#pragma warning restore CS0067
        public void Start(RecordingOptions options) { }
        public bool Pause() => false;
        public bool Resume() => false;
        public MacroDocument? Stop() => null;
        public void Cancel() { }
        public void Dispose() { }
    }

    private sealed class StubMacroPlayer : IMacroPlayer
    {
        public AutomationState State => AutomationState.Idle;
        public bool IsStepMode => false;
        public MacroPlaybackProgress Progress => default!;
        public string? LastError => null;
#pragma warning disable CS0067
        public event EventHandler<AutomationStateChangedEventArgs>? StateChanged;
        public event EventHandler<MacroPlaybackProgress>? ProgressChanged;
#pragma warning restore CS0067
        public Task StartAsync(MacroDocument macro, MacroPlaybackSettings settings, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public bool Pause() => false;
        public bool Resume() => false;
        public bool Step() => false;
        public bool Stop() => false;
    }

    private sealed class StubReleaser : IHeldInputReleaser
    {
        public bool HasHeldInputs { get; set; }
        public int ReleaseAll() => 0;
    }

    private sealed class ConfigurableProfileStore(IProfileStore inner) : IProfileStore
    {
        public Action<Guid>? OnLoadProfile { get; set; }
        public string ProfilesDirectory => inner.ProfilesDirectory;
        public string IndexPath => inner.IndexPath;
        public string GetProfilePath(Guid profileId) => inner.GetProfilePath(profileId);
        public ProfileIndex? LoadIndex() => inner.LoadIndex();
        public void SaveIndex(ProfileIndex index) => inner.SaveIndex(index);
        public IReadOnlyList<AutomationProfile> ListProfiles() => inner.ListProfiles();
        public AutomationProfile? LoadProfile(Guid profileId)
        {
            OnLoadProfile?.Invoke(profileId);
            return inner.LoadProfile(profileId);
        }

        public void SaveProfile(AutomationProfile profile) => inner.SaveProfile(profile);
        public bool DeleteProfile(Guid profileId) => inner.DeleteProfile(profileId);
    }

    private sealed class NullSettingsStore(string path) : ISettingsStore
    {
        public string SettingsPath => path;
        public ApplicationSettings Load() => ApplicationSettings.CreateDefault();
        public void Save(ApplicationSettings settings) { }
    }

    private static (
        MainWindowViewModel MainVm,
        ProfilesViewModel ProfilesVm,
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
        var hotkeysVm = new HotkeysViewModel(hotkeys, localization);
        var settingsVm = new SettingsViewModel(theme, localization, hotkeysVm, settingsCoordinator);
        var macroRecorder = new MacroRecorderViewModel(new StubMacroRecorder(), new StubMacroPlayer(), new InMemoryMacroStore(), localization);

        var coordinator = new ProfileCoordinator(store, gate, [releaser], dashboard, advanced, settingsCoordinator, NullLogger<ProfileCoordinator>.Instance);
        coordinator.Initialize();

        var profilesVm = new ProfilesViewModel(coordinator, localization);
        var mainVm = new MainWindowViewModel(
            localization,
            theme,
            dashboard,
            advanced,
            hotkeysVm,
            macroRecorder,
            settingsVm,
            openHotkeys => new NotificationCenterViewModel(new StubController(), hotkeys, localization, openHotkeys),
            profilesVm,
            coordinator);

        return (mainVm, profilesVm, coordinator, store, gate, localization, dashboard, advanced, settingsCoordinator, hotkeys);
    }

    [Fact]
    public async Task Sidebar_DisplaysActiveAndAvailableProfiles_AndSwitchesSuccessfully()
    {
        var (mainVm, _, coordinator, _, _, _, dashboard, advanced, settings, hotkeys) = CreateHarness(Path.Combine(_tempDir, "switch"));
        using var _ = mainVm;
        using var __ = coordinator;
        using var ___ = dashboard;
        using var ____ = advanced;
        using var _____ = settings;
        using var ______ = hotkeys;

        var idA = coordinator.ActiveProfileId;
        var idB = (await coordinator.CreateProfileAsync("Profile B")).Profile!.Id;
        await coordinator.SwitchProfileAsync(idA);

        Assert.True(mainVm.HasProfileSelector);
        Assert.Equal("Default", mainVm.ActiveProfileName);
        Assert.Equal(idA, mainVm.SelectedSidebarProfileId);
        Assert.Equal(2, mainVm.SidebarProfiles.Count);
        Assert.True(mainVm.SidebarProfiles.Single(p => p.Id == idA).IsActive);
        Assert.False(mainVm.SidebarProfiles.Single(p => p.Id == idB).IsActive);

        var result = await mainVm.SwitchSidebarProfileAsync(idB);
        Assert.True(result.Succeeded);
        Assert.Equal("Profile B", mainVm.ActiveProfileName);
        Assert.Equal(idB, mainVm.SelectedSidebarProfileId);
        Assert.True(mainVm.SidebarProfiles.Single(p => p.Id == idB).IsActive);
        Assert.False(mainVm.HasProfileSwitchError);
    }

    [Fact]
    public async Task Sidebar_FailedSwitch_RetainsActiveProfileAndShowsLocalizedError()
    {
        var (mainVm, _, coordinator, _, gate, _, dashboard, advanced, settings, hotkeys) = CreateHarness(Path.Combine(_tempDir, "fail"));
        using var _ = mainVm;
        using var __ = coordinator;
        using var ___ = dashboard;
        using var ____ = advanced;
        using var _____ = settings;
        using var ______ = hotkeys;

        var idA = coordinator.ActiveProfileId;
        var idB = (await coordinator.CreateProfileAsync("Profile B")).Profile!.Id;
        await coordinator.SwitchProfileAsync(idA);

        Assert.True(gate.TryAcquire());
        var result = await mainVm.SwitchSidebarProfileAsync(idB);
        gate.Release();

        Assert.False(result.Succeeded);
        Assert.Equal(ProfileOperationStatus.Busy, result.Status);
        Assert.Equal(idA, coordinator.ActiveProfileId);
        Assert.Equal(idA, mainVm.SelectedSidebarProfileId);
        Assert.Equal("Default", mainVm.ActiveProfileName);
        Assert.True(mainVm.HasProfileSwitchError);
        Assert.Contains("automation", mainVm.ProfileSwitchError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Sidebar_ConcurrentSwitchRequests_RejectsDuplicateWithoutCorruptingState()
    {
        var (mainVm, _, coordinator, store, _, _, dashboard, advanced, settings, hotkeys) = CreateHarness(Path.Combine(_tempDir, "concurrent"));
        using var _ = mainVm;
        using var __ = coordinator;
        using var ___ = dashboard;
        using var ____ = advanced;
        using var _____ = settings;
        using var ______ = hotkeys;

        var idA = coordinator.ActiveProfileId;
        var idB = (await coordinator.CreateProfileAsync("Profile B")).Profile!.Id;
        var idC = (await coordinator.CreateProfileAsync("Profile C")).Profile!.Id;
        await coordinator.SwitchProfileAsync(idA);

        using var insideLoad = new ManualResetEventSlim(false);
        using var releaseLoad = new ManualResetEventSlim(false);
        store.OnLoadProfile = id =>
        {
            if (id == idB)
            {
                insideLoad.Set();
                releaseLoad.Wait(TimeSpan.FromSeconds(5));
            }
        };

        var first = Task.Run(() => mainVm.SwitchSidebarProfileAsync(idB));
        Assert.True(insideLoad.Wait(TimeSpan.FromSeconds(5)));

        var second = await mainVm.SwitchSidebarProfileAsync(idC);
        Assert.False(second.Succeeded);
        Assert.Equal(ProfileOperationStatus.Busy, second.Status);

        releaseLoad.Set();
        var firstResult = await first;
        Assert.True(firstResult.Succeeded);
        Assert.Equal(idB, mainVm.SelectedSidebarProfileId);
        Assert.Equal("Profile B", mainVm.ActiveProfileName);
    }

    [Fact]
    public async Task Sidebar_SynchronizesWithRenameDeleteAndProfilesPageSwitch()
    {
        var (mainVm, profilesVm, coordinator, _, _, _, dashboard, advanced, settings, hotkeys) = CreateHarness(Path.Combine(_tempDir, "sync"));
        using var _ = mainVm;
        using var __ = coordinator;
        using var ___ = dashboard;
        using var ____ = advanced;
        using var _____ = settings;
        using var ______ = hotkeys;

        var idA = coordinator.ActiveProfileId;
        var idB = (await coordinator.CreateProfileAsync("Profile B")).Profile!.Id;

        // Rename active profile
        coordinator.RenameProfile(idB, "Renamed B");
        Assert.Equal("Renamed B", mainVm.ActiveProfileName);
        Assert.Contains(mainVm.SidebarProfiles, p => p.Id == idB && p.Name == "Renamed B");

        // Switch from Profiles page
        var itemA = profilesVm.Profiles.First(p => p.Id == idA);
        await profilesVm.ActivateProfileAsync(itemA);
        Assert.Equal(idA, mainVm.SelectedSidebarProfileId);
        Assert.Equal("Default", mainVm.ActiveProfileName);

        // Delete active profile (A) -> falls back to B
        await profilesVm.ConfirmDeleteProfileAsync(itemA);
        Assert.Equal(idB, mainVm.SelectedSidebarProfileId);
        Assert.Equal("Renamed B", mainVm.ActiveProfileName);
        Assert.Single(mainVm.SidebarProfiles);
    }

    [Fact]
    public async Task Sidebar_LanguageChangeUpdatesLabelAndError_AndDisposeUnsubscribes()
    {
        var (mainVm, _, coordinator, _, gate, localization, dashboard, advanced, settings, hotkeys) = CreateHarness(Path.Combine(_tempDir, "i18n-dispose"));
        using var __ = coordinator;
        using var ___ = dashboard;
        using var ____ = advanced;
        using var _____ = settings;
        using var ______ = hotkeys;

        var idA = coordinator.ActiveProfileId;
        var idB = (await coordinator.CreateProfileAsync("Profile B")).Profile!.Id;
        await coordinator.SwitchProfileAsync(idA);

        Assert.Equal("Active Profile", mainVm.ActiveProfileLabel);
        Assert.True(gate.TryAcquire());
        await mainVm.SwitchSidebarProfileAsync(idB);
        gate.Release();
        Assert.True(mainVm.HasProfileSwitchError);

        localization.SetLanguage(AppLanguage.Vietnamese);
        Assert.Equal("Hồ sơ đang dùng", mainVm.ActiveProfileLabel);
        Assert.Contains("Không thể thay đổi", mainVm.ProfileSwitchError);

        var propertyChanges = 0;
        mainVm.PropertyChanged += (_, _) => propertyChanges++;
        mainVm.Dispose();

        await coordinator.SwitchProfileAsync(idB);
        localization.SetLanguage(AppLanguage.English);
        Assert.Equal(0, propertyChanges);
    }
}
