using System.IO;
using System.Windows;
using System.Windows.Automation;
using AutoClicker.App.Services;
using AutoClicker.App.ViewModels;
using AutoClicker.App.Views;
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
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.App.Tests;

[Collection("WpfApplication")]
public sealed class Stage8b4DashboardAndHotkeyLabelsTests : IDisposable
{
    private readonly string _tempDir;

    public Stage8b4DashboardAndHotkeyLabelsTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerStage8b4Tests", Guid.NewGuid().ToString("N"));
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

    private sealed class StubClock : IAutomationClock
    {
        private sealed class Scope : IDisposable { public void Dispose() { } }
        public TimeSpan Elapsed => TimeSpan.Zero;
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.CompletedTask;
        public IDisposable EnterHighResolution() => new Scope();
    }

    private sealed class StubMouse : IMouseInput, IHeldInputReleaser
    {
        public bool HasHeldInputs => false;
        public ScreenPoint GetCursorPosition() => new(100, 100);
        public void MoveTo(ScreenPoint position) { }
        public void ButtonDown(MouseButton button) { }
        public void ButtonUp(MouseButton button) { }
        public int ReleaseAll() => 0;
    }

    private sealed class StubKeyboard : IKeyboardInput, IHeldInputReleaser
    {
        public bool HasHeldInputs => false;
        public void KeyDown(int virtualKey, bool extended) { }
        public void KeyUp(int virtualKey, bool extended) { }
        public int ReleaseAll() => 0;
    }

    private sealed class StubScreen : IScreenInfo
    {
        public ScreenBounds GetVirtualScreenBounds() => new(0, 0, 1920, 1080);
    }

    private sealed class StubPicker : IPositionPicker
    {
        public Task<ScreenPoint?> PickAsync(CancellationToken cancellationToken = default) => Task.FromResult<ScreenPoint?>(null);
    }

    private sealed class StubAutoClick : IAutoClickEngine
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

    private sealed class StubInputHook : IInputHook
    {
        public bool IsInstalled => false;
#pragma warning disable CS0067
        public event EventHandler<RawInputEvent>? InputReceived;
#pragma warning restore CS0067
        public void Install(bool captureMouse, bool captureKeyboard) { }
        public void Uninstall() { }
        public void Dispose() { }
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

    private static HotkeyManager CreateHotkeyManager()
    {
        var manager = new HotkeyManager(
            new StubRegistrar(),
            new StubController(),
            NullLogger<HotkeyManager>.Instance);
        manager.Initialize(AutoClicker.Core.Settings.ApplicationSettings.CreateDefault());
        return manager;
    }

    private static DashboardViewModel CreateDashboard(IHotkeyManager? hotkeys = null)
    {
        var loc = new LocalizationService();
        return new DashboardViewModel(
            new StubAutoClick(),
            new StubMouse(),
            new StubScreen(),
            new StubPicker(),
            loc,
            refreshInterval: Timeout.InfiniteTimeSpan,
            gate: new AutomationSessionGate(),
            hotkeys: hotkeys);
    }

    private static MacroRecorderViewModel CreateMacroRecorder(AutomationSessionGate? gate = null)
    {
        var sessionGate = gate ?? new AutomationSessionGate();
        var clock = new StubClock();
        var recorder = new MacroRecorder(new StubInputHook(), clock, [], NullLogger<MacroRecorder>.Instance, sessionGate);
        var player = new MacroPlayer(new StubMouse(), new StubKeyboard(), clock, sessionGate, NullLogger<MacroPlayer>.Instance);
        return new MacroRecorderViewModel(recorder, player, new InMemoryMacroStore(), new LocalizationService());
    }

    [Fact]
    public void NavigationTitle_IsAutoClick_InEnglishAndVietnamese()
    {
        var loc = new LocalizationService();
        loc.SetLanguage(AppLanguage.English);
        Assert.Equal("Auto Click", loc.GetString("Nav.Dashboard"));
        Assert.False(string.IsNullOrWhiteSpace(loc.GetString("Dashboard.FocusInvalidField")));

        loc.SetLanguage(AppLanguage.Vietnamese);
        Assert.Equal("Auto Click", loc.GetString("Nav.Dashboard"));
        Assert.False(string.IsNullOrWhiteSpace(loc.GetString("Dashboard.FocusInvalidField")));
    }

    [Fact]
    public void DashboardView_PlacesStatisticsAboveClickSettings()
    {
        RunOnSta(() =>
        {
            using var vm = CreateDashboard();
            var view = new DashboardView { DataContext = vm };

            var descendants = FindLogicalDescendants(view).OfType<FrameworkElement>().ToList();
            var statsIndex = descendants.FindIndex(e => e.Name == "DashboardStatisticsCard" || AutomationProperties.GetAutomationId(e) == "DashboardStatisticsCard");
            var hoursIndex = descendants.FindIndex(e => e.Name == "HoursBox");

            Assert.True(statsIndex >= 0, "DashboardStatisticsCard should exist in DashboardView.");
            Assert.True(hoursIndex >= 0, "HoursBox should exist in DashboardView.");
            Assert.True(statsIndex < hoursIndex, "Statistics card should appear above the Click settings inputs.");
        });
    }

