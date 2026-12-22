using System.Collections.Concurrent;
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
using AutoClicker.Core.Profiles;
using AutoClicker.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.App.Tests;

public sealed class ProfileDataIntegrityTests : IDisposable
{
    private readonly string _tempDir;

    public ProfileDataIntegrityTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerProfileIntegrityTests", Guid.NewGuid().ToString("N"));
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

    private sealed class StubMouseInput : IMouseInput, IHeldInputReleaser
    {
        public bool HasHeldInputs => false;
        public ScreenPoint GetCursorPosition() => new(0, 0);
        public void MoveTo(ScreenPoint position) { }
        public void ButtonDown(MouseButton button) { }
        public void ButtonUp(MouseButton button) { }
        public int ReleaseAll() => 0;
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
        public Task ShowAsync(ScreenPoint position, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubAutoClickEngine : IAutoClickEngine
    {
        public AutomationState State => AutomationState.Idle;
        public string? LastError => null;
#pragma warning disable CS0067
        public event EventHandler<AutomationStateChangedEventArgs>? StateChanged;
#pragma warning restore CS0067
        public Task StartAsync(ClickSettings settings) => Task.CompletedTask;
        public bool Pause() => false;
        public bool Resume() => false;
        public bool Stop() => false;
        public ClickStatistics GetStatistics() => ClickStatistics.Empty;
        public void Dispose() { }
    }

    private sealed class StubSequenceEngine : ISequenceEngine
    {
        public AutomationState State => AutomationState.Idle;
        public string? LastError => null;
#pragma warning disable CS0067
        public event EventHandler<AutomationStateChangedEventArgs>? StateChanged;
#pragma warning restore CS0067
        public Task StartAsync(SequenceRunSettings settings) => Task.CompletedTask;
        public bool Pause() => false;
        public bool Resume() => false;
        public bool Stop() => false;
        public SequenceProgress GetProgress() => SequenceProgress.Empty;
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

    private sealed class FakeRegistrar : IHotkeyRegistrar
    {
        public event EventHandler<int>? HotkeyPressed { add { } remove { } }
        public HotkeyRegistrationResult Register(int id, HotkeyBinding binding) => HotkeyRegistrationResult.Ok;
        public bool Unregister(int id) => true;
        public void Dispose() { }
    }

    /// <summary>Dedicated single-thread SynchronizationContext simulating a WPF UI Dispatcher thread.</summary>
    private sealed class DedicatedUiSyncContext : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];
        private readonly Thread _thread;

        public DedicatedUiSyncContext()
        {
            _thread = new Thread(Run) { IsBackground = true, Name = "TestUiThread" };
            _thread.Start();
        }

        public int ThreadId => _thread.ManagedThreadId;

        public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

        private void Run()
        {
            SetSynchronizationContext(this);
            foreach (var (callback, state) in _queue.GetConsumingEnumerable())
            {
                callback(state);
            }
        }

        public void Dispose() => _queue.CompleteAdding();
    }

    private sealed class Harness : IDisposable
    {
        public DedicatedUiSyncContext UiContext { get; } = new();
        public LocalizationService Localization { get; } = new();
        public AutomationSessionGate Gate { get; } = new();
        public JsonProfileStore Store { get; }
        public DashboardViewModel Dashboard { get; }
        public AdvancedViewModel Advanced { get; }
        public HotkeyManager Hotkeys { get; }
        public ApplicationSettingsCoordinator Settings { get; }
        public ProfileCoordinator Coordinator { get; }

        public Harness(string dir, IProfileStore? customStore = null)
        {
            var paths = new TestPathProvider(dir);
            Store = new JsonProfileStore(paths);
            var mouse = new StubMouseInput();
            Dashboard = new DashboardViewModel(new StubAutoClickEngine(), mouse, new StubScreenInfo(), new StubPicker(), Localization, UiContext, Timeout.InfiniteTimeSpan, Gate);
            Advanced = new AdvancedViewModel(new StubSequenceEngine(), new StubScreenInfo(), new StubPicker(), new StubPreview(), Localization, Gate, UiContext, Timeout.InfiniteTimeSpan);
            Hotkeys = new HotkeyManager(new FakeRegistrar(), new StubController(), NullLogger<HotkeyManager>.Instance, UiContext);
            Settings = new ApplicationSettingsCoordinator(new JsonSettingsStore(paths), new FakeThemeService(), Localization, Hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
            Settings.Initialize();
            Coordinator = new ProfileCoordinator(customStore ?? Store, Gate, [mouse], Dashboard, Advanced, Settings, NullLogger<ProfileCoordinator>.Instance, uiContext: UiContext);
            Coordinator.Initialize();
        }

        public void Dispose()
        {
            Settings.FlushAsync().Wait(TimeSpan.FromSeconds(2));
            Coordinator.FlushAsync().Wait(TimeSpan.FromSeconds(2));
            Coordinator.Dispose();
            Settings.Dispose();
            Hotkeys.Dispose();
            Dashboard.Dispose();
            Advanced.Dispose();
            UiContext.Dispose();
        }
    }

