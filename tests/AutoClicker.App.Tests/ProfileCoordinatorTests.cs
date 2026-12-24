using System.IO;
using System.Text;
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

public sealed class ProfileCoordinatorTests : IDisposable
{
    private readonly string _tempDir;

    public ProfileCoordinatorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerProfileCoordTests", Guid.NewGuid().ToString("N"));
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
        public bool FailDeleteProfile { get; set; }
        public Action<AutomationProfile>? OnSaveProfile { get; set; }
        public Action<ProfileIndex>? OnSaveIndex { get; set; }
        public Action<Guid>? OnLoadProfile { get; set; }
        public Action<Guid>? OnDeleteProfile { get; set; }
        public List<string> CallOrder { get; } = [];

        public string ProfilesDirectory => inner.ProfilesDirectory;
        public string IndexPath => inner.IndexPath;
        public string GetProfilePath(Guid profileId) => inner.GetProfilePath(profileId);
        public ProfileIndex? LoadIndex() => inner.LoadIndex();
        public void SaveIndex(ProfileIndex index)
        {
            CallOrder.Add("SaveIndex");
            OnSaveIndex?.Invoke(index);
            if (FailSaveIndex)
            {
                throw new IOException("Simulated SaveIndex failure.");
            }

            inner.SaveIndex(index);
        }

        public IReadOnlyList<AutomationProfile> ListProfiles() => inner.ListProfiles();
        public AutomationProfile? LoadProfile(Guid profileId)
        {
            OnLoadProfile?.Invoke(profileId);
            return inner.LoadProfile(profileId);
        }

        public void SaveProfile(AutomationProfile profile)
        {
            CallOrder.Add($"SaveProfile:{profile.Id:N}");
            OnSaveProfile?.Invoke(profile);
            if (FailSaveProfile)
            {
                throw new IOException("Simulated SaveProfile failure.");
            }

            inner.SaveProfile(profile);
        }

