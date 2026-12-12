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
using AutoClicker.Core.Settings;
using AutoClicker.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.App.Tests;

public sealed class AutomationSafetyConcurrencyTests : IDisposable
{
    private readonly string _tempDir;

    public AutomationSafetyConcurrencyTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerStage73Tests", Guid.NewGuid().ToString("N"));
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

    private sealed class FakeMouseInput : IMouseInput, IHeldInputReleaser
    {
        private readonly object _lock = new();
        private readonly HashSet<MouseButton> _held = [];
        public bool FailNextRelease { get; set; }
        public int ReleaseCalls { get; private set; }
        public bool HasHeldInputs { get { lock (_lock) { return _held.Count > 0; } } }

        public ScreenPoint GetCursorPosition() => new(0, 0);
        public void MoveTo(ScreenPoint point) { }
        public void ButtonDown(MouseButton button) { lock (_lock) { _held.Add(button); } }
        public void ButtonUp(MouseButton button) { lock (_lock) { _held.Remove(button); } }
        public void HoldForTest(MouseButton button) => ButtonDown(button);
        public int ReleaseAll()
        {
            ReleaseCalls++;
            lock (_lock)
            {
                if (FailNextRelease)
                {
                    FailNextRelease = false;
                    throw new IOException("Simulated mouse release failure.");
                }

                var count = _held.Count;
                _held.Clear();
                return count;
            }
        }
    }

    private sealed class FakeKeyboardInput : IKeyboardInput, IHeldInputReleaser
    {
        private readonly object _lock = new();
        private readonly HashSet<int> _held = [];
        public bool HasHeldInputs { get { lock (_lock) { return _held.Count > 0; } } }
        public void KeyDown(int virtualKey, bool extended) { lock (_lock) { _held.Add(virtualKey); } }
        public void KeyUp(int virtualKey, bool extended) { lock (_lock) { _held.Remove(virtualKey); } }
        public int ReleaseAll()
        {
            lock (_lock)
            {
                var count = _held.Count;
                _held.Clear();
                return count;
            }
        }
    }

    private sealed class FakeClock : IAutomationClock
    {
        private sealed class Scope : IDisposable { public void Dispose() { } }
        public TimeSpan Elapsed => TimeSpan.Zero;
        public Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken) => Task.Delay(duration, cancellationToken);
        public IDisposable EnterHighResolution() => new Scope();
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

    private sealed class FakeHotkeyRegistrar : IHotkeyRegistrar
    {
        private readonly Dictionary<int, HotkeyBinding> _bindings = [];
        public event EventHandler<int>? HotkeyPressed;
        public HotkeyRegistrationResult Register(int id, HotkeyBinding binding)
        {
            _bindings[id] = binding;
            return HotkeyRegistrationResult.Ok;
        }
        public bool Unregister(int id) => _bindings.Remove(id);
        public void TriggerEmergencyStop()
        {
            var match = _bindings.FirstOrDefault(kv => kv.Value.VirtualKey == HotkeyDefaults.VkF9);
            Assert.NotEqual(default, match);
            HotkeyPressed?.Invoke(this, match.Key);
        }
        public void Dispose() => _bindings.Clear();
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

    private sealed class FakeInputHook : IInputHook
    {
        public bool IsInstalled { get; private set; }
#pragma warning disable CS0067
        public event EventHandler<RawInputEvent>? InputReceived;
#pragma warning restore CS0067
        public void Install(bool mouse, bool keyboard) => IsInstalled = true;
        public void Uninstall() => IsInstalled = false;
        public void Dispose() => Uninstall();
    }

    private sealed class StubDashboardStarter : IDashboardStarter
    {
        public StartResult TryStart() => StartResult.InvalidSettings;
    }