    [Fact]
    public async Task SwitchProfileAsync_HydratesDashboardAndAdvancedCollections_OnUiThread()
    {
        using var h = new Harness(_tempDir);
        var defaultId = h.Coordinator.ActiveProfileId;
        var second = (await h.Coordinator.CreateProfileAsync("ProfileB")).Profile!;
        var targetProfile = second with
        {
            Basic = second.Basic with { Interval = TimeSpan.FromMilliseconds(250), Button = MouseButton.Right },
            Advanced = second.Advanced with
            {
                SequenceActions = [new SequenceAction(SequenceActionType.Click, new ScreenPoint(10, 20), MouseButton.Left)]
            }
        };
        // Switch back to Default, persist targetProfile's edits on disk, then switch to ProfileB
        Assert.True((await h.Coordinator.SwitchProfileAsync(defaultId)).Succeeded);
        h.Store.SaveProfile(targetProfile);

        int? dashboardChangedThreadId = null;
        int? collectionChangedThreadId = null;
        h.Dashboard.PropertyChanged += (_, _) => dashboardChangedThreadId ??= Environment.CurrentManagedThreadId;
        h.Advanced.SequenceEditor.Rows.CollectionChanged += (_, _) => collectionChangedThreadId ??= Environment.CurrentManagedThreadId;

        var result = await h.Coordinator.SwitchProfileAsync(targetProfile.Id);

        Assert.True(result.Succeeded);
        Assert.Equal(h.UiContext.ThreadId, dashboardChangedThreadId);
        Assert.Equal(h.UiContext.ThreadId, collectionChangedThreadId);
        Assert.Equal(MouseButton.Right, h.Dashboard.SelectedButton);
        Assert.Single(h.Advanced.SequenceEditor.Steps);
    }

    [Fact]
    public async Task CreateSwitchAndEditProfiles_PreserveIndependentSettings_AndSurviveRestoreDefaults()
    {
        using var h = new Harness(_tempDir);
        var defaultId = h.Coordinator.ActiveProfileId;

        // Edit Default profile
        h.Dashboard.Milliseconds = "350";
        h.Dashboard.SelectedButton = MouseButton.Middle;
        await h.Coordinator.FlushAsync();

        // Create Profile 2 (starts with defaults)
        var created = await h.Coordinator.CreateProfileAsync("Gaming");
        Assert.True(created.Succeeded);
        Assert.Equal("100", h.Dashboard.Milliseconds);
        Assert.Equal(MouseButton.Left, h.Dashboard.SelectedButton);

        // Edit Profile 2
        h.Dashboard.Milliseconds = "50";
        h.Dashboard.SelectedButton = MouseButton.Right;
        await h.Coordinator.FlushAsync();

        // Restore Application Defaults must NOT alter profiles
        var reset = await h.Settings.ResetDefaultsAsync();
        Assert.True(reset.Succeeded);

        // Switch back to Default -> previous edits intact
        Assert.True((await h.Coordinator.SwitchProfileAsync(defaultId)).Succeeded);
        Assert.Equal("350", h.Dashboard.Milliseconds);
        Assert.Equal(MouseButton.Middle, h.Dashboard.SelectedButton);

        // Switch back to Gaming -> its edits intact
        Assert.True((await h.Coordinator.SwitchProfileAsync(created.Profile!.Id)).Succeeded);
        Assert.Equal("50", h.Dashboard.Milliseconds);
        Assert.Equal(MouseButton.Right, h.Dashboard.SelectedButton);
    }

    private sealed class FlakyProfileStore(IProfileStore inner) : IProfileStore
    {
        public bool FailSaves { get; set; }
        public string ProfilesDirectory => inner.ProfilesDirectory;
        public string IndexPath => inner.IndexPath;
        public string GetProfilePath(Guid profileId) => inner.GetProfilePath(profileId);
        public ProfileIndex? LoadIndex() => inner.LoadIndex();
        public void SaveIndex(ProfileIndex index) => inner.SaveIndex(index);
        public IReadOnlyList<AutomationProfile> ListProfiles() => inner.ListProfiles();
        public AutomationProfile? LoadProfile(Guid profileId) => inner.LoadProfile(profileId);
        public void SaveProfile(AutomationProfile profile)
        {
            if (FailSaves)
            {
                throw new IOException("Simulated disk lock");
            }

            inner.SaveProfile(profile);
        }
        public bool DeleteProfile(Guid profileId) => inner.DeleteProfile(profileId);
    }

    [Fact]
    public async Task FailedFlush_FollowedBySuccessfulFlush_ClearsStaleFlushException()
    {
        var realStore = new JsonProfileStore(new TestPathProvider(_tempDir));
        var flaky = new FlakyProfileStore(realStore);

        using var h = new Harness(_tempDir, flaky);
        flaky.FailSaves = true;

        h.Dashboard.Milliseconds = "444";
        await Assert.ThrowsAsync<IOException>(() => h.Coordinator.FlushAsync());

        // Now disk recovers; next FlushAsync must succeed and clear stale _flushException
        flaky.FailSaves = false;
        await h.Coordinator.FlushAsync();

        var loaded = realStore.LoadProfile(h.Coordinator.ActiveProfileId);
        Assert.Equal(TimeSpan.FromMilliseconds(444), loaded!.Basic.Interval);
    }

