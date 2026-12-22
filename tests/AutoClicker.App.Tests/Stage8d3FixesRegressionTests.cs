using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using AutoClicker.App.Services;
using AutoClicker.App.ViewModels;
using AutoClicker.App.Views;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Application.Localization;
using AutoClicker.Application.Storage;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Enums;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.App.Tests;

[Collection("WpfApplication")]
public sealed class Stage8d3FixesRegressionTests : IDisposable
{
    private readonly string _tempDir;

    public Stage8d3FixesRegressionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerStage8d3Tests", Guid.NewGuid().ToString("N"));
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
        public bool IsPortable => true;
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

    private sealed class StubMouse : IMouseInput
    {
        public ScreenPoint GetCursorPosition() => new(0, 0);
        public void MoveTo(ScreenPoint position) { }
        public void ButtonDown(MouseButton button) { }
        public void ButtonUp(MouseButton button) { }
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

    [Fact]
    public void SettingsView_RendersSingleFloatingOverlaySection_AndPreservesAllControls()
    {
        RunOnSta(() =>
        {
            var localization = new LocalizationService();
            var theme = new FakeThemeService();
            using var hotkeys = new HotkeyManager(new StubRegistrar(), new StubController(), NullLogger<HotkeyManager>.Instance);
            using var settingsCoord = new ApplicationSettingsCoordinator(
                new JsonSettingsStore(new TestPathProvider(_tempDir)),
                theme,
                localization,
                hotkeys,
                NullLogger<ApplicationSettingsCoordinator>.Instance);
            settingsCoord.Initialize();

            using var hotkeysVm = new HotkeysViewModel(hotkeys, localization);
            using var settingsVm = new SettingsViewModel(theme, localization, hotkeysVm, settingsCoord);

            var view = new SettingsView { DataContext = settingsVm };
            view.Measure(new Size(900, 1200));
            view.Arrange(new Rect(0, 0, 900, 1200));
            view.UpdateLayout();

            var descendants = FindLogicalDescendants(view).OfType<FrameworkElement>().ToList();
            var overlayHeader = localization.GetString("Settings.Section.Overlay");
            var headerBlocks = descendants.OfType<TextBlock>().Where(tb => tb.Text == overlayHeader).ToList();
            Assert.Single(headerBlocks);

            foreach (var automationId in new[]
                     {
                         "SettingsThemeComboBox",
                         "SettingsLanguageComboBox",
                         "SettingsOverlayEnabledCheckBox",
                         "SettingsOverlayStartHiddenCheckBox",
                         "SettingsOverlayAlwaysOnTopCheckBox",
                         "SettingsOverlayMiniModeCheckBox",
                         "SettingsOverlayRememberPositionCheckBox",
                         "SettingsOverlayOpacitySlider",
                         "SettingsResetButton"
                     })
            {
                Assert.Single(descendants, e => AutomationProperties.GetAutomationId(e) == automationId);
            }

            settingsCoord.FlushAsync().GetAwaiter().GetResult();
        });
    }

    [Fact]
    public void DashboardViewModel_InvalidInterval_DisplaysProperEmDash_InEnglishAndVietnamese()
    {
        var localization = new LocalizationService();
        using var vm = new DashboardViewModel(
            new StubAutoClick(),
            new StubMouse(),
            new StubScreen(),
            new StubPicker(),
            localization,
            refreshInterval: Timeout.InfiniteTimeSpan,
            gate: new AutomationSessionGate());

        vm.Hours = "0";
        vm.Minutes = "0";
        vm.Seconds = "0";
        vm.Milliseconds = "0";

        localization.SetLanguage(AppLanguage.English);
        Assert.Equal("Effective interval: \u2014", vm.EffectiveIntervalText);
        Assert.DoesNotContain("â€", vm.EffectiveIntervalText);

        localization.SetLanguage(AppLanguage.Vietnamese);
        Assert.Equal("Khoảng thời gian thực tế: \u2014", vm.EffectiveIntervalText);
        Assert.DoesNotContain("â€", vm.EffectiveIntervalText);
    }

    [Fact]
    public void HotkeysStartStopHint_UsesAutoClickTerminology_InEnglishAndVietnamese()
    {
        var localization = new LocalizationService();

        localization.SetLanguage(AppLanguage.English);
        var en = localization.GetString("Hotkeys.Hint.StartStop");
        Assert.Contains("Auto Click", en);
        Assert.DoesNotContain("Dashboard", en, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Advanced", en, StringComparison.OrdinalIgnoreCase);

        localization.SetLanguage(AppLanguage.Vietnamese);
        var vi = localization.GetString("Hotkeys.Hint.StartStop");
        Assert.Contains("Auto Click", vi);
        Assert.DoesNotContain("Bảng điều khiển", vi, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Tổng quan", vi, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Nâng cao", vi, StringComparison.OrdinalIgnoreCase);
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