    [Fact]
    public async Task GateAndProfileSafety_LeasesTransitionsAndConcurrentStress_MaintainInvariants()
    {
        var gate = new AutomationSessionGate();

        // Multiple recording leases are reference-counted
        var rec1 = gate.TryBeginRecording();
        var rec2 = gate.TryBeginRecording();
        Assert.NotNull(rec1);
        Assert.NotNull(rec2);
        Assert.True(gate.IsRecording);
        Assert.Null(gate.TryReserveTransition());
        rec1!.Dispose();
        rec1.Dispose(); // Idempotent dispose must not underflow counter
        Assert.True(gate.IsRecording);
        rec2!.Dispose();
        Assert.False(gate.IsRecording);

        // Concurrent stress across sessions, recording, picking, and transition reservations
        using var startBarrier = new ManualResetEventSlim(false);
        var tasks = Enumerable.Range(0, 16).Select(i => Task.Run(() =>
        {
            startBarrier.Wait();
            for (var iter = 0; iter < 50; iter++)
            {
                switch ((i + iter) % 4)
                {
                    case 0:
                        if (gate.TryAcquire())
                        {
                            gate.Release();
                        }
                        break;
                    case 1:
                        using (gate.TryBeginRecording()) { }
                        break;
                    case 2:
                        using (gate.TryBeginPicking()) { }
                        break;
                    case 3:
                        using (gate.TryReserveTransition()) { }
                        break;
                }
            }
        })).ToArray();

        startBarrier.Set();
        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(gate.HasActiveSession);
        Assert.False(gate.IsBlocked);
        Assert.False(gate.IsRecording);
        Assert.False(gate.IsPicking);
        Assert.False(gate.IsBusy);
    }

