using System.IO;
using System.Windows;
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
using AutoClicker.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.App.Tests;

[Collection("WpfApplication")]
public sealed class SystemTrayAndLifecycleTests : IDisposable
{
    private readonly string _tempDir;

    public SystemTrayAndLifecycleTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerStage4Tests", Guid.NewGuid().ToString("N"));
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
        public int ReleaseCalls { get; private set; }
        public bool HasHeldInputs => _held.Count > 0;
        public ScreenPoint GetCursorPosition() => new(0, 0);
        public void MoveTo(ScreenPoint position) { }
        public void ButtonDown(MouseButton button) => _held.Add(button);
        public void ButtonUp(MouseButton button) => _held.Remove(button);
        public int ReleaseAll() { ReleaseCalls++; var c = _held.Count; _held.Clear(); return c; }
    }

    private sealed class FakeKeyboardInput : IKeyboardInput, IHeldInputReleaser
    {
        private readonly HashSet<int> _held = [];
        public int ReleaseCalls { get; private set; }
        public bool HasHeldInputs => _held.Count > 0;
        public void KeyDown(int virtualKey, bool extended) => _held.Add(virtualKey);
        public void KeyUp(int virtualKey, bool extended) => _held.Remove(virtualKey);
        public int ReleaseAll() { ReleaseCalls++; var c = _held.Count; _held.Clear(); return c; }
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

    private sealed class FakeInputHook : IInputHook
    {
        public bool IsInstalled { get; private set; }
        public event EventHandler<RawInputEvent>? InputReceived;
        public void Install(bool mouse, bool keyboard) => IsInstalled = true;
        public void Uninstall() => IsInstalled = false;
        public void Raise(RawInputEvent ev) => InputReceived?.Invoke(this, ev);
        public void Dispose() => Uninstall();
    }

    private sealed class FakeClock : IAutomationClock
    {
        private sealed class Scope : IDisposable { public void Dispose() { } }
        public TimeSpan Elapsed => TimeSpan.Zero;
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.Delay(delay, cancellationToken);
        public IDisposable EnterHighResolution() => new Scope();
    }

    private sealed class FakeHotkeyRegistrar : IHotkeyRegistrar
    {
        public Dictionary<int, HotkeyBinding> Registered { get; } = [];
        public event EventHandler<int>? HotkeyPressed;
        public HotkeyRegistrationResult Register(int id, HotkeyBinding binding) { Registered[id] = binding; return HotkeyRegistrationResult.Ok; }
        public bool Unregister(int id) => Registered.Remove(id);
        public bool Press(HotkeyBinding binding)
        {
            var match = Registered.FirstOrDefault(kv => kv.Value == binding);
            if (match.Key == 0)
            {
                return false;
            }

            HotkeyPressed?.Invoke(this, match.Key);
            return true;
        }
        public void Dispose() => Registered.Clear();
    }

    private sealed class FakeTrayIconHost : ITrayIconHost
    {
        public int DisposeCount { get; private set; }
        public bool Shown { get; private set; }
        public string Tooltip { get; private set; } = string.Empty;
        public Dictionary<TrayMenuCommand, (string Text, bool Enabled)> Items { get; } = [];
        public event EventHandler? DoubleClicked;
        public event EventHandler? MenuOpening;
        public event EventHandler<TrayMenuCommand>? CommandInvoked;

        public void SetTooltip(string text) => Tooltip = text;
        public void SetMenuItem(TrayMenuCommand command, string text, bool enabled) => Items[command] = (text, enabled);
        public void Show() => Shown = true;
        public void SimulateDoubleClick() => DoubleClicked?.Invoke(this, EventArgs.Empty);
        public void SimulateMenuOpen() => MenuOpening?.Invoke(this, EventArgs.Empty);
        public void SimulateCommand(TrayMenuCommand command) => CommandInvoked?.Invoke(this, command);
        public void Dispose() => DisposeCount++;
    }

    private sealed class FakeOverlayHost : IOverlayWindowHost
    {
        public bool IsVisible { get; private set; }
        public double Left { get; set; }
        public double Top { get; set; }
        public double ActualWidth => 320;
        public double ActualHeight => 140;
        public int CloseCalls { get; private set; }
#pragma warning disable CS0067
        public event EventHandler? DragCompleted;
        public event EventHandler? UserClosedOrHidden;
#pragma warning restore CS0067
        public void Show() => IsVisible = true;
        public void Hide() => IsVisible = false;
        public void CloseForShutdown() { IsVisible = false; CloseCalls++; }
    }

    private sealed class ControllableController(Func<Task<AutomationNotice>> emergencyStop) : IAutomationController
    {
        public bool IsEmergencyStopInProgress => false;
#pragma warning disable CS0067
        public event EventHandler<AutomationNotice>? NoticePublished;
#pragma warning restore CS0067
        public ControlOutcome ToggleStartStop() => ControlOutcome.NothingActive;
        public ControlOutcome TogglePauseResume() => ControlOutcome.NothingActive;
        public Task<AutomationNotice> EmergencyStopAsync() => emergencyStop();
    }

    [Fact]
    public async Task SystemTrayService_CreatesAndDisposesSingleIcon_AndLocalizesMenu()
    {
        var paths = new TestPathProvider(_tempDir);
        var localization = new LocalizationService();
        var gate = new AutomationSessionGate();
        var mouse = new FakeMouseInput();
        var keyboard = new FakeKeyboardInput();
        var hook = new FakeInputHook();
        var clock = new FakeClock();
        using var clickEngine = new AutoClickEngine(mouse, clock, NullLogger<AutoClickEngine>.Instance, gate);
        using var seqEngine = new SequenceEngine(mouse, clock, NullLogger<SequenceEngine>.Instance, gate);
        var macroPlayer = new MacroPlayer(mouse, keyboard, clock, gate, NullLogger<MacroPlayer>.Instance);
        var macroRecorder = new MacroRecorder(hook, clock, Array.Empty<IRecordingFilter>(), NullLogger<MacroRecorder>.Instance, gate);
        var macroStore = new InMemoryMacroStore();
        using var dashboard = new DashboardViewModel(clickEngine, mouse, new FakeScreenInfo(), new StubPositionPicker(), localization, refreshInterval: Timeout.InfiniteTimeSpan, gate: gate);
        using var macroVm = new MacroRecorderViewModel(macroRecorder, macroPlayer, macroStore, localization);
        var controller = new AutomationController(clickEngine, seqEngine, gate, dashboard, [mouse, keyboard], NullLogger<AutomationController>.Instance, macro: macroPlayer, recorder: macroRecorder);
        using var hotkeys = new HotkeyManager(new FakeHotkeyRegistrar(), controller, NullLogger<HotkeyManager>.Instance);
        using var settings = new ApplicationSettingsCoordinator(new JsonSettingsStore(paths), new FakeThemeService(), localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        settings.Initialize();
        using var overlayVm = new OverlayViewModel(localization, settings, dashboard, macroVm, controller, gate);

        var createdHosts = 0;
        var host = new FakeTrayIconHost();
        var exitCalls = 0;
        var showMainCalls = 0;

        using var tray = new SystemTrayService(
            localization,
            dashboard,
            macroVm,
            overlayVm,
            controller,
            gate,
            showMainWindow: () => showMainCalls++,
            openSettings: () => { },
            toggleOverlay: () => { },
            requestExit: () => exitCalls++,
            hostFactory: () => { createdHosts++; return host; });

        tray.Initialize();
        tray.Initialize(); // Idempotent: must create only one icon
        Assert.Equal(1, createdHosts);
        Assert.True(host.Shown);

        var englishShowText = host.Items[TrayMenuCommand.ShowMainWindow].Text;
        localization.SetLanguage(AppLanguage.Vietnamese);
        Assert.NotEqual(englishShowText, host.Items[TrayMenuCommand.ShowMainWindow].Text);

        // In Macro mode with empty library, Start/Resume is disabled (no inferred macro)
        overlayVm.SelectedMode = OverlayMode.Macro;
        host.SimulateMenuOpen();
        Assert.False(host.Items[TrayMenuCommand.StartOrResume].Enabled);
        Assert.True(host.Items[TrayMenuCommand.StartRecording].Enabled);

        host.SimulateDoubleClick();
        Assert.Equal(1, showMainCalls);

        host.SimulateCommand(TrayMenuCommand.Exit);
        Assert.Equal(1, exitCalls);

        tray.Dispose();
        tray.Dispose(); // Idempotent disposal
        Assert.Equal(1, host.DisposeCount);

        await settings.FlushAsync();
    }

    [Fact]
    public async Task ExecuteShutdownCleanup_StopsAutomation_PreservesRecording_ReleasesHeldInputs_AndDisposesOnce()
    {
        var paths = new TestPathProvider(_tempDir);
        var localization = new LocalizationService();
        var gate = new AutomationSessionGate();
        var mouse = new FakeMouseInput();
        var keyboard = new FakeKeyboardInput();
        var hook = new FakeInputHook();
        var clock = new FakeClock();
        var registrar = new FakeHotkeyRegistrar();

        var clickEngine = new AutoClickEngine(mouse, clock, NullLogger<AutoClickEngine>.Instance, gate);
        var seqEngine = new SequenceEngine(mouse, clock, NullLogger<SequenceEngine>.Instance, gate);
        var macroPlayer = new MacroPlayer(mouse, keyboard, clock, gate, NullLogger<MacroPlayer>.Instance);
        var macroRecorder = new MacroRecorder(hook, clock, Array.Empty<IRecordingFilter>(), NullLogger<MacroRecorder>.Instance, gate);
        var macroStore = new InMemoryMacroStore();

        var dashboard = new DashboardViewModel(clickEngine, mouse, new FakeScreenInfo(), new StubPositionPicker(), localization, refreshInterval: Timeout.InfiniteTimeSpan, gate: gate);
        var advanced = new AdvancedViewModel(seqEngine, new FakeScreenInfo(), new StubPositionPicker(), new StubPositionPreview(), localization, gate);
        var macroVm = new MacroRecorderViewModel(macroRecorder, macroPlayer, macroStore, localization);
        var controller = new AutomationController(clickEngine, seqEngine, gate, dashboard, [mouse, keyboard], NullLogger<AutomationController>.Instance, macro: macroPlayer, recorder: macroRecorder);
        var hotkeys = new HotkeyManager(registrar, controller, NullLogger<HotkeyManager>.Instance);
        var settings = new ApplicationSettingsCoordinator(new JsonSettingsStore(paths), new FakeThemeService(), localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        settings.Initialize();
        var profiles = new ProfileCoordinator(new JsonProfileStore(paths), gate, [mouse, keyboard], dashboard, advanced, settings, NullLogger<ProfileCoordinator>.Instance);
        profiles.Initialize();
        var overlayVm = new OverlayViewModel(localization, settings, dashboard, macroVm, controller, gate, profiles, seqEngine);
        var overlayHost = new FakeOverlayHost();
        var overlayCoordinator = new OverlayCoordinator(overlayVm, settings, () => overlayHost, () => (new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1040)));
        overlayCoordinator.Show();

        var trayHost = new FakeTrayIconHost();
        var tray = new SystemTrayService(localization, dashboard, macroVm, overlayVm, controller, gate, () => { }, () => { }, () => overlayCoordinator.Toggle(), () => { }, () => trayHost);
        tray.Initialize();

        // Start a recording and simulate a held mouse button
        macroRecorder.Start(new RecordingOptions { RecordMouse = true, RecordMovement = false });
        hook.Raise(new RawInputEvent(RawInputKind.MouseDown, TimeSpan.FromMilliseconds(10), new ScreenPoint(25, 25), MouseButton.Left));
        hook.Raise(new RawInputEvent(RawInputKind.MouseUp, TimeSpan.FromMilliseconds(20), new ScreenPoint(25, 25), MouseButton.Left));
        mouse.ButtonDown(MouseButton.Right);

        using var host = Host.CreateDefaultBuilder()
            .ConfigureServices(services =>
            {
                services.AddSingleton<IAutomationSessionGate>(gate);
                services.AddSingleton<IAutomationController>(controller);
                services.AddSingleton(settings);
                services.AddSingleton(profiles);
                services.AddSingleton(overlayCoordinator);
                services.AddSingleton(tray);
                services.AddSingleton<IHotkeyManager>(hotkeys);
            })
            .Build();
        await host.StartAsync();

        App.ExecuteShutdownCleanup(host.Services, host, NullLogger.Instance);

        Assert.Equal(RecordingState.Idle, macroRecorder.State);
        Assert.NotNull(macroRecorder.LastRecording);
        Assert.Single(macroRecorder.LastRecording!.Actions);
        Assert.False(mouse.HasHeldInputs);
        Assert.Equal(1, overlayHost.CloseCalls);
        Assert.Equal(1, trayHost.DisposeCount);
        Assert.Empty(registrar.Registered);

        dashboard.Dispose();
        macroVm.Dispose();
        seqEngine.Dispose();
        clickEngine.Dispose();
    }

    [Fact]
    public void ExecuteShutdownCleanup_ContinuesWhenEmergencyStopThrows()
    {
        var paths = new TestPathProvider(_tempDir);
        var localization = new LocalizationService();
        var gate = new AutomationSessionGate();
        var registrar = new FakeHotkeyRegistrar();
        var failingController = new ControllableController(() => throw new InvalidOperationException("Simulated shutdown error"));
        var hotkeys = new HotkeyManager(registrar, failingController, NullLogger<HotkeyManager>.Instance);
        var settings = new ApplicationSettingsCoordinator(new JsonSettingsStore(paths), new FakeThemeService(), localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        settings.Initialize();
        var trayHost = new FakeTrayIconHost();
        var mouse = new FakeMouseInput();
        var keyboard = new FakeKeyboardInput();
        var clock = new FakeClock();
        var clickEngine = new AutoClickEngine(mouse, clock, NullLogger<AutoClickEngine>.Instance, gate);
        var seqEngine = new SequenceEngine(mouse, clock, NullLogger<SequenceEngine>.Instance, gate);
        var macroPlayer = new MacroPlayer(mouse, keyboard, clock, gate, NullLogger<MacroPlayer>.Instance);
        var macroRecorder = new MacroRecorder(new FakeInputHook(), clock, Array.Empty<IRecordingFilter>(), NullLogger<MacroRecorder>.Instance, gate);
        var dashboard = new DashboardViewModel(clickEngine, mouse, new FakeScreenInfo(), new StubPositionPicker(), localization, refreshInterval: Timeout.InfiniteTimeSpan, gate: gate);
        var macroVm = new MacroRecorderViewModel(macroRecorder, macroPlayer, new InMemoryMacroStore(), localization);
        var overlayVm = new OverlayViewModel(localization, settings, dashboard, macroVm, failingController, gate);
        var tray = new SystemTrayService(localization, dashboard, macroVm, overlayVm, failingController, gate, () => { }, () => { }, () => { }, () => { }, () => trayHost);
        tray.Initialize();

        var services = new ServiceCollection()
            .AddSingleton<IAutomationSessionGate>(gate)
            .AddSingleton<IAutomationController>(failingController)
            .AddSingleton(settings)
            .AddSingleton(tray)
            .AddSingleton<IHotkeyManager>(hotkeys)
            .BuildServiceProvider();

        App.ExecuteShutdownCleanup(services, host: null, NullLogger.Instance);

        Assert.Equal(1, trayHost.DisposeCount);
        Assert.Empty(registrar.Registered);

        overlayVm.Dispose();
        macroVm.Dispose();
        dashboard.Dispose();
        seqEngine.Dispose();
        clickEngine.Dispose();
    }

    [Fact]
    public void MainWindow_CloseToHide_PreservesInstanceAndViewModel_UntilCloseForShutdown()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var paths = new TestPathProvider(_tempDir);
                var localization = new LocalizationService();
                var gate = new AutomationSessionGate();
                var mouse = new FakeMouseInput();
                var keyboard = new FakeKeyboardInput();
                var clock = new FakeClock();
                using var clickEngine = new AutoClickEngine(mouse, clock, NullLogger<AutoClickEngine>.Instance, gate);
                using var seqEngine = new SequenceEngine(mouse, clock, NullLogger<SequenceEngine>.Instance, gate);
                var macroPlayer = new MacroPlayer(mouse, keyboard, clock, gate, NullLogger<MacroPlayer>.Instance);
                var macroRecorder = new MacroRecorder(new FakeInputHook(), clock, Array.Empty<IRecordingFilter>(), NullLogger<MacroRecorder>.Instance, gate);
                using var dashboard = new DashboardViewModel(clickEngine, mouse, new FakeScreenInfo(), new StubPositionPicker(), localization, refreshInterval: Timeout.InfiniteTimeSpan, gate: gate);
                using var advanced = new AdvancedViewModel(seqEngine, new FakeScreenInfo(), new StubPositionPicker(), new StubPositionPreview(), localization, gate);
                using var macroVm = new MacroRecorderViewModel(macroRecorder, macroPlayer, new InMemoryMacroStore(), localization);
                var controller = new AutomationController(clickEngine, seqEngine, gate, dashboard, [mouse, keyboard], NullLogger<AutomationController>.Instance, macro: macroPlayer, recorder: macroRecorder);
                using var hotkeys = new HotkeyManager(new FakeHotkeyRegistrar(), controller, NullLogger<HotkeyManager>.Instance);
                using var hotkeysVm = new HotkeysViewModel(hotkeys, localization);
                using var settings = new ApplicationSettingsCoordinator(new JsonSettingsStore(paths), new FakeThemeService(), localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
                settings.Initialize();
                using var settingsVm = new SettingsViewModel(new FakeThemeService(), localization, hotkeysVm, settings);
                using var mainVm = new MainWindowViewModel(
                    localization,
                    new FakeThemeService(),
                    dashboard,
                    advanced,
                    hotkeysVm,
                    macroVm,
                    settingsVm,
                    openHotkeys => new NotificationCenterViewModel(controller, hotkeys, localization, openHotkeys));

                var app = System.Windows.Application.Current ?? new System.Windows.Application
                {
                    ShutdownMode = ShutdownMode.OnExplicitShutdown
                };
                if (app.Resources.MergedDictionaries.Count == 0)
                {
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    {
                        Source = new Uri("/AutoClicker.App;component/Themes/Light.xaml", UriKind.Relative)
                    });
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    {
                        Source = new Uri("/AutoClicker.App;component/Styles/ComboBox.xaml", UriKind.Relative)
                    });
                }

                var window = new MainWindow(mainVm);
                window.Show();
                Assert.True(window.IsVisible);

                // Ordinary close hides without disposing ViewModels
                window.Close();
                Assert.False(window.IsVisible);
                Assert.Same(mainVm, window.DataContext);
                Assert.True(window.IsLoaded);

                // Restore reuses the same instance
                window.RestoreFromTray();
                Assert.True(window.IsVisible);

                // Full exit allows actual close
                window.CloseForShutdown();
                Assert.False(window.IsVisible);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            throw new AggregateException(failure);
        }
    }

    [Fact]
    public async Task GlobalHotkeys_OverlayToggleAndF9EmergencyStop_WorkWhileAllWindowsHidden()
    {
        var paths = new TestPathProvider(_tempDir);
        var localization = new LocalizationService();
        var gate = new AutomationSessionGate();
        var mouse = new FakeMouseInput();
        var keyboard = new FakeKeyboardInput();
        var clock = new FakeClock();
        var registrar = new FakeHotkeyRegistrar();
        using var clickEngine = new AutoClickEngine(mouse, clock, NullLogger<AutoClickEngine>.Instance, gate);
        using var seqEngine = new SequenceEngine(mouse, clock, NullLogger<SequenceEngine>.Instance, gate);
        var macroPlayer = new MacroPlayer(mouse, keyboard, clock, gate, NullLogger<MacroPlayer>.Instance);
        var macroRecorder = new MacroRecorder(new FakeInputHook(), clock, Array.Empty<IRecordingFilter>(), NullLogger<MacroRecorder>.Instance, gate);
        using var dashboard = new DashboardViewModel(clickEngine, mouse, new FakeScreenInfo(), new StubPositionPicker(), localization, refreshInterval: Timeout.InfiniteTimeSpan, gate: gate);
        using var macroVm = new MacroRecorderViewModel(macroRecorder, macroPlayer, new InMemoryMacroStore(), localization);
        var controller = new AutomationController(clickEngine, seqEngine, gate, dashboard, [mouse, keyboard], NullLogger<AutomationController>.Instance, macro: macroPlayer, recorder: macroRecorder);

        OverlayCoordinator? overlayCoordinator = null;
        using var hotkeys = new HotkeyManager(
            registrar,
            controller,
            NullLogger<HotkeyManager>.Instance,
            customActionHandler: action =>
            {
                if (action == HotkeyAction.OverlayShowHide)
                {
                    overlayCoordinator?.Toggle();
                }
            });
        using var settings = new ApplicationSettingsCoordinator(new JsonSettingsStore(paths), new FakeThemeService(), localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        settings.Initialize();
        using var overlayVm = new OverlayViewModel(localization, settings, dashboard, macroVm, controller, gate);
        var overlayHost = new FakeOverlayHost();
        overlayCoordinator = new OverlayCoordinator(overlayVm, settings, () => overlayHost, () => (new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1040)));

        // Both windows hidden; OverlayShowHide hotkey restores Overlay
        Assert.False(overlayCoordinator.IsVisible);
        Assert.True(registrar.Press(HotkeyDefaults.For(HotkeyAction.OverlayShowHide)!.Value));
        Assert.True(overlayCoordinator.IsVisible);

        // Hide Overlay again; start automation + hold input; F9 stops and releases held input
        overlayCoordinator.Hide();
        Assert.False(overlayCoordinator.IsVisible);
        mouse.ButtonDown(MouseButton.Left);
        dashboard.StartCommand.Execute(null);
        Assert.True(dashboard.IsSessionActive);

        Assert.True(registrar.Press(HotkeyDefaults.For(HotkeyAction.EmergencyStop)!.Value));
        await Task.Delay(100);

        Assert.False(dashboard.IsSessionActive);
        Assert.False(mouse.HasHeldInputs);

        overlayCoordinator.CloseForShutdown();
    }

    [Fact]
    public void ExecuteShutdownCleanup_WhenEmergencyStopCompletesInTime_DoesNotInvokeBackstop()
    {
        var mouse = new FakeMouseInput();
        var keyboard = new FakeKeyboardInput();
        var controller = new ControllableController(() => Task.FromResult(new AutomationNotice(ControlOutcome.EmergencyStopped)));

        var services = new ServiceCollection()
            .AddSingleton<IAutomationController>(controller)
            .AddSingleton<IHeldInputReleaser>(mouse)
            .AddSingleton<IHeldInputReleaser>(keyboard)
            .BuildServiceProvider();

        App.ExecuteShutdownCleanup(services, host: null, NullLogger.Instance, TimeSpan.FromSeconds(1));

        Assert.Equal(0, mouse.ReleaseCalls);
        Assert.Equal(0, keyboard.ReleaseCalls);
    }

    [Fact]
    public void ExecuteShutdownCleanup_WhenEmergencyStopTimesOut_InvokesBackstopAndReleasesHeldInputs()
    {
        var mouse = new FakeMouseInput();
        var keyboard = new FakeKeyboardInput();
        mouse.ButtonDown(MouseButton.Left);
        keyboard.KeyDown(0x41, false);

        var tcs = new TaskCompletionSource<AutomationNotice>(TaskCreationOptions.RunContinuationsAsynchronously);
        var controller = new ControllableController(() => tcs.Task);

        var services = new ServiceCollection()
            .AddSingleton<IAutomationSessionGate, AutomationSessionGate>()
            .AddSingleton<IAutomationController>(controller)
            .AddSingleton<IHeldInputReleaser>(mouse)
            .AddSingleton<IHeldInputReleaser>(keyboard)
            .BuildServiceProvider();

        App.ExecuteShutdownCleanup(services, host: null, NullLogger.Instance, TimeSpan.FromMilliseconds(30));

        Assert.Equal(1, mouse.ReleaseCalls);
        Assert.Equal(1, keyboard.ReleaseCalls);
        Assert.False(mouse.HasHeldInputs);
        Assert.False(keyboard.HasHeldInputs);

        // Late completion after shutdown cleanup must not throw.
        tcs.SetResult(new AutomationNotice(ControlOutcome.EmergencyStopIncomplete));
    }

    [Fact]
    public void ExecuteShutdownCleanup_WhenEmergencyStopFaults_InvokesBackstopAndReleasesHeldInputs()
    {
        var mouse = new FakeMouseInput();
        var keyboard = new FakeKeyboardInput();
        mouse.ButtonDown(MouseButton.Right);
        keyboard.KeyDown(0x42, false);

        var controller = new ControllableController(() => Task.FromException<AutomationNotice>(new InvalidOperationException("Faulted")));

        var services = new ServiceCollection()
            .AddSingleton<IAutomationController>(controller)
            .AddSingleton<IHeldInputReleaser>(mouse)
            .AddSingleton<IHeldInputReleaser>(keyboard)
            .BuildServiceProvider();

        App.ExecuteShutdownCleanup(services, host: null, NullLogger.Instance, TimeSpan.FromSeconds(1));

        Assert.Equal(1, mouse.ReleaseCalls);
        Assert.Equal(1, keyboard.ReleaseCalls);
        Assert.False(mouse.HasHeldInputs);
        Assert.False(keyboard.HasHeldInputs);
    }
}