    [Fact]
    public void DashboardViewModel_IdentifiesInvalidFields_AndRaisesFocusRequest()
    {
        using var vm = CreateDashboard();
        var requested = new List<DashboardField>();
        vm.FocusInvalidFieldRequested += (_, field) => requested.Add(field);

        vm.Hours = "abc";
        Assert.Equal(DashboardField.Hours, vm.InvalidField);
        Assert.True(vm.IsHoursInvalid);
        Assert.NotEqual(StartResult.Started, vm.TryStart());
        Assert.Equal([DashboardField.Hours], requested);

        vm.Hours = "0";
        vm.Milliseconds = "0";
        Assert.Equal(DashboardField.Milliseconds, vm.InvalidField);
        Assert.True(vm.IsMillisecondsInvalid);
        vm.FocusInvalidFieldCommand.Execute(null);
        Assert.Equal([DashboardField.Hours, DashboardField.Milliseconds], requested);

        vm.Milliseconds = "100";
        vm.IsInfinite = false;
        vm.ClickCountText = "0";
        Assert.Equal(DashboardField.ClickCount, vm.InvalidField);
        Assert.True(vm.IsClickCountInvalid);

        vm.IsInfinite = true;
        vm.SelectedPositionMode = ClickPositionMode.Fixed;
        vm.PositionX = "not-a-number";
        Assert.Equal(DashboardField.PositionX, vm.InvalidField);
        Assert.True(vm.IsPositionXInvalid);

        vm.PositionX = "100";
        Assert.Equal(DashboardField.None, vm.InvalidField);
        Assert.False(vm.IsPositionXInvalid);
    }

    [Fact]
    public async Task DashboardAndMacroAndOverlay_BindAndRefreshDynamicHotkeys_AndHandleUnassigned()
    {
        using var hotkeys = CreateHotkeyManager();
        using var dashboard = CreateDashboard(hotkeys);
        var gate = new AutomationSessionGate();
        using var macro = CreateMacroRecorder(gate);
        macro.AttachHotkeys(hotkeys);

        var loc = new LocalizationService();
        var pathProvider = new TestPathProvider(_tempDir);
        using var settingsCoordinator = new ApplicationSettingsCoordinator(
            new JsonSettingsStore(pathProvider),
            new FakeThemeService(),
            loc,
            hotkeys,
            NullLogger<ApplicationSettingsCoordinator>.Instance);
        settingsCoordinator.Initialize();

        using var overlay = new OverlayViewModel(loc, settingsCoordinator, dashboard, macro, new StubController(), gate, hotkeys: hotkeys);

        Assert.True(dashboard.HasStartHotkey);
        Assert.Equal(HotkeyDefaults.For(HotkeyAction.StartStop)!.Value.ToString(), dashboard.StartHotkeyText);
        Assert.False(dashboard.HasPauseResumeHotkey);
        Assert.Equal(string.Empty, dashboard.PauseResumeHotkeyText);
        Assert.Equal(HotkeyDefaults.For(HotkeyAction.MacroRecordingToggle)!.Value.ToString(), macro.RecordHotkeyText);
        Assert.Equal(HotkeyDefaults.For(HotkeyAction.MacroPlaybackStartStop)!.Value.ToString(), macro.PlayStopHotkeyText);
        Assert.Equal(HotkeyDefaults.For(HotkeyAction.MacroPlaybackPauseResume)!.Value.ToString(), macro.PauseResumeHotkeyText);
        Assert.Equal(HotkeyDefaults.For(HotkeyAction.OverlayShowHide)!.Value.ToString(), overlay.ToggleOverlayHotkeyText);

        var newStart = new HotkeyBinding(HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x77); // Ctrl + Shift + F8
        hotkeys.Assign(HotkeyAction.StartStop, newStart);
        Assert.Equal(newStart.ToString(), dashboard.StartHotkeyText);
        Assert.Equal(newStart.ToString(), overlay.AutoClickStartHotkeyText);

        var newPause = new HotkeyBinding(HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x76); // Ctrl + Shift + F7
        hotkeys.Assign(HotkeyAction.PauseResume, newPause);
        Assert.True(dashboard.HasPauseResumeHotkey);
        Assert.Equal(newPause.ToString(), dashboard.PauseResumeHotkeyText);
        Assert.Equal(newPause.ToString(), overlay.AutoClickPauseResumeHotkeyText);

        hotkeys.SetEnabled(HotkeyAction.StartStop, false);
        Assert.False(dashboard.HasStartHotkey);
        Assert.Equal(string.Empty, dashboard.StartHotkeyText);

        hotkeys.Clear(HotkeyAction.MacroRecordingToggle);
        Assert.False(macro.HasRecordHotkey);
        Assert.Equal(string.Empty, macro.RecordHotkeyText);
        Assert.Equal(string.Empty, overlay.RecordHotkeyText);

        await settingsCoordinator.FlushAsync();
    }

    private static IEnumerable<DependencyObject> FindLogicalDescendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject dep)
            {
                yield return dep;
                foreach (var nested in FindLogicalDescendants(dep))
                {
                    yield return nested;
                }
            }
        }
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = System.Windows.Application.Current ?? new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                if (app.Resources.MergedDictionaries.Count == 0)
                {
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Themes/Light.xaml", UriKind.Relative) });
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Styles/ComboBox.xaml", UriKind.Relative) });
                }

                action();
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
}
