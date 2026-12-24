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
using ProfileAutomationSource = AutoClicker.Core.Profiles.AutomationSource;

namespace AutoClicker.App.Tests;

public sealed class CrossFeatureIntegrationTests : IDisposable
{
    private readonly string _tempDir;

    public CrossFeatureIntegrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerStage71Tests", Guid.NewGuid().ToString("N"));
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

    private sealed class CountingProfileStore(IProfileStore inner) : IProfileStore
    {
        private int _saveProfileCalls;
        private int _saveIndexCalls;

        public int SaveProfileCalls => Volatile.Read(ref _saveProfileCalls);
        public int SaveIndexCalls => Volatile.Read(ref _saveIndexCalls);
        public string ProfilesDirectory => inner.ProfilesDirectory;
        public string IndexPath => inner.IndexPath;
        public string GetProfilePath(Guid profileId) => inner.GetProfilePath(profileId);
        public ProfileIndex? LoadIndex() => inner.LoadIndex();
        public void SaveIndex(ProfileIndex index)
        {
            Interlocked.Increment(ref _saveIndexCalls);
            inner.SaveIndex(index);
        }

        public IReadOnlyList<AutomationProfile> ListProfiles() => inner.ListProfiles();
        public AutomationProfile? LoadProfile(Guid profileId) => inner.LoadProfile(profileId);
        public void SaveProfile(AutomationProfile profile)
        {
            Interlocked.Increment(ref _saveProfileCalls);
            inner.SaveProfile(profile);
        }

        public bool DeleteProfile(Guid profileId) => inner.DeleteProfile(profileId);
    }

    private sealed class IntegratedHarness : IDisposable
    {
        public IntegratedHarness(string dataDir)
        {
            var pathProvider = new TestPathProvider(dataDir);
            ProfileStore = new CountingProfileStore(new JsonProfileStore(pathProvider));
            SettingsStore = new JsonSettingsStore(pathProvider);
            Theme = new FakeThemeService();
            Localization = new LocalizationService();
            Gate = new AutomationSessionGate();
            Releaser = new StubReleaser();
            Hotkeys = new HotkeyManager(new StubRegistrar(), new StubController(), NullLogger<HotkeyManager>.Instance);

            SettingsCoordinator = new ApplicationSettingsCoordinator(
                SettingsStore,
                Theme,
                Localization,
                Hotkeys,
                NullLogger<ApplicationSettingsCoordinator>.Instance);
            SettingsCoordinator.Initialize();

            Dashboard = new DashboardViewModel(new StubClickEngine(), new StubMouseInput(), new StubScreenInfo(), new StubPicker(), Localization, gate: Gate);
            Advanced = new AdvancedViewModel(new StubSequenceEngine(), new StubScreenInfo(), new StubPicker(), new StubPreview(), Localization, Gate);
            HotkeysVm = new HotkeysViewModel(Hotkeys, Localization);
            SettingsVm = new SettingsViewModel(Theme, Localization, HotkeysVm, SettingsCoordinator);
            MacroRecorder = new MacroRecorderViewModel(new StubMacroRecorder(), new StubMacroPlayer(), new InMemoryMacroStore(), Localization);

            ProfileCoordinator = new ProfileCoordinator(
                ProfileStore,
                Gate,
                [Releaser],
                Dashboard,
                Advanced,
                SettingsCoordinator,
                NullLogger<ProfileCoordinator>.Instance);
            ProfileCoordinator.Initialize();

            ProfilesVm = new ProfilesViewModel(ProfileCoordinator, Localization);
            MainVm = new MainWindowViewModel(
                Localization,
                Theme,
                Dashboard,
                Advanced,
                HotkeysVm,
                MacroRecorder,
                SettingsVm,
                openHotkeys => new NotificationCenterViewModel(new StubController(), Hotkeys, Localization, openHotkeys),
                ProfilesVm,
                ProfileCoordinator);
        }

        public CountingProfileStore ProfileStore { get; }
        public JsonSettingsStore SettingsStore { get; }
        public FakeThemeService Theme { get; }
        public LocalizationService Localization { get; }
        public AutomationSessionGate Gate { get; }
        public StubReleaser Releaser { get; }
        public HotkeyManager Hotkeys { get; }
        public ApplicationSettingsCoordinator SettingsCoordinator { get; }
        public DashboardViewModel Dashboard { get; }
        public AdvancedViewModel Advanced { get; }
        public HotkeysViewModel HotkeysVm { get; }
        public SettingsViewModel SettingsVm { get; }
        public MacroRecorderViewModel MacroRecorder { get; }
        public ProfileCoordinator ProfileCoordinator { get; }
        public ProfilesViewModel ProfilesVm { get; }
        public MainWindowViewModel MainVm { get; }

