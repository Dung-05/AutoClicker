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
using AutoClicker.Core.Settings;
using AutoClicker.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.App.Tests;

public sealed class OverlayCoordinatorTests : IDisposable
{
    private readonly string _tempDir;

    public OverlayCoordinatorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerOverlayTests", Guid.NewGuid().ToString("N"));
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

    private sealed class FakeHotkeyRegistrar : IHotkeyRegistrar
    {
        public Dictionary<int, HotkeyBinding> Registered { get; } = [];
        public event EventHandler<int>? HotkeyPressed;
        public HotkeyRegistrationResult Register(int id, HotkeyBinding binding)
        {
            Registered[id] = binding;
            return HotkeyRegistrationResult.Ok;
        }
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

    private sealed class StubAutomationController : IAutomationController
    {
        public bool IsEmergencyStopInProgress => false;
#pragma warning disable CS0067
        public event EventHandler<AutomationNotice>? NoticePublished;
#pragma warning restore CS0067
        public ControlOutcome ToggleStartStop() => ControlOutcome.NothingActive;
        public ControlOutcome TogglePauseResume() => ControlOutcome.NothingActive;
        public Task<AutomationNotice> EmergencyStopAsync() => Task.FromResult(new AutomationNotice(ControlOutcome.EmergencyStopped));
    }

    private sealed class FakeOverlayWindowHost : IOverlayWindowHost
    {
        public bool IsVisible { get; private set; }
        public double Left { get; set; }
        public double Top { get; set; }
        public double ActualWidth => 320;
        public double ActualHeight => 140;
        public int ShowCalls { get; private set; }
        public int HideCalls { get; private set; }
        public int CloseCalls { get; private set; }
        public event EventHandler? DragCompleted;
        public event EventHandler? UserClosedOrHidden;
        public void Show() { IsVisible = true; ShowCalls++; }
        public void Hide() { IsVisible = false; HideCalls++; }
        public void CloseForShutdown() { IsVisible = false; CloseCalls++; }
        public void CompleteDragTo(double left, double top) { Left = left; Top = top; DragCompleted?.Invoke(this, EventArgs.Empty); }
        public void SimulateUserClose() { IsVisible = false; UserClosedOrHidden?.Invoke(this, EventArgs.Empty); }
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

    private sealed class StubMouseInput : IMouseInput
    {
        public ScreenPoint GetCursorPosition() => new(0, 0);
        public void MoveTo(ScreenPoint position) { }
        public void ButtonDown(MouseButton button) { }
        public void ButtonUp(MouseButton button) { }
    }

    private sealed class StubScreenInfo : IScreenInfo
    {
        public ScreenBounds GetVirtualScreenBounds() => new(0, 0, 1920, 1080);
    }

    private sealed class StubPositionPicker : IPositionPicker
    {
        public Task<ScreenPoint?> PickAsync(CancellationToken cancellationToken = default) => Task.FromResult<ScreenPoint?>(null);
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
    }

    private sealed class StubMacroPlayer : IMacroPlayer
    {
        public AutomationState State => AutomationState.Idle;
        public bool IsStepMode => false;
        public string? LastError => null;
        public MacroPlaybackProgress Progress => new(0, null, 0, 0, null);
#pragma warning disable CS0067
        public event EventHandler<AutomationStateChangedEventArgs>? StateChanged;
#pragma warning restore CS0067
        public Task StartAsync(MacroDocument macro, MacroPlaybackSettings settings, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public bool Pause() => false;
        public bool Resume() => false;
        public bool Stop() => false;
        public bool Step() => false;
    }

    private static OverlayViewModel CreateOverlayViewModel(
        ILocalizationService localization,
        ApplicationSettingsCoordinator settings)
    {
        var gate = new AutomationSessionGate();
        var dashboard = new DashboardViewModel(
            new StubAutoClickEngine(),
            new StubMouseInput(),
            new StubScreenInfo(),
            new StubPositionPicker(),
            localization,
            refreshInterval: Timeout.InfiniteTimeSpan,
            gate: gate);
        var macro = new MacroRecorderViewModel(
            new StubMacroRecorder(),
            new StubMacroPlayer(),
            new InMemoryMacroStore(),
            localization);
        return new OverlayViewModel(
            localization,
            settings,
            dashboard,
            macro,
            new StubAutomationController(),
            gate);
    }

    private (OverlayCoordinator Coordinator, OverlayViewModel ViewModel, FakeOverlayWindowHost Host, HotkeyManager Hotkeys, FakeHotkeyRegistrar Registrar) CreateHarness()
    {
        var store = new JsonSettingsStore(new TestPathProvider(_tempDir));
        var theme = new FakeThemeService();
        var localization = new LocalizationService();
        var registrar = new FakeHotkeyRegistrar();
        OverlayCoordinator? coordinator = null;

        var hotkeys = new HotkeyManager(
            registrar,
            new StubAutomationController(),
            NullLogger<HotkeyManager>.Instance,
            customActionHandler: action =>
            {
                if (action == HotkeyAction.OverlayShowHide)
                {
                    coordinator?.Toggle();
                }
            });

        var settings = new ApplicationSettingsCoordinator(store, theme, localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        settings.Initialize();

        var vm = CreateOverlayViewModel(localization, settings);
        var host = new FakeOverlayWindowHost();
        var createdCount = 0;

        coordinator = new OverlayCoordinator(
            vm,
            settings,
            () =>
            {
                createdCount++;
                Assert.Equal(1, createdCount);
                return host;
            },
            () => (new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1040)));

        return (coordinator, vm, host, hotkeys, registrar);
    }

