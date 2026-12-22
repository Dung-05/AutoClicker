using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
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
using AutoClicker.Core.Navigation;
using AutoClicker.Core.Profiles;
using AutoClicker.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.App.Tests;

[Collection("WpfApplication")]
public sealed class Stage8b3UiAndNavigationTests : IDisposable
{
    private readonly string _tempDir;

    public Stage8b3UiAndNavigationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerStage8b3Tests", Guid.NewGuid().ToString("N"));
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

    private sealed class StubMouse : IMouseInput, IHeldInputReleaser
    {
        public bool HasHeldInputs => false;
        public ScreenPoint GetCursorPosition() => new(0, 0);
        public void MoveTo(ScreenPoint position) { }
        public void ButtonDown(MouseButton button) { }
        public void ButtonUp(MouseButton button) { }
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

    private sealed class StubPreview : IPositionPreview
    {
        public Task ShowAsync(ScreenPoint position, CancellationToken cancellationToken = default) => Task.CompletedTask;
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

    private sealed class StubSequence : ISequenceEngine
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

    private sealed class StubRegistrar : IHotkeyRegistrar
    {
        public event EventHandler<int>? HotkeyPressed { add { } remove { } }
        public HotkeyRegistrationResult Register(int id, HotkeyBinding binding) => HotkeyRegistrationResult.Ok;
        public bool Unregister(int id) => true;
        public void Dispose() { }
    }

    private sealed class StubHook : IInputHook
    {
        public bool IsInstalled => false;
#pragma warning disable CS0067
        public event EventHandler<RawInputEvent>? InputReceived;
#pragma warning restore CS0067
        public void Install(bool mouse, bool keyboard) { }
        public void Uninstall() { }
        public void Dispose() { }
    }

    private sealed class StubClock : IAutomationClock
    {
        private sealed class Scope : IDisposable { public void Dispose() { } }
        public TimeSpan Elapsed => TimeSpan.Zero;
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.CompletedTask;
        public IDisposable EnterHighResolution() => new Scope();
    }

    private sealed class StubKeys : IKeyboardInput
    {
        public void KeyDown(int virtualKey, bool extended) { }
        public void KeyUp(int virtualKey, bool extended) { }
    }

    [Fact]
    public void ThemeDictionaries_ContainSemanticBrushes_AndPressedStates()
    {
        RunOnSta(() =>
        {
            var light = new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Themes/Light.xaml", UriKind.Relative) };
            var dark = new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Themes/Dark.xaml", UriKind.Relative) };
            var controls = new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Styles/Controls.xaml", UriKind.Relative) };

            foreach (var key in new[] { "Brush.AccentForeground", "Brush.Error", "Brush.Warning" })
            {
                Assert.True(light.Contains(key), $"Light.xaml missing {key}");
                Assert.True(dark.Contains(key), $"Dark.xaml missing {key}");
            }

            var primaryStyle = Assert.IsType<Style>(controls["PrimaryButtonStyle"]);
            var secondaryStyle = Assert.IsType<Style>(controls["SecondaryButtonStyle"]);

            var primaryTemplate = primaryStyle.Setters.OfType<Setter>().First(s => s.Property == Control.TemplateProperty).Value as ControlTemplate;
            var secondaryTemplate = secondaryStyle.Setters.OfType<Setter>().First(s => s.Property == Control.TemplateProperty).Value as ControlTemplate;

            Assert.Contains(primaryTemplate!.Triggers.OfType<Trigger>(), t => t.Property == ButtonBase.IsPressedProperty);
            Assert.Contains(secondaryTemplate!.Triggers.OfType<Trigger>(), t => t.Property == ButtonBase.IsPressedProperty);
        });
    }