        public async Task FlushAndDisposeAsync()
        {
            await SettingsCoordinator.FlushAsync();
            await ProfileCoordinator.FlushAsync();
            Dispose();
        }

        public void Dispose()
        {
            MainVm.Dispose();
            ProfileCoordinator.Dispose();
            SettingsCoordinator.Dispose();
            Hotkeys.Dispose();
            Dashboard.Dispose();
            Advanced.Dispose();
        }
    }

    [Fact]
    public async Task Workflow1_CreateAndSwitchProfiles_PersistsAcrossRestartWithoutLeakage()
    {
        var dataDir = Path.Combine(_tempDir, "workflow1");
        Guid defaultId;
        Guid gamingId;

        using (var host1 = new IntegratedHarness(dataDir))
        {
            defaultId = host1.ProfileCoordinator.ActiveProfileId;

            host1.ProfilesVm.NewProfileName = "Gaming";
            await host1.ProfilesVm.CreateProfileAsync();
            gamingId = host1.ProfileCoordinator.ActiveProfileId;
            Assert.NotEqual(defaultId, gamingId);
            Assert.Equal("Gaming", host1.MainVm.ActiveProfileName);
            Assert.Equal("Gaming", host1.ProfilesVm.ActiveProfileName);

            host1.Dashboard.Milliseconds = "350";
            host1.Dashboard.SelectedButton = MouseButton.Right;
            host1.Dashboard.ClickCountText = "42";
            host1.Dashboard.IsInfinite = false;
            host1.Advanced.SelectedRepeat = RepeatMode.Count;
            host1.Advanced.RepeatCountText = "7";
            host1.Advanced.SequenceEditor.LoadSteps([
                new SequenceAction(SequenceActionType.Click, Position: new ScreenPoint(150, 250), Button: MouseButton.Right, ClickType: ClickType.Double)
            ]);
            await host1.ProfileCoordinator.FlushAsync();

            var savesBeforeSwitch = host1.ProfileStore.SaveProfileCalls;
            var defaultResult = await host1.MainVm.SwitchSidebarProfileAsync(defaultId);
            Assert.True(defaultResult.Succeeded);
            Assert.Equal("100", host1.Dashboard.Milliseconds);
            Assert.Equal(MouseButton.Left, host1.Dashboard.SelectedButton);
            Assert.Equal("10", host1.Dashboard.ClickCountText);
            Assert.True(host1.Dashboard.IsInfinite);
            Assert.Equal(RepeatMode.Once, host1.Advanced.SelectedRepeat);
            Assert.Empty(host1.Advanced.SequenceEditor.Steps);
            Assert.Equal(savesBeforeSwitch + 1, host1.ProfileStore.SaveProfileCalls);

            var gamingResult = await host1.MainVm.SwitchSidebarProfileAsync(gamingId);
            Assert.True(gamingResult.Succeeded);
            Assert.Equal("350", host1.Dashboard.Milliseconds);
            Assert.Equal(MouseButton.Right, host1.Dashboard.SelectedButton);
            Assert.Equal("42", host1.Dashboard.ClickCountText);
            Assert.False(host1.Dashboard.IsInfinite);
            Assert.Equal(RepeatMode.Count, host1.Advanced.SelectedRepeat);
            Assert.Equal("7", host1.Advanced.RepeatCountText);
            Assert.Single(host1.Advanced.SequenceEditor.Steps);

            var persistedIndex = host1.ProfileStore.LoadIndex();
            Assert.NotNull(persistedIndex);
            Assert.Equal(gamingId, persistedIndex!.ActiveProfileId);

            await host1.FlushAndDisposeAsync();
        }

        using var host2 = new IntegratedHarness(dataDir);
        Assert.Equal(gamingId, host2.ProfileCoordinator.ActiveProfileId);
        Assert.Equal("Gaming", host2.MainVm.ActiveProfileName);
        Assert.Equal("Gaming", host2.ProfilesVm.ActiveProfileName);
        Assert.Equal("350", host2.Dashboard.Milliseconds);
        Assert.Equal(MouseButton.Right, host2.Dashboard.SelectedButton);
        Assert.Equal("42", host2.Dashboard.ClickCountText);
        Assert.False(host2.Dashboard.IsInfinite);
        Assert.Equal(RepeatMode.Count, host2.Advanced.SelectedRepeat);
        Assert.Equal("7", host2.Advanced.RepeatCountText);
        Assert.Single(host2.Advanced.SequenceEditor.Steps);
    }