        public bool DeleteProfile(Guid profileId)
        {
            CallOrder.Add($"DeleteProfile:{profileId:N}");
            OnDeleteProfile?.Invoke(profileId);
            if (FailDeleteProfile)
            {
                throw new IOException("Simulated DeleteProfile failure.");
            }

            return inner.DeleteProfile(profileId);
        }
    }

    private sealed class FailingSettingsStore(string path) : ISettingsStore
    {
        public bool FailSave { get; set; }
        public string SettingsPath => path;
        public ApplicationSettings Load() => ApplicationSettings.CreateDefault();
        public void Save(ApplicationSettings settings)
        {
            if (FailSave)
            {
                throw new IOException("Simulated settings save failure.");
            }
        }
    }

    private static (
        ProfileCoordinator Coordinator,
        ConfigurableProfileStore Store,
        AutomationSessionGate Gate,
        StubReleaser Releaser,
        DashboardViewModel Dashboard,
        AdvancedViewModel Advanced,
        ApplicationSettingsCoordinator SettingsCoordinator,
        HotkeyManager Hotkeys,
        FailingSettingsStore SettingsStore) CreateHarness(string dataDir)
    {
        var innerProfileStore = new JsonProfileStore(new TestPathProvider(dataDir));
        var profileStore = new ConfigurableProfileStore(innerProfileStore);
        var settingsStore = new FailingSettingsStore(Path.Combine(dataDir, "settings.json"));
        var theme = new FakeThemeService();
        var localization = new LocalizationService();
        var gate = new AutomationSessionGate();
        var releaser = new StubReleaser();
        var hotkeys = new HotkeyManager(new StubRegistrar(), new StubController(), NullLogger<HotkeyManager>.Instance);
        var settingsCoordinator = new ApplicationSettingsCoordinator(settingsStore, theme, localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        settingsCoordinator.Initialize();

        var dashboard = new DashboardViewModel(new StubClickEngine(), new StubMouseInput(), new StubScreenInfo(), new StubPicker(), localization, gate: gate);
        var advanced = new AdvancedViewModel(new StubSequenceEngine(), new StubScreenInfo(), new StubPicker(), new StubPreview(), localization, gate);
        var coordinator = new ProfileCoordinator(
            profileStore,
            gate,
            [releaser],
            dashboard,
            advanced,
            settingsCoordinator,
            NullLogger<ProfileCoordinator>.Instance);

        return (coordinator, profileStore, gate, releaser, dashboard, advanced, settingsCoordinator, hotkeys, settingsStore);
    }

    [Fact]
    public void Initialize_FirstLaunch_CreatesSingleDefaultProfileBeforeIndex()
    {
        var (coordinator, store, _, _, dashboard, advanced, settings, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "first-launch"));
        using var _ = coordinator;
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();

        Assert.Single(coordinator.Profiles);
        Assert.Equal("Default", coordinator.CurrentProfile.Name);
        Assert.Equal(coordinator.ActiveProfileId, coordinator.DefaultProfileId);
        Assert.Equal(["SaveProfile:" + coordinator.ActiveProfileId.ToString("N"), "SaveIndex"], store.CallOrder);
        Assert.Equal("100", dashboard.Milliseconds);
        Assert.Equal("10", dashboard.ClickCountText);
        Assert.Equal(RepeatMode.Once, advanced.SelectedRepeat);
    }

    [Fact]
    public void Initialize_InterruptedInitAndCorruptIndexAndCorruptSibling_RecoversValidProfileWithoutDeletingCorrupt()
    {
        var dataDir = Path.Combine(_tempDir, "recover");
        var innerStore = new JsonProfileStore(new TestPathProvider(dataDir));
        var valid = AutomationProfile.CreateDefault("Default", new DateTimeOffset(2026, 12, 11, 7, 0, 0, TimeSpan.Zero));
        innerStore.SaveProfile(valid);

        var corruptId = Guid.NewGuid();
        var corruptPath = innerStore.GetProfilePath(corruptId);
        File.WriteAllText(corruptPath, "{corrupt-profile", Encoding.UTF8);
        File.WriteAllText(innerStore.IndexPath, "{corrupt-index", Encoding.UTF8);

        var (coordinator, _, _, _, dashboard, advanced, settings, hotkeys, _) = CreateHarness(dataDir);
        using var _ = coordinator;
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();

        Assert.Single(coordinator.Profiles);
        Assert.Equal(valid.Id, coordinator.ActiveProfileId);
        Assert.Equal("{corrupt-profile", File.ReadAllText(corruptPath, Encoding.UTF8));
        Assert.Equal(valid.Id, innerStore.LoadIndex()!.ActiveProfileId);
    }

    [Fact]
    public async Task Lifecycle_CreateDuplicateRenameImportExportAndDelete_WorksAndProtectsLastProfile()
    {
        var (coordinator, _, _, _, dashboard, advanced, settings, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "lifecycle"));
        using var _ = coordinator;
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();
        var defaultId = coordinator.ActiveProfileId;

        // Cannot delete last profile
        var deleteLast = await coordinator.DeleteProfileAsync(defaultId);
        Assert.False(deleteLast.Succeeded);
        Assert.Equal(ProfileOperationStatus.CannotDeleteLastProfile, deleteLast.Status);

        // Create activates new profile
        var created = await coordinator.CreateProfileAsync("  Farming  ");
        Assert.True(created.Succeeded);
        Assert.Equal("Farming", created.Profile!.Name);
        Assert.Equal(created.Profile.Id, coordinator.ActiveProfileId);

        // Invalid name rejected
        Assert.Equal(ProfileOperationStatus.ValidationFailed, coordinator.RenameProfile(created.Profile.Id, "   ").Status);
        Assert.Equal(ProfileOperationStatus.ValidationFailed, coordinator.RenameProfile(created.Profile.Id, new string('x', 81)).Status);

        // Rename preserves Id
        var renamed = coordinator.RenameProfile(created.Profile.Id, "Boss Fight");
        Assert.True(renamed.Succeeded);
        Assert.Equal(created.Profile.Id, renamed.Profile!.Id);
        Assert.Equal("Boss Fight", coordinator.CurrentProfile.Name);

        // Duplicate uses new Id
        var duplicated = coordinator.DuplicateProfile(created.Profile.Id);
        Assert.True(duplicated.Succeeded);
        Assert.NotEqual(created.Profile.Id, duplicated.Profile!.Id);

        // Export does not change Id or active state
        var exported = coordinator.ExportProfile(created.Profile.Id);
        Assert.True(exported.Succeeded);
        Assert.Equal(created.Profile.Id, coordinator.ActiveProfileId);

        // Import assigns new Id and does not overwrite
        var imported = coordinator.ImportProfile(exported.Value!);
        Assert.True(imported.Succeeded);
        Assert.NotEqual(created.Profile.Id, imported.Profile!.Id);

        // Delete active switches back to Default
        var deletedActive = await coordinator.DeleteProfileAsync(created.Profile.Id);
        Assert.True(deletedActive.Succeeded);
        Assert.Equal(defaultId, coordinator.ActiveProfileId);
    }

    [Fact]
    public async Task SwitchProfileAsync_HydratesViewModelsAndIsBlockedWhileBusyOrHeld()
    {
        var (coordinator, _, gate, releaser, dashboard, advanced, settings, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "switch"));
        using var _ = coordinator;
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();
        var profileAId = coordinator.ActiveProfileId;

        dashboard.Milliseconds = "250";
        dashboard.SelectedButton = MouseButton.Right;
        advanced.SequenceEditor.LoadSteps([new SequenceAction(SequenceActionType.Delay, DelayAfter: TimeSpan.FromMilliseconds(300))]);
        await coordinator.FlushAsync();

        var createdB = await coordinator.CreateProfileAsync("Profile B");
        Assert.True(createdB.Succeeded);
        Assert.Equal("100", dashboard.Milliseconds);
        Assert.Equal(MouseButton.Left, dashboard.SelectedButton);
        Assert.Empty(advanced.SequenceEditor.Steps);

        // Busy checks: automation, recording, picking, held inputs
        Assert.True(gate.TryAcquire());
        Assert.Equal(ProfileOperationStatus.Busy, (await coordinator.SwitchProfileAsync(profileAId)).Status);
        gate.Release();

        using (gate.TryBeginRecording())
        {
            Assert.Equal(ProfileOperationStatus.Busy, (await coordinator.SwitchProfileAsync(profileAId)).Status);
        }

        using (gate.TryBeginPicking())
        {
            Assert.Equal(ProfileOperationStatus.Busy, (await coordinator.SwitchProfileAsync(profileAId)).Status);
        }

        releaser.HasHeldInputs = true;
        Assert.Equal(ProfileOperationStatus.Busy, (await coordinator.SwitchProfileAsync(profileAId)).Status);
        releaser.HasHeldInputs = false;

        // Successful switch back to A restores A's settings without touching F9 or settings
        var backToA = await coordinator.SwitchProfileAsync(profileAId);
        Assert.True(backToA.Succeeded);
        Assert.Equal("250", dashboard.Milliseconds);
        Assert.Equal(MouseButton.Right, dashboard.SelectedButton);
        Assert.Single(advanced.SequenceEditor.Steps);
        Assert.Equal(new HotkeyBinding(HotkeyModifiers.None, HotkeyDefaults.VkF9), hotkeys.Get(HotkeyAction.EmergencyStop).Binding);
    }

    [Fact]
    public async Task SwitchProfileAsync_RollsBackOnSaveProfileCorruptTargetOrSaveIndexFailure()
    {
        var (coordinator, store, gate, _, dashboard, advanced, settings, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "rollback"));
        using var _ = coordinator;
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();
        var profileAId = coordinator.ActiveProfileId;
        var createdB = await coordinator.CreateProfileAsync("Profile B");
        var profileBId = createdB.Profile!.Id;
        await coordinator.SwitchProfileAsync(profileAId);

        dashboard.Milliseconds = "400";
        await coordinator.FlushAsync();

        // 1. SaveProfile failure aborts before touching UI or index
        store.FailSaveProfile = true;
        var saveFail = await coordinator.SwitchProfileAsync(profileBId);
        Assert.False(saveFail.Succeeded);
        Assert.Equal(ProfileOperationStatus.PersistenceFailed, saveFail.Status);
        Assert.Equal(profileAId, coordinator.ActiveProfileId);
        Assert.Equal("400", dashboard.Milliseconds);
        store.FailSaveProfile = false;

        // 2. SaveIndex failure rolls back Dashboard/Advanced and ActiveProfileId to A
        store.FailSaveIndex = true;
        var indexFail = await coordinator.SwitchProfileAsync(profileBId);
        Assert.False(indexFail.Succeeded);
        Assert.Equal(ProfileOperationStatus.PersistenceFailed, indexFail.Status);
        Assert.Equal(profileAId, coordinator.ActiveProfileId);
        Assert.Equal("400", dashboard.Milliseconds);
        store.FailSaveIndex = false;

        // 3. Corrupt target profile aborts switch
        File.WriteAllText(store.GetProfilePath(profileBId), "{corrupt", Encoding.UTF8);
        var corruptTarget = await coordinator.SwitchProfileAsync(profileBId);
        Assert.False(corruptTarget.Succeeded);
        Assert.Equal(ProfileOperationStatus.ValidationFailed, corruptTarget.Status);
        Assert.Equal(profileAId, coordinator.ActiveProfileId);
        Assert.Equal("400", dashboard.Milliseconds);

        // Reservation must be released after failures
        Assert.False(gate.IsBlocked);
    }

    [Fact]
    public async Task DeleteProfileAsync_ActiveProfile_DeleteFailureAfterIndexUpdate_RestoresIndexAndViewModels()
    {
        var (coordinator, store, gate, _, dashboard, advanced, settings, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "del-fail-delete"));
        using var _ = coordinator;
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();
        var profileAId = coordinator.ActiveProfileId;
        var createdB = await coordinator.CreateProfileAsync("Profile B");
        var profileBId = createdB.Profile!.Id;
        dashboard.Milliseconds = "333";
        await coordinator.FlushAsync();

        store.FailDeleteProfile = true;
        var result = await coordinator.DeleteProfileAsync(profileBId);

        Assert.False(result.Succeeded);
        Assert.Equal(ProfileOperationStatus.PersistenceFailed, result.Status);
        Assert.Equal(profileBId, coordinator.ActiveProfileId);
        Assert.Equal(profileBId, coordinator.CurrentProfile.Id);
        Assert.Equal(profileAId, coordinator.DefaultProfileId);
        Assert.Equal(2, coordinator.Profiles.Count);
        Assert.Equal("333", dashboard.Milliseconds);
        Assert.True(File.Exists(store.GetProfilePath(profileBId)));
        var index = store.LoadIndex()!;
        Assert.Equal(profileBId, index.ActiveProfileId);
        Assert.Equal(profileAId, index.DefaultProfileId);
        Assert.False(gate.IsBlocked);
    }

    [Fact]
    public async Task DeleteProfileAsync_ActiveProfile_SaveIndexFailure_RollsBackViewModelsAndPreservesFile()
    {
        var (coordinator, store, gate, _, dashboard, advanced, settings, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "del-fail-index"));
        using var _ = coordinator;
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();
        var profileAId = coordinator.ActiveProfileId;
        var createdB = await coordinator.CreateProfileAsync("Profile B");
        var profileBId = createdB.Profile!.Id;
        dashboard.Milliseconds = "444";
        await coordinator.FlushAsync();

        store.FailSaveIndex = true;
        var result = await coordinator.DeleteProfileAsync(profileBId);

        Assert.False(result.Succeeded);
        Assert.Equal(ProfileOperationStatus.PersistenceFailed, result.Status);
        Assert.Equal(profileBId, coordinator.ActiveProfileId);
        Assert.Equal("444", dashboard.Milliseconds);
        Assert.True(File.Exists(store.GetProfilePath(profileBId)));
        Assert.Equal(profileBId, store.LoadIndex()!.ActiveProfileId);
        Assert.Equal(profileAId, coordinator.DefaultProfileId);
        Assert.False(gate.IsBlocked);
    }

    [Fact]
    public async Task DeleteProfileAsync_DefaultProfile_ReassignsDefaultProfileIdAndUpdatesIndex()
    {
        var (coordinator, store, _, _, dashboard, advanced, settings, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "del-default"));
        using var _ = coordinator;
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();
        var defaultId = coordinator.DefaultProfileId;
        var createdB = await coordinator.CreateProfileAsync("Profile B");
        var profileBId = createdB.Profile!.Id;

        var deleted = await coordinator.DeleteProfileAsync(defaultId);

        Assert.True(deleted.Succeeded);
        Assert.Single(coordinator.Profiles);
        Assert.Equal(profileBId, coordinator.DefaultProfileId);
        Assert.Equal(profileBId, coordinator.ActiveProfileId);
        Assert.False(File.Exists(store.GetProfilePath(defaultId)));
        var index = store.LoadIndex()!;
        Assert.Equal(profileBId, index.DefaultProfileId);
        Assert.Equal(profileBId, index.ActiveProfileId);
    }

    [Fact]
    public async Task DeleteProfileAsync_ConcurrentDeletesWithTwoProfiles_OnlyOneSucceeds()
    {
        var (coordinator, store, gate, _, dashboard, advanced, settings, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "concurrent-del"));
        using var _ = coordinator;
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();
        var idA = coordinator.ActiveProfileId;
        var createdB = await coordinator.CreateProfileAsync("Profile B");
        var idB = createdB.Profile!.Id;

        using var enteredDelete = new ManualResetEventSlim(false);
        using var releaseDelete = new ManualResetEventSlim(false);
        store.OnDeleteProfile = _ =>
        {
            enteredDelete.Set();
            releaseDelete.Wait(TimeSpan.FromSeconds(5));
        };

        var task1 = Task.Run(() => coordinator.DeleteProfileAsync(idA));
        Assert.True(enteredDelete.Wait(TimeSpan.FromSeconds(5)));

        var task2 = Task.Run(() => coordinator.DeleteProfileAsync(idB));
        releaseDelete.Set();

        var results = await Task.WhenAll(task1, task2);
        Assert.Single(results, r => r.Succeeded);
        Assert.Single(results, r => !r.Succeeded && r.Status == ProfileOperationStatus.CannotDeleteLastProfile);
        Assert.Single(coordinator.Profiles);
        Assert.False(gate.IsBlocked);
    }

    [Fact]
    public async Task SetDefaultProfile_ConcurrentWithSwitchProfileAsync_KeepsIndexConsistent()
    {
        var (coordinator, store, _, _, dashboard, advanced, settings, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "race-default-switch"));
        using var _ = coordinator;
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();
        var idA = coordinator.ActiveProfileId;
        var idB = (await coordinator.CreateProfileAsync("Profile B")).Profile!.Id;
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

        var switchTask = Task.Run(() => coordinator.SwitchProfileAsync(idB));
        Assert.True(insideLoad.Wait(TimeSpan.FromSeconds(5)));

        var setDefaultTask = Task.Run(() => coordinator.SetDefaultProfile(idB));
        releaseLoad.Set();

        var switchResult = await switchTask;
        var setDefaultResult = await setDefaultTask;

        Assert.True(switchResult.Succeeded);
        Assert.True(setDefaultResult.Succeeded);
        var index = store.LoadIndex()!;
        Assert.Equal(coordinator.ActiveProfileId, index.ActiveProfileId);
        Assert.Equal(coordinator.DefaultProfileId, index.DefaultProfileId);
        Assert.Equal(idB, index.ActiveProfileId);
        Assert.Equal(idB, index.DefaultProfileId);
    }

    [Fact]
    public async Task RenameProfile_ActiveProfileRacingWithAutoSave_PreservesBothNameAndSettings()
    {
        var (coordinator, store, _, _, dashboard, advanced, settings, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "race-rename-autosave"));
        using var _ = coordinator;
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();
        var activeId = coordinator.ActiveProfileId;

        using var insideAutoSave = new ManualResetEventSlim(false);
        using var releaseAutoSave = new ManualResetEventSlim(false);
        var hookedFirstSave = 0;
        store.OnSaveProfile = p =>
        {
            if (p.Id == activeId && Interlocked.Exchange(ref hookedFirstSave, 1) == 0)
            {
                insideAutoSave.Set();
                releaseAutoSave.Wait(TimeSpan.FromSeconds(5));
            }
        };

        dashboard.Milliseconds = "777";
        Assert.True(insideAutoSave.Wait(TimeSpan.FromSeconds(5)));

        var renameTask = Task.Run(() => coordinator.RenameProfile(activeId, "Renamed Active"));
        releaseAutoSave.Set();

        var renameResult = await renameTask;
        await coordinator.FlushAsync();

        Assert.True(renameResult.Succeeded);
        Assert.Equal("Renamed Active", coordinator.CurrentProfile.Name);
        var onDisk = store.LoadProfile(activeId)!;
        Assert.Equal("Renamed Active", onDisk.Name);
        Assert.Equal(TimeSpan.FromMilliseconds(777), onDisk.Basic.Interval);
    }

    [Fact]
    public async Task SwitchProfileAsync_ConcurrentCalls_BothCompleteCleanlyAndStayConsistent()
    {
        var (coordinator, store, gate, _, dashboard, advanced, settings, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "concurrent-switch"));
        using var _ = coordinator;
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();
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

        var taskB = Task.Run(() => coordinator.SwitchProfileAsync(idB));
        Assert.True(insideLoad.Wait(TimeSpan.FromSeconds(5)));

        var taskC = Task.Run(() => coordinator.SwitchProfileAsync(idC));
        releaseLoad.Set();

        var results = await Task.WhenAll(taskB, taskC);
        Assert.All(results, r => Assert.True(r.Succeeded));
        Assert.Equal(idC, coordinator.ActiveProfileId);
        Assert.Equal(idC, store.LoadIndex()!.ActiveProfileId);
        Assert.False(gate.IsBlocked);
    }

    [Fact]
    public async Task CreateProfileAsync_ActivationFails_CleansUpOrphanProfileAndPreservesIndex()
    {
        var (coordinator, store, gate, _, dashboard, advanced, settings, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "create-fail"));
        using var _ = coordinator;
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();
        var originalId = coordinator.ActiveProfileId;

        store.FailSaveIndex = true;
        var result = await coordinator.CreateProfileAsync("Orphan Candidate");

        Assert.False(result.Succeeded);
        Assert.Equal(ProfileOperationStatus.PersistenceFailed, result.Status);
        Assert.Single(coordinator.Profiles);
        Assert.Equal(originalId, coordinator.ActiveProfileId);
        Assert.Single(store.ListProfiles());
        Assert.Equal(originalId, store.LoadIndex()!.ActiveProfileId);
        Assert.False(gate.IsBlocked);
    }

    [Fact]
    public async Task FlushAsync_OnSaveFailure_DoesNotAdvanceSavedVersionSurfacesErrorAndRetriesSuccessfully()
    {
        var (coordinator, store, _, _, dashboard, advanced, settings, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "flush-retry"));
        using var _ = coordinator;
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();
        var activeId = coordinator.ActiveProfileId;
        var idB = (await coordinator.CreateProfileAsync("Profile B")).Profile!.Id;
        await coordinator.SwitchProfileAsync(activeId);

        var failedEvents = 0;
        coordinator.OperationFailed += (_, _) => Interlocked.Increment(ref failedEvents);

        store.FailSaveProfile = true;
        dashboard.Milliseconds = "555";

        // 1. FlushAsync surfaces persistence failure instead of silently succeeding
        await Assert.ThrowsAsync<IOException>(() => coordinator.FlushAsync());
        Assert.True(failedEvents >= 1);
        Assert.IsType<IOException>(coordinator.LastError);

        // 2. SwitchProfileAsync refuses to proceed while pending auto-save failed
        var switchWhileFailed = await coordinator.SwitchProfileAsync(idB);
        Assert.False(switchWhileFailed.Succeeded);
        Assert.Equal(ProfileOperationStatus.PersistenceFailed, switchWhileFailed.Status);
        Assert.Equal(activeId, coordinator.ActiveProfileId);

        // 3. Once storage recovers, explicit FlushAsync retry persists latest snapshot
        store.FailSaveProfile = false;
        dashboard.Milliseconds = "666";
        await coordinator.FlushAsync();

        var persisted = store.LoadProfile(activeId)!;
        Assert.Equal(TimeSpan.FromMilliseconds(666), persisted.Basic.Interval);
    }

    [Fact]
    public async Task Dispose_WhileLifecycleOperationActive_DoesNotThrowOrCorruptAndBlocksNewOperations()
    {
        var (coordinator, store, _, _, dashboard, advanced, settings, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "dispose-active"));
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();
        var idA = coordinator.ActiveProfileId;
        var idB = (await coordinator.CreateProfileAsync("Profile B")).Profile!.Id;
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

        var inFlight = Task.Run(() => coordinator.SwitchProfileAsync(idB));
        Assert.True(insideLoad.Wait(TimeSpan.FromSeconds(5)));

        coordinator.Dispose();
        releaseLoad.Set();

        var inFlightResult = await inFlight;
        Assert.True(inFlightResult.Succeeded);

        await Assert.ThrowsAsync<ObjectDisposedException>(() => coordinator.SwitchProfileAsync(idA));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => coordinator.CreateProfileAsync("After Dispose"));
        Assert.Throws<ObjectDisposedException>(() => coordinator.SetDefaultProfile(idA));
    }

    [Fact]
    public async Task ShutdownFlush_WithPendingFailedWrites_SurfacesFailureAndAllowsDispose()
    {
        var (coordinator, store, _, _, dashboard, advanced, settings, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "shutdown-fail"));
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();
        store.FailSaveProfile = true;
        dashboard.Milliseconds = "888";

        var ex = await Assert.ThrowsAsync<IOException>(() => coordinator.FlushAsync());
        Assert.Contains("Simulated SaveProfile failure", ex.Message);

        // Dispose after failed shutdown flush completes cleanly without throwing
        coordinator.Dispose();
    }

    [Fact]
    public async Task DuplicateProfile_SequentialAndCaseInsensitive_IncrementsCopySuffixAndPreservesData()
    {
        var (coordinator, store, _, _, dashboard, advanced, settings, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "dup-seq"));
        using var _ = coordinator;
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();
        var defaultId = coordinator.ActiveProfileId;
        dashboard.Milliseconds = "275";
        dashboard.SelectedButton = MouseButton.Right;
        await coordinator.FlushAsync();

        var originalBefore = store.LoadProfile(defaultId)!;

        // First three sequential duplicates: (Copy), (Copy 2), (Copy 3)
        var copy1 = coordinator.DuplicateProfile(defaultId);
        var copy2 = coordinator.DuplicateProfile(defaultId);
        var copy3 = coordinator.DuplicateProfile(defaultId);

        Assert.True(copy1.Succeeded);
        Assert.True(copy2.Succeeded);
        Assert.True(copy3.Succeeded);
        Assert.Equal("Default (Copy)", copy1.Profile!.Name);
        Assert.Equal("Default (Copy 2)", copy2.Profile!.Name);
        Assert.Equal("Default (Copy 3)", copy3.Profile!.Name);

        // Case-insensitive collision detection skips existing differently-cased copy name
        var seededUpper = await coordinator.CreateProfileAsync("DEFAULT (COPY 4)");
        Assert.True(seededUpper.Succeeded);
        await coordinator.SwitchProfileAsync(defaultId);

        var copy5 = coordinator.DuplicateProfile(defaultId);
        Assert.True(copy5.Succeeded);
        Assert.Equal("Default (Copy 5)", copy5.Profile!.Name);

        // Existing IDs and copied Basic/Advanced data remain intact and distinct
        var distinctIds = new[] { defaultId, copy1.Profile.Id, copy2.Profile.Id, copy3.Profile.Id, copy5.Profile.Id }.Distinct().Count();
        Assert.Equal(5, distinctIds);
        Assert.Equal(originalBefore.Basic, copy1.Profile.Basic);
        Assert.Equal(originalBefore.Advanced, copy1.Profile.Advanced);
        Assert.Equal(originalBefore.Basic, store.LoadProfile(defaultId)!.Basic);
        Assert.Equal("Default", store.LoadProfile(defaultId)!.Name);
    }

    [Fact]
    public async Task DuplicateProfile_SourceWithCopySuffix_FollowsOptionAAndManualNameStillWorks()
    {
        var (coordinator, _, _, _, dashboard, advanced, settings, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "dup-option-a"));
        using var _ = coordinator;
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();
        var defaultId = coordinator.ActiveProfileId;

        var firstCopy = coordinator.DuplicateProfile(defaultId);
        Assert.True(firstCopy.Succeeded);
        Assert.Equal("Default (Copy)", firstCopy.Profile!.Name);

        // Option A: duplicating "Default (Copy)" appends " (Copy)", then " (Copy 2)" on collision
        var copyOfCopy1 = coordinator.DuplicateProfile(firstCopy.Profile.Id);
        var copyOfCopy2 = coordinator.DuplicateProfile(firstCopy.Profile.Id);

        Assert.True(copyOfCopy1.Succeeded);
        Assert.True(copyOfCopy2.Succeeded);
        Assert.Equal("Default (Copy) (Copy)", copyOfCopy1.Profile!.Name);
        Assert.Equal("Default (Copy) (Copy 2)", copyOfCopy2.Profile!.Name);
        Assert.Equal("Default (Copy)", coordinator.Profiles.Single(p => p.Id == firstCopy.Profile.Id).Name);

        // Existing manual newName behavior remains unchanged
        var manual = coordinator.DuplicateProfile(defaultId, "Custom Copy Name");
        Assert.True(manual.Succeeded);
        Assert.Equal("Custom Copy Name", manual.Profile!.Name);
    }

    [Fact]
    public async Task DuplicateProfile_LongNameAndMultiDigitSuffix_StaysWithinMaxLengthAndValid()
    {
        var (coordinator, store, _, _, dashboard, advanced, settings, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "dup-long-multi"));
        using var _ = coordinator;
        using var __ = dashboard;
        using var ___ = advanced;
        using var ____ = settings;
        using var _____ = hotkeys;

        coordinator.Initialize();
        var longName = new string('A', AutomationProfile.MaxNameLength);
        var created = await coordinator.CreateProfileAsync(longName);
        Assert.True(created.Succeeded);

        // Create 11 duplicates to exercise single-digit, "(Copy 10)", and collision with "(Copy 10)" -> "(Copy 11)"
        var names = new List<string>();
        for (var i = 0; i < 11; i++)
        {
            var dup = coordinator.DuplicateProfile(created.Profile!.Id);
            Assert.True(dup.Succeeded);
            Assert.InRange(dup.Profile!.Name.Length, 1, AutomationProfile.MaxNameLength);
            var validated = dup.Profile.NormalizeAndValidate();
            Assert.Equal(dup.Profile.Name, validated.Name);

            var persisted = store.LoadProfile(dup.Profile.Id);
            Assert.NotNull(persisted);
            Assert.Equal(dup.Profile.Name, persisted!.Name);
            Assert.InRange(persisted.Name.Length, 1, AutomationProfile.MaxNameLength);

            names.Add(dup.Profile.Name);
        }

        Assert.Equal(11, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.EndsWith(" (Copy)", names[0], StringComparison.Ordinal);
        Assert.EndsWith(" (Copy 2)", names[1], StringComparison.Ordinal);
        Assert.EndsWith(" (Copy 10)", names[9], StringComparison.Ordinal);
        Assert.EndsWith(" (Copy 11)", names[10], StringComparison.Ordinal);

        // Truncation + TrimEnd with interior spaces never produces empty or double-spaced invalid candidates
        var spacedBase = "X" + new string(' ', 75) + "Y";
        var builtFromSpaced = ProfileCoordinator.BuildCopyName(spacedBase, [spacedBase]);
        Assert.Equal("X (Copy)", builtFromSpaced);

        var builtFromWhitespace = ProfileCoordinator.BuildCopyName("   ", ["(Copy)"]);
        Assert.Equal("(Copy 2)", builtFromWhitespace);
    }
}