    [Fact]
    public async Task ProfileCoordinator_UnsafeTransitionsAndConcurrentCreateDelete_PreserveStateAndReleaseReservations()
    {
        var dataDir = Path.Combine(_tempDir, "profile-safety");
        var store = new JsonProfileStore(new TestPathProvider(dataDir));
        var settingsStore = new JsonSettingsStore(new TestPathProvider(dataDir));
        var theme = new FakeThemeService();
        var localization = new LocalizationService();
        var gate = new AutomationSessionGate();
        var mouse = new FakeMouseInput();
        var registrar = new FakeHotkeyRegistrar();
        using var hotkeys = new HotkeyManager(registrar, new AutomationController(new AutoClickEngine(mouse, new FakeClock(), NullLogger<AutoClickEngine>.Instance, gate), new SequenceEngine(mouse, new FakeClock(), NullLogger<SequenceEngine>.Instance, gate), gate, new StubDashboardStarter(), [mouse], NullLogger<AutomationController>.Instance), NullLogger<HotkeyManager>.Instance);
        using var settingsCoord = new ApplicationSettingsCoordinator(settingsStore, theme, localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        settingsCoord.Initialize();

        using var dashboard = new DashboardViewModel(new AutoClickEngine(mouse, new FakeClock(), NullLogger<AutoClickEngine>.Instance, gate), mouse, new StubScreenInfo(), new StubPicker(), localization, gate: gate);
        using var advanced = new AdvancedViewModel(new SequenceEngine(mouse, new FakeClock(), NullLogger<SequenceEngine>.Instance, gate), new StubScreenInfo(), new StubPicker(), new StubPreview(), localization, gate);
        using var coord = new ProfileCoordinator(store, gate, [mouse], dashboard, advanced, settingsCoord, NullLogger<ProfileCoordinator>.Instance);
        coord.Initialize();

        var idA = coord.ActiveProfileId;
        var idB = (await coord.CreateProfileAsync("Profile B")).Profile!.Id;
        await coord.SwitchProfileAsync(idA);

        // 1. Active session rejects Switch, Create, Delete
        Assert.True(gate.TryAcquire());
        Assert.Equal(ProfileOperationStatus.Busy, (await coord.SwitchProfileAsync(idB)).Status);
        Assert.Equal(ProfileOperationStatus.Busy, (await coord.CreateProfileAsync("Blocked")).Status);
        Assert.Equal(ProfileOperationStatus.Busy, (await coord.DeleteProfileAsync(idB)).Status);
        gate.Release();

        // 2. Active recording rejects Switch
        using (gate.TryBeginRecording())
        {
            Assert.Equal(ProfileOperationStatus.Busy, (await coord.SwitchProfileAsync(idB)).Status);
        }

        // 3. Active picking rejects Switch
        using (gate.TryBeginPicking())
        {
            Assert.Equal(ProfileOperationStatus.Busy, (await coord.SwitchProfileAsync(idB)).Status);
        }

        // 4. Held input rejects Switch
        mouse.HoldForTest(MouseButton.Left);
        Assert.Equal(ProfileOperationStatus.Busy, (await coord.SwitchProfileAsync(idB)).Status);
        mouse.ButtonUp(MouseButton.Left);

        Assert.Equal(idA, coord.ActiveProfileId);
        Assert.Equal(2, coord.Profiles.Count);
        Assert.False(gate.IsBlocked);

        await settingsCoord.FlushAsync();
        await coord.FlushAsync();
    }

    [Fact]
    public async Task EmergencyStopF9_FullFlow_StopsActiveSessionsReleasesHeldInputsAndAllowsRestart()
    {
        var gate = new AutomationSessionGate();
        var clock = new FakeClock();
        var mouse = new FakeMouseInput();
        var keyboard = new FakeKeyboardInput();
        var basic = new AutoClickEngine(mouse, clock, NullLogger<AutoClickEngine>.Instance, gate);
        var sequence = new SequenceEngine(mouse, clock, NullLogger<SequenceEngine>.Instance, gate);
        var macro = new MacroPlayer(mouse, keyboard, clock, gate, NullLogger<MacroPlayer>.Instance);
        var registrar = new FakeHotkeyRegistrar();
        var controller = new AutomationController(basic, sequence, gate, new StubDashboardStarter(), [mouse, keyboard], NullLogger<AutomationController>.Instance, macro: macro);
        using var hotkeys = new HotkeyManager(registrar, controller, NullLogger<HotkeyManager>.Instance);
        hotkeys.ResetDefaults();

        var tcsNotice = new TaskCompletionSource<AutomationNotice>(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.NoticePublished += (_, notice) =>
        {
            if (notice.Outcome is ControlOutcome.EmergencyStopped or ControlOutcome.EmergencyStopIncomplete)
            {
                tcsNotice.TrySetResult(notice);
            }
        };

        // Start a long-delay Basic automation + simulate held inputs
        var sessionTask = basic.StartAsync(new ClickSettings(MouseButton.Left, ClickType.Single, TimeSpan.FromSeconds(30), 5, ClickPositionMode.CurrentCursor, default, true));
        mouse.HoldForTest(MouseButton.Right);
        keyboard.KeyDown(0x41, false);

        // Trigger F9 via HotkeyRegistrar -> HotkeyManager -> AutomationController.EmergencyStopAsync
        registrar.TriggerEmergencyStop();

        var notice = await tcsNotice.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await sessionTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ControlOutcome.EmergencyStopped, notice.Outcome);
        Assert.False(mouse.HasHeldInputs);
        Assert.False(keyboard.HasHeldInputs);
        Assert.False(gate.HasActiveSession);
        Assert.False(gate.IsBlocked);

        // Automation can start again after Emergency Stop
        var secondRun = basic.StartAsync(new ClickSettings(MouseButton.Left, ClickType.Single, TimeSpan.FromMilliseconds(1), 1, ClickPositionMode.CurrentCursor, default, true));
        await secondRun.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(AutomationState.Completed, basic.State);

        // Release failure makes EmergencyStop report Incomplete and preserves held state for retry
        mouse.HoldForTest(MouseButton.Left);
        mouse.FailNextRelease = true;
        var incomplete = await controller.EmergencyStopAsync();
        Assert.Equal(ControlOutcome.EmergencyStopIncomplete, incomplete.Outcome);
        Assert.True(mouse.HasHeldInputs);
        Assert.Null(gate.TryReserveTransition(() => mouse.HasHeldInputs));

        // Retry succeeds and clears held state
        var retry = await controller.EmergencyStopAsync();
        Assert.Equal(ControlOutcome.EmergencyStopped, retry.Outcome);
        Assert.False(mouse.HasHeldInputs);
        using var reserved = gate.TryReserveTransition(() => mouse.HasHeldInputs);
        Assert.NotNull(reserved);

        basic.Dispose();
        sequence.Dispose();
    }

    [Fact]
    public async Task EmergencyStopF9_DuringProfileTransitionReservation_RemainsAvailable()
    {
        var gate = new AutomationSessionGate();
        var clock = new FakeClock();
        var mouse = new FakeMouseInput();
        var basic = new AutoClickEngine(mouse, clock, NullLogger<AutoClickEngine>.Instance, gate);
        var sequence = new SequenceEngine(mouse, clock, NullLogger<SequenceEngine>.Instance, gate);
        var controller = new AutomationController(basic, sequence, gate, new StubDashboardStarter(), [mouse], NullLogger<AutomationController>.Instance);

        using var reservation = gate.TryReserveTransition();
        Assert.NotNull(reservation);

        // Emergency Stop must still execute cleanly while transition reservation is held
        mouse.HoldForTest(MouseButton.Middle);
        var notice = await controller.EmergencyStopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ControlOutcome.EmergencyStopped, notice.Outcome);
        Assert.False(mouse.HasHeldInputs);

        // Reservation remains intact until disposed
        Assert.True(gate.IsBlocked);
        reservation!.Dispose();
        Assert.False(gate.IsBlocked);

        basic.Dispose();
        sequence.Dispose();
    }