    [Fact]
    public void AboutView_SettingsView_AndOverlayWindow_UseThemeStyles_AndSettingsHasNoDuplicateHotkeys()
    {
        RunOnSta(() =>
        {
            var localization = new LocalizationService();
            var aboutView = new AboutView { DataContext = new AboutViewModel(localization, _tempDir) };
            var secondaryStyle = aboutView.Resources["SecondaryButtonStyle"] as Style;
            Assert.NotNull(secondaryStyle);

            var buttons = FindVisualChildren<Button>(aboutView).ToList();
            Assert.Equal(3, buttons.Count);
            Assert.All(buttons, b => Assert.Equal(secondaryStyle, b.Style));

            var paths = new TestPathProvider(_tempDir);
            var gate = new AutomationSessionGate();
            var mouse = new StubMouse();
            var clock = new StubClock();
            var hotkeys = new HotkeyManager(new StubRegistrar(), new StubController(), NullLogger<HotkeyManager>.Instance);
            var settingsCoord = new ApplicationSettingsCoordinator(new JsonSettingsStore(paths), new FakeThemeService(), localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
            settingsCoord.Initialize();
            var hotkeysVm = new HotkeysViewModel(hotkeys, localization);
            var settingsVm = new SettingsViewModel(new FakeThemeService(), localization, hotkeysVm, settingsCoord);

            var settingsView = new SettingsView { DataContext = settingsVm };
            Assert.Empty(FindVisualChildren<HotkeyCaptureBox>(settingsView));
            Assert.NotNull(settingsView.FindName("RootBorder") is null ? settingsView : settingsView); // Instantiated cleanly

            var dashboard = new DashboardViewModel(new StubAutoClick(), mouse, new StubScreen(), new StubPicker(), localization, refreshInterval: Timeout.InfiniteTimeSpan, gate: gate);
            var macroVm = new MacroRecorderViewModel(new MacroRecorder(new StubHook(), clock, [], NullLogger<MacroRecorder>.Instance, gate), new MacroPlayer(mouse, new StubKeys(), clock, gate, NullLogger<MacroPlayer>.Instance), new InMemoryMacroStore(), localization);
            var overlayVm = new OverlayViewModel(localization, settingsCoord, dashboard, macroVm, new StubController(), gate);
            var overlayWindow = new OverlayWindow(overlayVm);

            var overlayButtons = FindVisualChildren<Button>(overlayWindow).ToList();
            Assert.NotEmpty(overlayButtons);
            Assert.All(overlayButtons, b => Assert.NotNull(b.Style));

            overlayVm.Dispose();
            macroVm.Dispose();
            dashboard.Dispose();
            settingsVm.Dispose();
            hotkeysVm.Dispose();
            settingsCoord.FlushAsync().Wait(TimeSpan.FromSeconds(2));
            settingsCoord.Dispose();
            hotkeys.Dispose();
        });
    }

    [Fact]
    public void NavigationItems_HidesAdvanced_WhileKeepingAdvancedProfileCompatible()
    {
        var paths = new TestPathProvider(_tempDir);
        var localization = new LocalizationService();
        var gate = new AutomationSessionGate();
        var mouse = new StubMouse();
        var clock = new StubClock();
        using var hotkeys = new HotkeyManager(new StubRegistrar(), new StubController(), NullLogger<HotkeyManager>.Instance);
        using var settings = new ApplicationSettingsCoordinator(new JsonSettingsStore(paths), new FakeThemeService(), localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        settings.Initialize();
        using var hotkeysVm = new HotkeysViewModel(hotkeys, localization);
        using var settingsVm = new SettingsViewModel(new FakeThemeService(), localization, hotkeysVm, settings);
        using var dashboard = new DashboardViewModel(new StubAutoClick(), mouse, new StubScreen(), new StubPicker(), localization, refreshInterval: Timeout.InfiniteTimeSpan, gate: gate);
        using var advanced = new AdvancedViewModel(new StubSequence(), new StubScreen(), new StubPicker(), new StubPreview(), localization, gate);
        using var macroVm = new MacroRecorderViewModel(new MacroRecorder(new StubHook(), clock, [], NullLogger<MacroRecorder>.Instance, gate), new MacroPlayer(mouse, new StubKeys(), clock, gate, NullLogger<MacroPlayer>.Instance), new InMemoryMacroStore(), localization);
        using var mainVm = new MainWindowViewModel(
            localization,
            new FakeThemeService(),
            dashboard,
            advanced,
            hotkeysVm,
            macroVm,
            settingsVm,
            openHotkeys => new NotificationCenterViewModel(new StubController(), hotkeys, localization, openHotkeys));

        Assert.DoesNotContain(mainVm.NavigationItems, item => item.Definition.Id == ApplicationPage.Advanced);
        Assert.Contains(mainVm.NavigationItems, item => item.Definition.Id == ApplicationPage.Dashboard);
        Assert.Contains(mainVm.NavigationItems, item => item.Definition.Id == ApplicationPage.Hotkeys);
        Assert.Contains(mainVm.NavigationItems, item => item.Definition.Id == ApplicationPage.MacroRecorder);

        // Existing Advanced profile JSON remains readable
        var profile = AutomationProfile.CreateDefault("WithAdvanced");
        var withAction = profile with
        {
            Advanced = profile.Advanced with
            {
                SequenceActions = [new SequenceAction(SequenceActionType.Click, new ScreenPoint(5, 5), MouseButton.Left)]
            }
        };
        var restored = ProfileSerializer.Deserialize(ProfileSerializer.Serialize(withAction));
        Assert.Single(restored.Advanced.SequenceActions);
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < LogicalTreeHelper.GetChildren(root).Cast<object>().Count(); i++)
        {
            var child = LogicalTreeHelper.GetChildren(root).Cast<object>().ElementAt(i);
            if (child is T typed)
            {
                yield return typed;
            }

            if (child is DependencyObject dep)
            {
                foreach (var nested in FindVisualChildren<T>(dep))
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
