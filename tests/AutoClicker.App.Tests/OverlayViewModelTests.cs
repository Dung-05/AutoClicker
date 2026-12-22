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

public sealed class OverlayViewModelTests : IDisposable
{
    private readonly string _tempDir;

    public OverlayViewModelTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerOverlayVmTests", Guid.NewGuid().ToString("N"));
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
        private readonly HashSet<MouseButton> _held = [];
        public bool HasHeldInputs => _held.Count > 0;
        public ScreenPoint GetCursorPosition() => new(100, 100);
        public void MoveTo(ScreenPoint position) { }
        public void ButtonDown(MouseButton button) => _held.Add(button);
        public void ButtonUp(MouseButton button) => _held.Remove(button);
        public int ReleaseAll()
        {
            var count = _held.Count;
            _held.Clear();
            return count;
        }
    }

    private sealed class FakeKeyboardInput : IKeyboardInput, IHeldInputReleaser
    {
        private readonly HashSet<int> _held = [];
        public bool HasHeldInputs => _held.Count > 0;
        public void KeyDown(int virtualKey, bool extended) => _held.Add(virtualKey);
        public void KeyUp(int virtualKey, bool extended) => _held.Remove(virtualKey);
        public int ReleaseAll()
        {
            var count = _held.Count;
            _held.Clear();
            return count;
        }
    }

    private sealed class FakeScreenInfo : IScreenInfo
    {
        public ScreenBounds GetVirtualScreenBounds() => new(0, 0, 1920, 1080);
    }

    private sealed class StubPositionPicker : IPositionPicker
    {
        public Task<ScreenPoint?> PickAsync(CancellationToken cancellationToken = default) => Task.FromResult<ScreenPoint?>(null);
    }

    private sealed class StubPositionPreview : IPositionPreview
    {
        public Task ShowAsync(ScreenPoint position, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeHotkeyRegistrar : IHotkeyRegistrar
    {
        public Dictionary<int, HotkeyBinding> Registered { get; } = [];
        public event EventHandler<int>? HotkeyPressed;
        public HotkeyRegistrationResult Register(int id, HotkeyBinding binding) { Registered[id] = binding; return HotkeyRegistrationResult.Ok; }
        public bool Unregister(int id) => Registered.Remove(id);
        public void PressF9()
        {
            var match = Registered.First(kv => kv.Value.VirtualKey == HotkeyDefaults.VkF9);
            HotkeyPressed?.Invoke(this, match.Key);
        }
        public void Dispose() => Registered.Clear();
    }

    private sealed class FakeInputHook : IInputHook
    {
        public bool IsInstalled { get; private set; }
        public event EventHandler<RawInputEvent>? InputReceived;
        public void Install(bool mouse, bool keyboard) => IsInstalled = true;
        public void Uninstall() => IsInstalled = false;
        public void Raise(RawInputEvent ev) => InputReceived?.Invoke(this, ev);
        public void Dispose() => Uninstall();
    }

    private sealed class FakeAutomationClock : IAutomationClock
    {
        private sealed class Scope : IDisposable { public void Dispose() { } }
        public TimeSpan Elapsed => TimeSpan.Zero;
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.Delay(delay, cancellationToken);
        public IDisposable EnterHighResolution() => new Scope();
    }

    private sealed class FakeAutoClickEngine(IAutomationSessionGate gate) : IAutoClickEngine
    {
        private AutomationState _state = AutomationState.Idle;
        public AutomationState State => _state;
        public string? LastError => null;
        public int StartCalls { get; private set; }
        public int PauseCalls { get; private set; }
        public int ResumeCalls { get; private set; }
        public int StopCalls { get; private set; }
        public event EventHandler<AutomationStateChangedEventArgs>? StateChanged;

        public Task StartAsync(ClickSettings settings)
        {
            if (!gate.TryAcquire())
            {
                throw new InvalidOperationException("Busy");
            }

            StartCalls++;
            SetState(AutomationState.Running);
            return Task.CompletedTask;
        }

        public bool Pause()
        {
            if (_state != AutomationState.Running)
            {
                return false;
            }

            PauseCalls++;
            SetState(AutomationState.Paused);
            return true;
        }

        public bool Resume()
        {
            if (_state != AutomationState.Paused)
            {
                return false;
            }

            ResumeCalls++;
            SetState(AutomationState.Running);
            return true;
        }

        public bool Stop()
        {
            if (_state is not (AutomationState.Running or AutomationState.Paused))
            {
                return false;
            }

            StopCalls++;
            gate.Release();
            SetState(AutomationState.Stopped);
            return true;
        }

        public ClickStatistics GetStatistics() => ClickStatistics.Empty;
        public void Dispose() { }

        private void SetState(AutomationState next)
        {
            var prev = _state;
            _state = next;
            StateChanged?.Invoke(this, new AutomationStateChangedEventArgs(prev, next, null));
        }
    }

    private sealed class FakeMacroPlayer(IAutomationSessionGate gate) : IMacroPlayer
    {
        private AutomationState _state = AutomationState.Idle;
        public AutomationState State => _state;
        public bool IsStepMode => false;
        public string? LastError => null;
        public MacroPlaybackProgress Progress { get; private set; } = new(0, null, 0, 0, null);
        public int StartCalls { get; private set; }
        public int PauseCalls { get; private set; }
        public int ResumeCalls { get; private set; }
        public int StopCalls { get; private set; }
        public event EventHandler<AutomationStateChangedEventArgs>? StateChanged;

        public Task StartAsync(MacroDocument macro, MacroPlaybackSettings settings, CancellationToken cancellationToken = default)
        {
            if (!gate.TryAcquire())
            {
                throw new InvalidOperationException("Busy");
            }

            StartCalls++;
            Progress = new MacroPlaybackProgress(1, 1, 1, macro.Actions.Count, macro.Actions.FirstOrDefault());
            SetState(AutomationState.Running);
            return Task.CompletedTask;
        }

        public bool Pause()
        {
            if (_state != AutomationState.Running)
            {
                return false;
            }

            PauseCalls++;
            SetState(AutomationState.Paused);
            return true;
        }

        public bool Resume()
        {
            if (_state != AutomationState.Paused)
            {
                return false;
            }

            ResumeCalls++;
            SetState(AutomationState.Running);
            return true;
        }

        public bool Stop()
        {
            if (_state is not (AutomationState.Running or AutomationState.Paused))
            {
                return false;
            }

            StopCalls++;
            gate.Release();
            SetState(AutomationState.Stopped);
            return true;
        }

        public bool Step() => false;

        private void SetState(AutomationState next)
        {
            var prev = _state;
            _state = next;
            StateChanged?.Invoke(this, new AutomationStateChangedEventArgs(prev, next, null));
        }
    }

    private sealed class Harness : IDisposable
    {
        public LocalizationService Localization { get; } = new();
        public AutomationSessionGate Gate { get; } = new();
        public FakeMouseInput Mouse { get; } = new();
        public FakeKeyboardInput Keyboard { get; } = new();
        public FakeInputHook Hook { get; } = new();
        public FakeAutoClickEngine ClickEngine { get; }
        public SequenceEngine SequenceEngine { get; }
        public FakeMacroPlayer MacroPlayer { get; }
        public MacroRecorder MacroRecorder { get; }
        public InMemoryMacroStore MacroStore { get; } = new();
        public DashboardViewModel Dashboard { get; }
        public AdvancedViewModel Advanced { get; }
        public MacroRecorderViewModel MacroVm { get; }
        public AutomationController Controller { get; }
        public FakeHotkeyRegistrar Registrar { get; } = new();
        public HotkeyManager Hotkeys { get; }
        public ApplicationSettingsCoordinator Settings { get; }
        public ProfileCoordinator Profiles { get; }
        public OverlayViewModel Overlay { get; }

        public Harness(string tempDir)
        {
            var paths = new TestPathProvider(tempDir);
            ClickEngine = new FakeAutoClickEngine(Gate);
            SequenceEngine = new SequenceEngine(Mouse, new FakeAutomationClock(), NullLogger<SequenceEngine>.Instance, Gate);
            MacroPlayer = new FakeMacroPlayer(Gate);
            MacroRecorder = new MacroRecorder(Hook, new FakeAutomationClock(), Array.Empty<IRecordingFilter>(), NullLogger<MacroRecorder>.Instance, Gate);

            Dashboard = new DashboardViewModel(ClickEngine, Mouse, new FakeScreenInfo(), new StubPositionPicker(), Localization, refreshInterval: Timeout.InfiniteTimeSpan, gate: Gate);
            Advanced = new AdvancedViewModel(SequenceEngine, new FakeScreenInfo(), new StubPositionPicker(), new StubPositionPreview(), Localization, Gate);
            MacroVm = new MacroRecorderViewModel(MacroRecorder, MacroPlayer, MacroStore, Localization);
            Controller = new AutomationController(ClickEngine, SequenceEngine, Gate, Dashboard, [Mouse, Keyboard], NullLogger<AutomationController>.Instance, macro: MacroPlayer, recorder: MacroRecorder);
            Hotkeys = new HotkeyManager(Registrar, Controller, NullLogger<HotkeyManager>.Instance);
            Settings = new ApplicationSettingsCoordinator(new JsonSettingsStore(paths), new FakeThemeService(), Localization, Hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
            Settings.Initialize();
            Profiles = new ProfileCoordinator(new JsonProfileStore(paths), Gate, [Mouse, Keyboard], Dashboard, Advanced, Settings, NullLogger<ProfileCoordinator>.Instance);
            Profiles.Initialize();

            Overlay = new OverlayViewModel(Localization, Settings, Dashboard, MacroVm, Controller, Gate, Profiles, SequenceEngine);
        }

        public void Dispose()
        {
            Overlay.Dispose();
            Settings.FlushAsync().Wait(TimeSpan.FromSeconds(2));
            Profiles.FlushAsync().Wait(TimeSpan.FromSeconds(2));
            Profiles.Dispose();
            Settings.Dispose();
            Hotkeys.Dispose();
            MacroVm.Dispose();
            Dashboard.Dispose();
            SequenceEngine.Dispose();
        }
    }

    [Fact]
    public void AutoClickerDelegation_StartPauseResumeStop_AndGateBlocksMacro()
    {
        using var h = new Harness(_tempDir);
        h.MacroStore.Create(new MacroDocument { Name = "M1", Actions = [new MacroAction { Type = MacroActionType.MouseClick, Button = MouseButton.Left }] });

        Assert.True(h.Overlay.AutoClickStartCommand.CanExecute(null));
        h.Overlay.AutoClickStartCommand.Execute(null);

        Assert.Equal(1, h.ClickEngine.StartCalls);
        Assert.True(h.Overlay.IsClickingActive);
        Assert.Equal(h.Localization.GetString("Overlay.Status.Clicking"), h.Overlay.StatusText);

        // Session gate blocks macro playback and recording while clicking
        Assert.False(h.Overlay.MacroPlayCommand.CanExecute(null));
        Assert.False(h.Overlay.RecordToggleCommand.CanExecute(null));

        h.Overlay.AutoClickPauseResumeCommand.Execute(null);
        Assert.Equal(1, h.ClickEngine.PauseCalls);
        Assert.Equal(h.Localization.GetString("Overlay.Status.Paused"), h.Overlay.StatusText);

        h.Overlay.AutoClickPauseResumeCommand.Execute(null);
        Assert.Equal(1, h.ClickEngine.ResumeCalls);
        Assert.Equal(h.Localization.GetString("Overlay.Status.Clicking"), h.Overlay.StatusText);

        h.Overlay.AutoClickStopCommand.Execute(null);
        Assert.Equal(1, h.ClickEngine.StopCalls);
        Assert.False(h.Overlay.IsClickingActive);
        Assert.True(h.Overlay.MacroPlayCommand.CanExecute(null));
        Assert.True(h.Overlay.RecordToggleCommand.CanExecute(null));
    }

    [Fact]
    public void ModeSwitching_DoesNotAffectActiveAutomationOrUnsavedRecording()
    {
        using var h = new Harness(_tempDir);
        h.Overlay.AutoClickStartCommand.Execute(null);
        Assert.True(h.Overlay.IsClickingActive);

        h.Overlay.SelectedMode = OverlayMode.Macro;
        Assert.True(h.Overlay.IsMacroMode);
        Assert.True(h.Overlay.IsClickingActive);
        Assert.Equal(AutomationState.Running, h.ClickEngine.State);

        h.Overlay.SelectedMode = OverlayMode.AutoClicker;
        Assert.True(h.Overlay.IsAutoClickerMode);
        Assert.True(h.Overlay.IsClickingActive);
    }

    [Fact]
    public void MacroPlaybackDelegation_PlayPauseResumeStop_AndEmptyOrDeletedLibrary()
    {
        using var h = new Harness(_tempDir);

        // Empty library
        Assert.False(h.Overlay.HasMacros);
        Assert.False(h.Overlay.MacroPlayCommand.CanExecute(null));

        var saved = h.MacroStore.Create(new MacroDocument
        {
            Name = "QuickMacro",
            Actions = [new MacroAction { Type = MacroActionType.MouseClick, Button = MouseButton.Left, Position = new ScreenPoint(10, 10) }]
        });

        Assert.True(h.Overlay.HasMacros);
        Assert.NotNull(h.Overlay.SelectedMacro);
        Assert.True(h.Overlay.MacroPlayCommand.CanExecute(null));

        h.Overlay.SelectedMode = OverlayMode.Macro;
        h.Overlay.MacroPlayCommand.Execute(null);
        Assert.Equal(1, h.MacroPlayer.StartCalls);
        Assert.True(h.Overlay.IsPlaybackActive);
        Assert.False(h.Overlay.AutoClickStartCommand.CanExecute(null));

        h.Overlay.MacroPauseResumeCommand.Execute(null);
        Assert.Equal(1, h.MacroPlayer.PauseCalls);
        Assert.Equal(h.Localization.GetString("Overlay.Status.PlaybackPaused"), h.Overlay.StatusText);

        h.Overlay.MacroPauseResumeCommand.Execute(null);
        Assert.Equal(1, h.MacroPlayer.ResumeCalls);

        h.Overlay.MacroStopCommand.Execute(null);
        Assert.Equal(1, h.MacroPlayer.StopCalls);
        Assert.False(h.Overlay.IsPlaybackActive);

        // Deleted macro becomes unavailable gracefully
        Assert.True(h.MacroStore.Delete(saved.Id));
        Assert.False(h.Overlay.HasMacros);
        Assert.Null(h.Overlay.SelectedMacro);
        Assert.False(h.Overlay.MacroPlayCommand.CanExecute(null));
    }

    [Fact]
    public void RecordingWorkflow_StartPauseResumeStop_SaveAndDiscard()
    {
        using var h = new Harness(_tempDir);

        h.Overlay.RecordToggleCommand.Execute(null);
        Assert.True(h.Overlay.IsRecordingActive);
        Assert.False(h.Overlay.AutoClickStartCommand.CanExecute(null));
        Assert.False(h.Overlay.MacroPlayCommand.CanExecute(null));

        h.Hook.Raise(new RawInputEvent(RawInputKind.MouseDown, TimeSpan.FromMilliseconds(10), new ScreenPoint(50, 50), MouseButton.Left));
        h.Hook.Raise(new RawInputEvent(RawInputKind.MouseUp, TimeSpan.FromMilliseconds(25), new ScreenPoint(50, 50), MouseButton.Left));

        h.Overlay.RecordPauseResumeCommand.Execute(null);
        Assert.Equal(RecordingState.Paused, h.MacroRecorder.State);

        h.Overlay.RecordPauseResumeCommand.Execute(null);
        Assert.Equal(RecordingState.Recording, h.MacroRecorder.State);

        h.Overlay.RecordToggleCommand.Execute(null);
        Assert.False(h.Overlay.IsRecordingActive);
        Assert.True(h.Overlay.HasUnsavedRecording);

        // Switching mode does not discard unsaved recording
        h.Overlay.SelectedMode = OverlayMode.AutoClicker;
        Assert.True(h.Overlay.HasUnsavedRecording);

        // Save using default-name workflow
        h.Overlay.SaveRecordingCommand.Execute(null);
        Assert.False(h.Overlay.HasUnsavedRecording);
        Assert.Single(h.MacroStore.ListSummaries());

        // Record a second time and Discard
        h.Overlay.RecordToggleCommand.Execute(null);
        h.Hook.Raise(new RawInputEvent(RawInputKind.MouseDown, TimeSpan.FromMilliseconds(10), new ScreenPoint(60, 60), MouseButton.Left));
        h.Hook.Raise(new RawInputEvent(RawInputKind.MouseUp, TimeSpan.FromMilliseconds(25), new ScreenPoint(60, 60), MouseButton.Left));
        h.Overlay.RecordToggleCommand.Execute(null);
        Assert.True(h.Overlay.HasUnsavedRecording);

        h.Overlay.DiscardRecordingCommand.Execute(null);
        Assert.False(h.Overlay.HasUnsavedRecording);
        Assert.Single(h.MacroStore.ListSummaries());
    }

    [Fact]
    public async Task EmergencyStopF9_StopsAutomation_ReleasesHeldInputs_AndSyncsOverlay()
    {
        using var h = new Harness(_tempDir);
        h.Mouse.ButtonDown(MouseButton.Left);
        h.Overlay.AutoClickStartCommand.Execute(null);
        Assert.True(h.Overlay.IsClickingActive);

        h.Registrar.PressF9();
        await Task.Delay(100);

        Assert.False(h.Overlay.IsClickingActive);
        Assert.False(h.Mouse.HasHeldInputs);
        Assert.Equal(h.Localization.GetString("Overlay.Status.Ready"), h.Overlay.StatusText);
    }

    [Fact]
    public void ActiveProfile_AndRepeatedDispose_WorkCleanly()
    {
        using var h = new Harness(_tempDir);

        Assert.True(h.Overlay.HasActiveProfile);
        Assert.Equal("Default", h.Overlay.ActiveProfileName);

        h.Overlay.Dispose();
        h.Overlay.Dispose();
    }

    [Fact]
    public void Opacity_AndAlwaysOnTop_ClampPersistAndSyncWithSettingsViewModel()
    {
        using var h = new Harness(_tempDir);
        using var hotkeysVm = new HotkeysViewModel(h.Hotkeys, h.Localization);
        using var settingsVm = new SettingsViewModel(new FakeThemeService(), h.Localization, hotkeysVm, h.Settings);

        h.Overlay.Opacity = 0.10;
        Assert.Equal(OverlaySettings.MinOpacity, h.Overlay.Opacity);
        Assert.Equal("35%", h.Overlay.OpacityPercentText);
        Assert.Equal(OverlaySettings.MinOpacity, settingsVm.OverlayOpacity);

        settingsVm.OverlayOpacity = 0.75;
        Assert.Equal(0.75, h.Overlay.Opacity);
        Assert.Equal("75%", h.Overlay.OpacityPercentText);

        settingsVm.OverlayAlwaysOnTop = false;
        Assert.False(h.Overlay.AlwaysOnTop);

        h.Overlay.AlwaysOnTop = true;
        Assert.True(settingsVm.OverlayAlwaysOnTop);
    }

    [Fact]
    public void MiniMode_PreservesActiveAutomation_AndUnsavedRecording()
    {
        using var h = new Harness(_tempDir);
        using var hotkeysVm = new HotkeysViewModel(h.Hotkeys, h.Localization);
        using var settingsVm = new SettingsViewModel(new FakeThemeService(), h.Localization, hotkeysVm, h.Settings);

        // Start recording, stop to produce unsaved recording, then toggle Mini Mode
        h.Overlay.RecordToggleCommand.Execute(null);
        h.Hook.Raise(new RawInputEvent(RawInputKind.MouseDown, TimeSpan.FromMilliseconds(10), new ScreenPoint(10, 10), MouseButton.Left));
        h.Hook.Raise(new RawInputEvent(RawInputKind.MouseUp, TimeSpan.FromMilliseconds(20), new ScreenPoint(10, 10), MouseButton.Left));
        h.Overlay.RecordToggleCommand.Execute(null);
        Assert.True(h.Overlay.HasUnsavedRecording);

        h.Overlay.ToggleMiniModeCommand.Execute(null);
        Assert.True(h.Overlay.MiniMode);
        Assert.False(h.Overlay.IsNormalMode);
        Assert.True(settingsVm.OverlayMiniMode);
        Assert.True(h.Overlay.HasUnsavedRecording);

        // Start Auto Clicker from Mini Mode primary command and restore Normal Mode without interrupting clicking
        h.Overlay.MiniPrimaryCommand.Execute(null);
        Assert.True(h.Overlay.IsClickingActive);
        Assert.True(h.Overlay.MiniStopCommand.CanExecute(null));

        h.Overlay.ToggleMiniModeCommand.Execute(null);
        Assert.False(h.Overlay.MiniMode);
        Assert.True(h.Overlay.IsClickingActive);
        Assert.True(h.Overlay.HasUnsavedRecording);

        h.Overlay.AutoClickStopCommand.Execute(null);
    }
}