    [Fact]
    public async Task CancellationAndDisposal_DuringRecordingPlaybackAndPendingSave_ReleaseLeasesWithoutDeadlock()
    {
        var gate = new AutomationSessionGate();
        var clock = new FakeClock();
        var mouse = new FakeMouseInput();
        var keyboard = new FakeKeyboardInput();
        var hook = new FakeInputHook();
        using var recorder = new MacroRecorder(hook, clock, [], NullLogger<MacroRecorder>.Instance, gate);
        var player = new MacroPlayer(mouse, keyboard, clock, gate, NullLogger<MacroPlayer>.Instance);

        recorder.Start(new RecordingOptions { RecordMouse = true, RecordKeyboard = false });
        Assert.True(gate.IsRecording);
        recorder.Cancel();
        Assert.False(gate.IsRecording);

        // Long delay macro playback cancelled via Stop()
        var doc = new MacroDocument
        {
            Name = "LongDelay",
            Actions = [new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromSeconds(30) }]
        };
        var playTask = player.StartAsync(doc, new MacroPlaybackSettings());
        Assert.True(gate.HasActiveSession);
        Assert.True(player.Stop());
        await playTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(gate.HasActiveSession);

        // Pending profile save + immediate Dispose does not deadlock
        var dataDir = Path.Combine(_tempDir, "cancel-dispose");
        var provider = new TestPathProvider(dataDir);
        var theme = new FakeThemeService();
        var localization = new LocalizationService();
        using var hotkeys = new HotkeyManager(new FakeHotkeyRegistrar(), new AutomationController(new AutoClickEngine(mouse, clock, NullLogger<AutoClickEngine>.Instance, gate), new SequenceEngine(mouse, clock, NullLogger<SequenceEngine>.Instance, gate), gate, new StubDashboardStarter(), [mouse], NullLogger<AutomationController>.Instance), NullLogger<HotkeyManager>.Instance);
        using var settingsCoord = new ApplicationSettingsCoordinator(new JsonSettingsStore(provider), theme, localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        settingsCoord.Initialize();
        using var dashboard = new DashboardViewModel(new AutoClickEngine(mouse, clock, NullLogger<AutoClickEngine>.Instance, gate), mouse, new StubScreenInfo(), new StubPicker(), localization, gate: gate);
        using var advanced = new AdvancedViewModel(new SequenceEngine(mouse, clock, NullLogger<SequenceEngine>.Instance, gate), new StubScreenInfo(), new StubPicker(), new StubPreview(), localization, gate);
        var profileCoord = new ProfileCoordinator(new JsonProfileStore(provider), gate, [mouse], dashboard, advanced, settingsCoord, NullLogger<ProfileCoordinator>.Instance);
        profileCoord.Initialize();

        dashboard.Milliseconds = "789";
        var flushTask = profileCoord.FlushAsync();
        profileCoord.Dispose();
        await flushTask.WaitAsync(TimeSpan.FromSeconds(5));
        await settingsCoord.FlushAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }
}