    [Fact]
    public async Task Workflow2_ProfileLifecycle_SynchronizesProfilesPageSidebarAndStorage()
    {
        var dataDir = Path.Combine(_tempDir, "workflow2");
        using var host = new IntegratedHarness(dataDir);

        var defaultId = host.ProfileCoordinator.ActiveProfileId;

        // Create
        host.ProfilesVm.NewProfileName = "Work";
        await host.ProfilesVm.CreateProfileAsync();
        var workItem = host.ProfilesVm.Profiles.Single(p => p.Name == "Work");
        Assert.Equal(workItem.Id, host.MainVm.SelectedSidebarProfileId);

        // Duplicate
        workItem.DuplicateCommand.Execute(null);
        var copyItem = host.ProfilesVm.Profiles.Single(p => p.Name == "Work (Copy)");
        Assert.Equal(3, host.MainVm.SidebarProfiles.Count);

        // Rename
        copyItem.BeginRenameCommand.Execute(null);
        copyItem.RenameDraft = "Boss";
        copyItem.CommitRenameCommand.Execute(null);
        var bossItem = host.ProfilesVm.Profiles.Single(p => p.Name == "Boss");
        Assert.Contains(host.MainVm.SidebarProfiles, p => p.Id == bossItem.Id && p.Name == "Boss");

        // Set Default
        bossItem.SetDefaultCommand.Execute(null);
        Assert.Equal(bossItem.Id, host.ProfileCoordinator.DefaultProfileId);
        Assert.Equal("Boss", host.ProfilesVm.DefaultProfileName);

        // Switch to Default
        var defaultItem = host.ProfilesVm.Profiles.Single(p => p.Id == defaultId);
        await host.ProfilesVm.ActivateProfileAsync(defaultItem);
        Assert.Equal(defaultId, host.MainVm.SelectedSidebarProfileId);
        Assert.Equal("Default", host.MainVm.ActiveProfileName);

        // Delete active (Default) -> falls back to DefaultProfileId (Boss)
        await host.ProfilesVm.ConfirmDeleteProfileAsync(host.ProfilesVm.Profiles.Single(p => p.Id == defaultId));
        Assert.Equal(bossItem.Id, host.ProfileCoordinator.ActiveProfileId);
        Assert.Equal(bossItem.Id, host.MainVm.SelectedSidebarProfileId);
        Assert.Equal("Boss", host.MainVm.ActiveProfileName);

        // Delete non-active (Work)
        await host.ProfilesVm.ConfirmDeleteProfileAsync(host.ProfilesVm.Profiles.Single(p => p.Id == workItem.Id));
        var remaining = Assert.Single(host.ProfilesVm.Profiles);
        Assert.Equal(bossItem.Id, remaining.Id);
        Assert.False(remaining.CanDelete);

        // Last profile cannot be deleted
        await host.ProfilesVm.ConfirmDeleteProfileAsync(remaining);
        Assert.True(host.ProfilesVm.IsStatusError);
        Assert.Equal(host.ProfilesVm["Profiles.Error.CannotDeleteLast"], host.ProfilesVm.StatusMessage);
        Assert.Single(host.ProfileStore.ListProfiles());

        await host.FlushAndDisposeAsync();
    }

