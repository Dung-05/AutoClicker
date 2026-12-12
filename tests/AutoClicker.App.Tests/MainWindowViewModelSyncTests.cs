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

public sealed class MainWindowViewModelSyncTests : IDisposable
{
    private readonly string _tempDir;

    public MainWindowViewModelSyncTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerMainSyncTests", Guid.NewGuid().ToString("N"));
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
        public int SetCalls { get; private set; }
        public event EventHandler? ThemeChanged;

        public void SetTheme(AppTheme theme)
        {
            if (CurrentTheme == theme)
            {
                return;
            }

            SetCalls++;
            CurrentTheme = theme;
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class StubClickEngine : IAutoClickEngine
    {
        public AutomationState State => AutomationState.Idle;
        public string? LastError => null;
#pragma warning disable CS0067
        public event EventHandler<AutomationStateChangedEventArgs>? StateChanged;
        public event EventHandler<ClickStatistics>? StatisticsChanged;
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
        public event EventHandler<SequenceProgress>? ProgressChanged;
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
        public void Click(MouseButton button, ClickType clickType) { }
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

    private sealed class StubRecorder : IMacroRecorder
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

    private sealed class StubPlayer : IMacroPlayer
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

    private sealed class CountingSettingsStore(string path) : ISettingsStore
    {
        private ApplicationSettings _saved = ApplicationSettings.CreateDefault();
        public string SettingsPath => path;
        public int SaveCalls { get; private set; }
        public ApplicationSettings Load() => _saved;
        public void Save(ApplicationSettings settings)
        {
            SaveCalls++;
            _saved = settings;
        }
    }

    private static (
        MainWindowViewModel Main,
        SettingsViewModel Settings,
        ApplicationSettingsCoordinator Coordinator,
        FakeThemeService Theme,
        LocalizationService Localization,
        HotkeyManager Hotkeys,
        CountingSettingsStore Store) CreateHarness(string dataDir)
    {
        var store = new CountingSettingsStore(Path.Combine(dataDir, JsonSettingsStore.SettingsFileName));
        var theme = new FakeThemeService();
        var localization = new LocalizationService();
        var hotkeys = new HotkeyManager(new StubRegistrar(), new StubController(), NullLogger<HotkeyManager>.Instance);
        var coordinator = new ApplicationSettingsCoordinator(store, theme, localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        coordinator.Initialize();

        var gate = new AutomationSessionGate();
        var dashboard = new DashboardViewModel(new StubClickEngine(), new StubMouseInput(), new StubScreenInfo(), new StubPicker(), localization, gate: gate);
        var advanced = new AdvancedViewModel(new StubSequenceEngine(), new StubScreenInfo(), new StubPicker(), new StubPreview(), localization, gate);
        var hotkeysVm = new HotkeysViewModel(hotkeys, localization);
        var macroRecorder = new MacroRecorderViewModel(new StubRecorder(), new StubPlayer(), new InMemoryMacroStore(), localization);
        var settingsVm = new SettingsViewModel(theme, localization, hotkeysVm, coordinator);
        var mainVm = new MainWindowViewModel(
            localization,
            theme,
            dashboard,
            advanced,
            hotkeysVm,
            macroRecorder,
            settingsVm,
            openHotkeys => new NotificationCenterViewModel(new StubController(), hotkeys, localization, openHotkeys));

        return (mainVm, settingsVm, coordinator, theme, localization, hotkeys, store);
    }

    [Fact]
    public async Task ThemeChange_FromSettingsOrSidebar_SynchronizesBothWithoutLoops()
    {
        var (main, settings, coordinator, theme, _, hotkeys, store) = CreateHarness(Path.Combine(_tempDir, "theme"));
        using var _ = main;
        using var __ = coordinator;
        using var ___ = hotkeys;

        var mainProps = new List<string?>();
        main.PropertyChanged += (_, e) => mainProps.Add(e.PropertyName);

        settings.SelectedTheme = AppTheme.Dark;
        await coordinator.FlushAsync();

        Assert.Equal(AppTheme.Dark, main.SelectedTheme);
        Assert.Contains(nameof(MainWindowViewModel.SelectedTheme), mainProps);
        Assert.Equal(1, theme.SetCalls);
        Assert.Equal(1, store.SaveCalls);

        main.SelectedTheme = AppTheme.Light;
        await coordinator.FlushAsync();

        Assert.Equal(AppTheme.Light, settings.SelectedTheme);
        Assert.Equal(2, theme.SetCalls);
        Assert.Equal(2, store.SaveCalls);
    }

    [Fact]
    public async Task LanguageChange_FromSettingsOrSidebar_SynchronizesBothWithoutLoops()
    {
        var (main, settings, coordinator, _, localization, hotkeys, store) = CreateHarness(Path.Combine(_tempDir, "lang"));
        using var _ = main;
        using var __ = coordinator;
        using var ___ = hotkeys;

        var mainProps = new List<string?>();
        main.PropertyChanged += (_, e) => mainProps.Add(e.PropertyName);

        settings.SelectedLanguage = AppLanguage.Vietnamese;
        await coordinator.FlushAsync();

        Assert.Equal(AppLanguage.Vietnamese, main.SelectedLanguage);
        Assert.Contains(nameof(MainWindowViewModel.SelectedLanguage), mainProps);
        Assert.Equal(AppLanguage.Vietnamese, localization.CurrentLanguage);
        Assert.Equal(1, store.SaveCalls);

        main.SelectedLanguage = AppLanguage.English;
        await coordinator.FlushAsync();

        Assert.Equal(AppLanguage.English, settings.SelectedLanguage);
        Assert.Equal(AppLanguage.English, localization.CurrentLanguage);
        Assert.Equal(2, store.SaveCalls);
    }

    [Fact]
    public void Dispose_UnsubscribesMainWindowAndSettingsFromThemeAndLanguageEvents()
    {
        var (main, settings, coordinator, theme, localization, hotkeys, _) = CreateHarness(Path.Combine(_tempDir, "dispose"));
        using var __ = coordinator;
        using var ___ = hotkeys;

        main.Dispose();
        main.Dispose();

        theme.SetTheme(AppTheme.Dark);
        localization.SetLanguage(AppLanguage.Vietnamese);

        Assert.Equal(AppTheme.Light, main.SelectedTheme);
        Assert.Equal(AppLanguage.English, main.SelectedLanguage);
        Assert.Equal(AppTheme.Light, settings.SelectedTheme);
        Assert.Equal(AppLanguage.English, settings.SelectedLanguage);
    }
}