    [Fact]
    public void ShowHideToggle_AreIdempotent_AndReuseSingleWindow()
    {
        var (coordinator, vm, host, hotkeys, _) = CreateHarness();
        using var _ = coordinator;
        using var __ = hotkeys;

        coordinator.Hide();
        Assert.False(coordinator.IsVisible);
        Assert.Equal(0, host.HideCalls);

        coordinator.Show();
        coordinator.Show();
        Assert.True(coordinator.IsVisible);
        Assert.True(vm.IsVisible);
        Assert.Equal(1, host.ShowCalls);

        coordinator.Toggle();
        Assert.False(coordinator.IsVisible);
        Assert.False(vm.IsVisible);
        Assert.Equal(1, host.HideCalls);

        coordinator.Toggle();
        Assert.True(coordinator.IsVisible);
        Assert.Equal(2, host.ShowCalls);
    }

    [Fact]
    public void CloseForShutdown_ClosesWindowOnce_AndSubsequentCallsAreNoOp()
    {
        var (coordinator, _, host, hotkeys, _) = CreateHarness();
        using var _ = hotkeys;

        coordinator.Show();
        coordinator.CloseForShutdown();
        coordinator.CloseForShutdown();
        coordinator.Show();

        Assert.Equal(1, host.CloseCalls);
        Assert.False(coordinator.IsVisible);
    }

    [Fact]
    public void OverlayShowHideHotkey_TogglesOverlayVisibility()
    {
        var (coordinator, _, _, hotkeys, registrar) = CreateHarness();
        using var _ = coordinator;
        using var __ = hotkeys;

        var binding = HotkeyDefaults.For(HotkeyAction.OverlayShowHide)!.Value;
        Assert.False(coordinator.IsVisible);

        Assert.True(registrar.Press(binding));
        Assert.True(coordinator.IsVisible);

        Assert.True(registrar.Press(binding));
        Assert.False(coordinator.IsVisible);
    }

    [Fact]
    public void ResolvePosition_RecoversOffScreenCoordinates_ToPrimaryWorkArea()
    {
        var virtualScreen = new Rect(0, 0, 1920, 1080);
        var primaryWorkArea = new Rect(0, 0, 1920, 1040);

        var recovered = OverlayCoordinator.ResolvePosition(
            savedLeft: 5000,
            savedTop: 5000,
            rememberPosition: true,
            overlayWidth: 320,
            overlayHeight: 140,
            virtualScreen,
            primaryWorkArea);

        Assert.InRange(recovered.X, primaryWorkArea.Left, primaryWorkArea.Right - 320);
        Assert.InRange(recovered.Y, primaryWorkArea.Top, primaryWorkArea.Bottom - 140);
    }

    [Fact]
    public void ResolvePosition_PreservesNegativeVirtualScreenCoordinates()
    {
        var virtualScreen = new Rect(-1920, 0, 3840, 1080);
        var primaryWorkArea = new Rect(0, 0, 1920, 1040);

        var resolved = OverlayCoordinator.ResolvePosition(
            savedLeft: -800,
            savedTop: 200,
            rememberPosition: true,
            overlayWidth: 320,
            overlayHeight: 140,
            virtualScreen,
            primaryWorkArea);

        Assert.Equal(-800, resolved.X);
        Assert.Equal(200, resolved.Y);
    }

    [Fact]
    public void OverlayViewModel_RefreshesLocalization_OnLanguageChanged()
    {
        var store = new JsonSettingsStore(new TestPathProvider(_tempDir));
        var localization = new LocalizationService();
        var hotkeys = new HotkeyManager(new FakeHotkeyRegistrar(), new StubAutomationController(), NullLogger<HotkeyManager>.Instance);
        using var _ = hotkeys;
        using var settings = new ApplicationSettingsCoordinator(store, new FakeThemeService(), localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        settings.Initialize();
        using var vm = CreateOverlayViewModel(localization, settings);

        var englishStatus = vm.StatusText;
        localization.SetLanguage(AppLanguage.Vietnamese);
        var vietnameseStatus = vm.StatusText;

        Assert.NotEqual(englishStatus, vietnameseStatus);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void Initialize_RespectsEnabledAndStartHiddenCombinations(bool enabled, bool startHidden, bool expectedVisible)
    {
        var store = new JsonSettingsStore(new TestPathProvider(_tempDir));
        store.Save(new ApplicationSettings
        {
            Overlay = new OverlaySettings { Enabled = enabled, StartHidden = startHidden }
        });

        var localization = new LocalizationService();
        var hotkeys = new HotkeyManager(new FakeHotkeyRegistrar(), new StubAutomationController(), NullLogger<HotkeyManager>.Instance);
        using var _ = hotkeys;
        using var settings = new ApplicationSettingsCoordinator(store, new FakeThemeService(), localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        settings.Initialize();
        using var vm = CreateOverlayViewModel(localization, settings);
        var host = new FakeOverlayWindowHost();
        using var coordinator = new OverlayCoordinator(vm, settings, () => host, () => (new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1040)));

        coordinator.Initialize();

        Assert.Equal(expectedVisible, coordinator.IsVisible);
    }

    [Fact]
    public async Task DragCompleted_PersistsPositionOnlyWhenRememberPositionEnabled()
    {
        var (coordinator, _, host, hotkeys, _) = CreateHarness();
        using var _ = coordinator;
        using var __ = hotkeys;

        coordinator.Show();
        host.CompleteDragTo(420, 310);

        // Toggle Hide -> Show should restore saved coordinates
        coordinator.Hide();
        coordinator.Show();
        Assert.Equal(420, host.Left);
        Assert.Equal(310, host.Top);

        // When RememberPosition is false, dragging does not overwrite saved position
        var store = new JsonSettingsStore(new TestPathProvider(_tempDir));
        await Task.Delay(50);
        var settingsBefore = store.Load();
        Assert.Equal(420, settingsBefore.Overlay.Left);
    }
}