    [Fact]
    public async Task Workflow3_ApplicationSettingsAndProfiles_PersistIndependently()
    {
        var dataDir = Path.Combine(_tempDir, "workflow3");
        Guid profileBId;

        using (var host1 = new IntegratedHarness(dataDir))
        {
            host1.SettingsVm.SelectedTheme = AppTheme.Dark;
            host1.SettingsVm.SelectedLanguage = AppLanguage.Vietnamese;

            host1.Hotkeys.Assign(HotkeyAction.StartStop, new HotkeyBinding(HotkeyModifiers.Control, 0x75)); // Ctrl+F6
            Assert.Equal(new HotkeyBinding(HotkeyModifiers.Control, 0x75), host1.Hotkeys.Get(HotkeyAction.StartStop).Binding);

            var emergencyRow = host1.HotkeysVm.Rows.Single(r => r.Action == HotkeyAction.EmergencyStop);
            Assert.False(emergencyRow.CanToggleEnabled);
            Assert.Equal(HotkeyDefaults.VkF9, host1.Hotkeys.Get(HotkeyAction.EmergencyStop).Binding!.Value.VirtualKey);

            host1.ProfilesVm.NewProfileName = "Profile B";
            await host1.ProfilesVm.CreateProfileAsync();
            profileBId = host1.ProfileCoordinator.ActiveProfileId;
            host1.Dashboard.Milliseconds = "225";
            host1.Advanced.SelectedSource = AutoClicker.App.ViewModels.AutomationSource.Positions;
            host1.Advanced.PositionsEditor.LoadSteps([
                new SequenceAction(SequenceActionType.Click, Position: new ScreenPoint(10, 20), Button: MouseButton.Left, ClickType: ClickType.Single)
            ]);

            // Switching back and forth must not clobber global Theme, Language, or Hotkeys
            var defaultId = host1.ProfileCoordinator.DefaultProfileId;
            await host1.MainVm.SwitchSidebarProfileAsync(defaultId);
            await host1.MainVm.SwitchSidebarProfileAsync(profileBId);

            Assert.Equal(AppTheme.Dark, host1.Theme.CurrentTheme);
            Assert.Equal(AppLanguage.Vietnamese, host1.Localization.CurrentLanguage);
            Assert.Equal(new HotkeyBinding(HotkeyModifiers.Control, 0x75), host1.Hotkeys.Get(HotkeyAction.StartStop).Binding);

            await host1.FlushAndDisposeAsync();
        }

        using var host2 = new IntegratedHarness(dataDir);
        Assert.Equal(AppTheme.Dark, host2.Theme.CurrentTheme);
        Assert.Equal(AppTheme.Dark, host2.SettingsVm.SelectedTheme);
        Assert.Equal(AppLanguage.Vietnamese, host2.Localization.CurrentLanguage);
        Assert.Equal(AppLanguage.Vietnamese, host2.SettingsVm.SelectedLanguage);
        Assert.Equal(new HotkeyBinding(HotkeyModifiers.Control, 0x75), host2.Hotkeys.Get(HotkeyAction.StartStop).Binding);
        Assert.Equal(HotkeyDefaults.VkF9, host2.Hotkeys.Get(HotkeyAction.EmergencyStop).Binding!.Value.VirtualKey);

        Assert.Equal(profileBId, host2.ProfileCoordinator.ActiveProfileId);
        Assert.Equal("225", host2.Dashboard.Milliseconds);
        Assert.Equal(AutoClicker.App.ViewModels.AutomationSource.Positions, host2.Advanced.SelectedSource);
        Assert.Single(host2.Advanced.PositionsEditor.Steps);
    }

    [Fact]
    public async Task Workflow4_MainWindowAndProfiles_StaySynchronizedAndDisposeCleanly()
    {
        var dataDir = Path.Combine(_tempDir, "workflow4");
        using var host = new IntegratedHarness(dataDir);

        var idA = host.ProfileCoordinator.ActiveProfileId;
        host.ProfilesVm.NewProfileName = "Second";
        await host.ProfilesVm.CreateProfileAsync();
        var itemB = host.ProfilesVm.Profiles.Single(p => p.Name == "Second");

        // Switch through ProfilesViewModel -> Sidebar updates
        var itemA = host.ProfilesVm.Profiles.Single(p => p.Id == idA);
        await host.ProfilesVm.ActivateProfileAsync(itemA);
        Assert.Equal(idA, host.MainVm.SelectedSidebarProfileId);
        Assert.Equal("Default", host.MainVm.ActiveProfileName);

        // Rename & Delete -> Sidebar updates
        itemB.BeginRenameCommand.Execute(null);
        itemB.RenameDraft = "Renamed Second";
        itemB.CommitRenameCommand.Execute(null);
        Assert.Contains(host.MainVm.SidebarProfiles, p => p.Id == itemB.Id && p.Name == "Renamed Second");

        await host.ProfilesVm.ConfirmDeleteProfileAsync(host.ProfilesVm.Profiles.Single(p => p.Id == itemB.Id));
        Assert.Single(host.MainVm.SidebarProfiles);

        // Failed switch while gate is busy retains active profile and shows localized error
        host.ProfilesVm.NewProfileName = "Third";
        await host.ProfilesVm.CreateProfileAsync();
        var idThird = host.ProfileCoordinator.ActiveProfileId;
        Assert.True(host.Gate.TryAcquire());
        var failed = await host.MainVm.SwitchSidebarProfileAsync(idA);
        host.Gate.Release();

        Assert.False(failed.Succeeded);
        Assert.Equal(idThird, host.MainVm.SelectedSidebarProfileId);
        Assert.Equal("Third", host.MainVm.ActiveProfileName);
        Assert.True(host.MainVm.HasProfileSwitchError);

        // Language change updates Sidebar labels and error
        host.Localization.SetLanguage(AppLanguage.Vietnamese);
        Assert.Equal("Hồ sơ đang dùng", host.MainVm.ActiveProfileLabel);
        Assert.Contains("Không thể thay đổi", host.MainVm.ProfileSwitchError);

        // Dispose unsubscribes event handlers
        var mainPropChanges = 0;
        var profilesPropChanges = 0;
        host.MainVm.PropertyChanged += (_, _) => mainPropChanges++;
        host.ProfilesVm.PropertyChanged += (_, _) => profilesPropChanges++;

        host.MainVm.Dispose();
        await host.ProfileCoordinator.SwitchProfileAsync(idA);
        host.Localization.SetLanguage(AppLanguage.English);

        Assert.Equal(0, mainPropChanges);
        Assert.Equal(0, profilesPropChanges);

        await host.FlushAndDisposeAsync();
    }