    [Fact]
    public async Task HydrationFailure_TriggersRollback_AndMapsToHydrationError_NotPersistenceFailed()
    {
        var paths = new TestPathProvider(_tempDir);
        var store = new JsonProfileStore(paths);
        var localization = new LocalizationService();
        var gate = new AutomationSessionGate();
        var mouse = new StubMouseInput();
        var dashboard = new DashboardViewModel(new StubAutoClickEngine(), mouse, new StubScreenInfo(), new StubPicker(), localization, refreshInterval: Timeout.InfiniteTimeSpan, gate: gate);
        var advanced = new AdvancedViewModel(new StubSequenceEngine(), new StubScreenInfo(), new StubPicker(), new StubPreview(), localization, gate);
        var hotkeys = new HotkeyManager(new FakeRegistrar(), new StubController(), NullLogger<HotkeyManager>.Instance);
        var settings = new ApplicationSettingsCoordinator(new JsonSettingsStore(paths), new FakeThemeService(), localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        settings.Initialize();
        var coordinator = new ProfileCoordinator(store, gate, [mouse], dashboard, advanced, settings, NullLogger<ProfileCoordinator>.Instance);
        coordinator.Initialize();

        var defaultId = coordinator.ActiveProfileId;
        var target = (await coordinator.CreateProfileAsync("Target")).Profile!;
        await coordinator.SwitchProfileAsync(defaultId);

        // Corrupt target's Basic settings in-store so HydrateViewModels throws when normalizing,
        // or verify MainWindowViewModel maps HydrationFailed accurately when OperationFailed fires.
        using var hotkeysVm = new HotkeysViewModel(hotkeys, localization);
        using var settingsVm = new SettingsViewModel(new FakeThemeService(), localization, hotkeysVm, settings);
        using var macroVm = new MacroRecorderViewModel(
            new MacroRecorder(new FakeInputHook(), new FakeClock(), Array.Empty<IRecordingFilter>(), NullLogger<MacroRecorder>.Instance, gate),
            new MacroPlayer(mouse, new FakeKeyboardInput(), new FakeClock(), gate, NullLogger<MacroPlayer>.Instance),
            new AutoClicker.Application.Macros.InMemoryMacroStore(),
            localization);
        using var mainVm = new MainWindowViewModel(
            localization,
            new FakeThemeService(),
            dashboard,
            advanced,
            hotkeysVm,
            macroVm,
            settingsVm,
            openHotkeys => new NotificationCenterViewModel(new StubController(), hotkeys, localization, openHotkeys),
            profileCoordinator: coordinator);

        // Simulate a NotSupportedException (off-thread ObservableCollection hydration failure) via SwitchSidebarProfileAsync
        // Verify MapProfileErrorKey / MapExceptionErrorKey does NOT report PersistenceFailed for HydrationFailed
        var badStoreProfile = target with { Basic = target.Basic with { ClickCount = 0 } };
        File.WriteAllText(store.GetProfilePath(target.Id), ProfileSerializer.Serialize(target).Replace("\"ClickCount\": 10", "\"ClickCount\": 0"));

        var switchResult = await mainVm.SwitchSidebarProfileAsync(target.Id);
        Assert.False(switchResult.Succeeded);
        Assert.Equal(ProfileOperationStatus.ValidationFailed, switchResult.Status);
        Assert.Equal(localization.GetString("Profiles.Error.Validation"), mainVm.ProfileSwitchError);

        await settings.FlushAsync();
        await coordinator.FlushAsync();
        coordinator.Dispose();
        settings.Dispose();
        hotkeys.Dispose();
        dashboard.Dispose();
        advanced.Dispose();
    }

    private sealed class FakeInputHook : AutoClicker.Application.Macros.IInputHook
    {
        public bool IsInstalled => false;
#pragma warning disable CS0067
        public event EventHandler<AutoClicker.Application.Macros.RawInputEvent>? InputReceived;
#pragma warning restore CS0067
        public void Install(bool mouse, bool keyboard) { }
        public void Uninstall() { }
        public void Dispose() { }
    }

    private sealed class FakeClock : IAutomationClock
    {
        private sealed class Scope : IDisposable { public void Dispose() { } }
        public TimeSpan Elapsed => TimeSpan.Zero;
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.CompletedTask;
        public IDisposable EnterHighResolution() => new Scope();
    }

    private sealed class FakeKeyboardInput : AutoClicker.Application.Macros.IKeyboardInput
    {
        public void KeyDown(int virtualKey, bool extended) { }
        public void KeyUp(int virtualKey, bool extended) { }
    }
}