    [Fact]
    public async Task Workflow5_ProfileHydration_IsolatesCollectionsAndPersistsPostHydrationEdits()
    {
        var dataDir = Path.Combine(_tempDir, "workflow5");
        Guid idA;
        Guid idB;

        using (var host1 = new IntegratedHarness(dataDir))
        {
            idA = host1.ProfileCoordinator.ActiveProfileId;
            host1.Advanced.SequenceEditor.LoadSteps([
                new SequenceAction(SequenceActionType.Delay, DelayAfter: TimeSpan.FromMilliseconds(111))
            ]);
            await host1.ProfileCoordinator.FlushAsync();

            host1.ProfilesVm.NewProfileName = "Profile B";
            await host1.ProfilesVm.CreateProfileAsync();
            idB = host1.ProfileCoordinator.ActiveProfileId;
            host1.Advanced.SequenceEditor.LoadSteps([
                new SequenceAction(SequenceActionType.Delay, DelayAfter: TimeSpan.FromMilliseconds(222)),
                new SequenceAction(SequenceActionType.Click, Position: new ScreenPoint(50, 60), Button: MouseButton.Left, ClickType: ClickType.Single)
            ]);
            await host1.ProfileCoordinator.FlushAsync();

            // Repeated switching A -> B -> A -> B
            var savesBefore = host1.ProfileStore.SaveProfileCalls;
            Assert.True((await host1.ProfileCoordinator.SwitchProfileAsync(idA)).Succeeded);
            Assert.Single(host1.Advanced.SequenceEditor.Steps);
            Assert.Equal(TimeSpan.FromMilliseconds(111), host1.Advanced.SequenceEditor.Steps[0].DelayAfter);

            Assert.True((await host1.ProfileCoordinator.SwitchProfileAsync(idB)).Succeeded);
            Assert.Equal(2, host1.Advanced.SequenceEditor.Steps.Count);

            Assert.True((await host1.ProfileCoordinator.SwitchProfileAsync(idA)).Succeeded);
            Assert.True((await host1.ProfileCoordinator.SwitchProfileAsync(idB)).Succeeded);
            // Each switch saves the outgoing profile once (4 switches = 4 saves, no extra auto-save loops during hydration)
            Assert.Equal(savesBefore + 4, host1.ProfileStore.SaveProfileCalls);

            // Edit after hydration using real UI commands and verify persisted
            host1.Dashboard.Milliseconds = "999";
            host1.Advanced.SequenceEditor.ClearCommand.Execute(null);
            host1.Advanced.SequenceEditor.SelectedType = SequenceActionType.Delay;
            host1.Advanced.SequenceEditor.AddCommand.Execute(null);
            await host1.FlushAndDisposeAsync();
        }

        using var host2 = new IntegratedHarness(dataDir);
        Assert.Equal(idB, host2.ProfileCoordinator.ActiveProfileId);
        Assert.Equal("999", host2.Dashboard.Milliseconds);
        var step = Assert.Single(host2.Advanced.SequenceEditor.Steps);
        Assert.Equal(SequenceActionType.Delay, step.Type);

        // Profile A remains uncorrupted by Profile B edits
        Assert.True((await host2.ProfileCoordinator.SwitchProfileAsync(idA)).Succeeded);
        var stepA = Assert.Single(host2.Advanced.SequenceEditor.Steps);
        Assert.Equal(TimeSpan.FromMilliseconds(111), stepA.DelayAfter);
    }
}
