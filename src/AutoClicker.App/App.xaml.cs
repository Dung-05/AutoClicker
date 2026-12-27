using System.Diagnostics;
using AutoClicker.App.Services;
using AutoClicker.App.ViewModels;
using AutoClicker.Application.Automation;
using AutoClicker.Application.DependencyInjection;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Application.Localization;
using AutoClicker.Application.Macros;
using AutoClicker.Application.Storage;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Infrastructure.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Windows;
using System.Windows.Threading;
using System.Threading;

namespace AutoClicker.App;

public partial class App : System.Windows.Application
{
    private IHost? _host;
    private ILogger<App>? _logger;
    private bool _handlingDispatcherException;
    private int _exitRequested;
    private int _cleanupExecuted;

    public App()
    {
        DispatcherUnhandledException += HandleDispatcherException;
        AppDomain.CurrentDomain.UnhandledException += HandleDomainException;
        TaskScheduler.UnobservedTaskException += HandleUnobservedTaskException;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        try
        {
            _host = Host.CreateDefaultBuilder()
                .ConfigureLogging(logging =>
                {
                    logging.ClearProviders();
                    logging.AddDebug();
                    logging.SetMinimumLevel(LogLevel.Information);
                })
                .ConfigureServices((_, services) => ConfigureServices(services, Dispatcher, RequestExit))
                .Build();

            _host.Start();
            _logger = _host.Services.GetRequiredService<ILogger<App>>();
            (_host.Services.GetRequiredService<IThemeService>() as ThemeService)?.Initialize();
            _host.Services.GetRequiredService<ApplicationSettingsCoordinator>().Initialize();
            _host.Services.GetRequiredService<DashboardViewModel>().AttachHotkeys(_host.Services.GetRequiredService<IHotkeyManager>());
            _host.Services.GetRequiredService<ProfileCoordinator>().Initialize();

            var window = _host.Services.GetRequiredService<MainWindow>();
            MainWindow = window;
            window.Show();
            _host.Services.GetRequiredService<OverlayCoordinator>().Initialize();
            _host.Services.GetRequiredService<SystemTrayService>().Initialize();
        }
        catch (Exception exception)
        {
            _logger?.LogCritical(exception, "The application could not start.");
            MessageBox.Show(
                $"AutoClicker could not start.{Environment.NewLine}{exception.Message}",
                "AutoClicker",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            PerformShutdownCleanup();
            Shutdown(-1);
        }
    }

    internal static void ConfigureServices(IServiceCollection services, Dispatcher dispatcher, Action requestExit)
    {
        services.AddApplication();
        services.AddInfrastructure();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<ApplicationSettingsCoordinator>();
        services.AddSingleton(provider => new ProfileCoordinator(
            provider.GetRequiredService<IProfileStore>(),
            provider.GetRequiredService<IAutomationSessionGate>(),
            provider.GetServices<IHeldInputReleaser>(),
            provider.GetRequiredService<DashboardViewModel>(),
            provider.GetRequiredService<AdvancedViewModel>(),
            provider.GetRequiredService<ApplicationSettingsCoordinator>(),
            provider.GetRequiredService<ILogger<ProfileCoordinator>>(),
            provider.GetService<TimeProvider>(),
            new DispatcherSynchronizationContext(dispatcher)));
        services.AddSingleton<IPositionPicker, ScreenPositionPicker>();
        services.AddSingleton<IPositionPreview, ScreenPositionPreview>();
        services.AddSingleton<IMacroDialogService, MacroDialogService>();
        services.AddSingleton(provider => new DashboardViewModel(
            provider.GetRequiredService<IAutoClickEngine>(),
            provider.GetRequiredService<IMouseInput>(),
            provider.GetRequiredService<IScreenInfo>(),
            provider.GetRequiredService<IPositionPicker>(),
            provider.GetRequiredService<ILocalizationService>(),
            new DispatcherSynchronizationContext(dispatcher),
            gate: provider.GetRequiredService<IAutomationSessionGate>()));
        services.AddSingleton(provider => new AdvancedViewModel(
            provider.GetRequiredService<ISequenceEngine>(),
            provider.GetRequiredService<IScreenInfo>(),
            provider.GetRequiredService<IPositionPicker>(),
            provider.GetRequiredService<IPositionPreview>(),
            provider.GetRequiredService<ILocalizationService>(),
            provider.GetRequiredService<IAutomationSessionGate>(),
            new DispatcherSynchronizationContext(dispatcher)));
        services.AddSingleton<IDashboardStarter>(provider => provider.GetRequiredService<DashboardViewModel>());
        services.AddSingleton<IHotkeyManager>(provider => new HotkeyManager(
            provider.GetRequiredService<IHotkeyRegistrar>(),
            provider.GetRequiredService<IAutomationController>(),
            provider.GetRequiredService<ILogger<HotkeyManager>>(),
            new DispatcherSynchronizationContext(dispatcher),
            action => HandleExtendedHotkey(provider, action)));
        services.AddSingleton(provider => new HotkeysViewModel(
            provider.GetRequiredService<IHotkeyManager>(),
            provider.GetRequiredService<ILocalizationService>(),
            new DispatcherSynchronizationContext(dispatcher)));
        services.AddSingleton(provider => new SettingsViewModel(
            provider.GetRequiredService<IThemeService>(),
            provider.GetRequiredService<ILocalizationService>(),
            provider.GetRequiredService<HotkeysViewModel>(),
            provider.GetRequiredService<ApplicationSettingsCoordinator>(),
            new DispatcherSynchronizationContext(dispatcher)));
        services.AddSingleton(provider => new ProfilesViewModel(
            provider.GetRequiredService<ProfileCoordinator>(),
            provider.GetRequiredService<ILocalizationService>(),
            new DispatcherSynchronizationContext(dispatcher)));
        services.AddSingleton<IRecordingFilter>(provider => new HotkeyRecordingFilter(() => provider.GetRequiredService<IHotkeyManager>()));
        services.AddSingleton(provider =>
        {
            var vm = new MacroRecorderViewModel(
                provider.GetRequiredService<IMacroRecorder>(),
                provider.GetRequiredService<IMacroPlayer>(),
                provider.GetRequiredService<IMacroStore>(),
                provider.GetRequiredService<ILocalizationService>(),
                new DispatcherSynchronizationContext(dispatcher),
                provider.GetRequiredService<IMacroTransferService>(),
                provider.GetRequiredService<IPositionPicker>(),
                provider.GetRequiredService<IMacroDialogService>());
            vm.AttachHotkeys(provider.GetRequiredService<IHotkeyManager>());
            return vm;
        });
        services.AddSingleton(provider => new MainWindowViewModel(
            provider.GetRequiredService<ILocalizationService>(),
            provider.GetRequiredService<IThemeService>(),
            provider.GetRequiredService<DashboardViewModel>(),
            provider.GetRequiredService<AdvancedViewModel>(),
            provider.GetRequiredService<HotkeysViewModel>(),
            provider.GetRequiredService<MacroRecorderViewModel>(),
            provider.GetRequiredService<SettingsViewModel>(),
            openHotkeys => new NotificationCenterViewModel(
                provider.GetRequiredService<IAutomationController>(),
                provider.GetRequiredService<IHotkeyManager>(),
                provider.GetRequiredService<ILocalizationService>(),
                openHotkeys,
                new DispatcherSynchronizationContext(dispatcher),
                System.Media.SystemSounds.Exclamation.Play),
            provider.GetRequiredService<ProfilesViewModel>(),
            provider.GetRequiredService<ProfileCoordinator>(),
            new DispatcherSynchronizationContext(dispatcher)));
        services.AddSingleton(provider => new OverlayViewModel(
            provider.GetRequiredService<ILocalizationService>(),
            provider.GetRequiredService<ApplicationSettingsCoordinator>(),
            provider.GetRequiredService<DashboardViewModel>(),
            provider.GetRequiredService<MacroRecorderViewModel>(),
            provider.GetRequiredService<IAutomationController>(),
            provider.GetRequiredService<IAutomationSessionGate>(),
            provider.GetRequiredService<ProfileCoordinator>(),
            provider.GetRequiredService<ISequenceEngine>(),
            new DispatcherSynchronizationContext(dispatcher),
            provider.GetRequiredService<IHotkeyManager>()));
        services.AddSingleton<OverlayCoordinator>();
        services.AddSingleton<MainWindow>();
        services.AddSingleton(provider => new SystemTrayService(
            provider.GetRequiredService<ILocalizationService>(),
            provider.GetRequiredService<DashboardViewModel>(),
            provider.GetRequiredService<MacroRecorderViewModel>(),
            provider.GetRequiredService<OverlayViewModel>(),
            provider.GetRequiredService<OverlayCoordinator>(),
            provider.GetRequiredService<IAutomationController>(),
            provider.GetRequiredService<IAutomationSessionGate>(),
            showMainWindow: () => provider.GetRequiredService<MainWindow>().RestoreFromTray(),
            openSettings: () =>
            {
                provider.GetRequiredService<MainWindow>().RestoreFromTray();
                provider.GetRequiredService<MainWindowViewModel>().ShowSettings();
            },
            requestExit: requestExit));
    }

    public void RequestExit()
    {
        if (Interlocked.Exchange(ref _exitRequested, 1) != 0)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(RequestExitOnDispatcher);
            return;
        }

        RequestExitOnDispatcher();
    }

    private void RequestExitOnDispatcher()
    {
        PerformShutdownCleanup();
        if (MainWindow is MainWindow mainWindow)
        {
            mainWindow.CloseForShutdown();
        }

        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            PerformShutdownCleanup();
        }
        finally
        {
            base.OnExit(e);
        }
    }

    internal void PerformShutdownCleanup()
    {
        if (Interlocked.Exchange(ref _cleanupExecuted, 1) != 0)
        {
            return;
        }

        ExecuteShutdownCleanup(_host?.Services, _host, _logger);
    }

    internal static void ExecuteShutdownCleanup(
        IServiceProvider? services,
        IHost? host,
        ILogger? logger,
        TimeSpan? emergencyStopTimeout = null)
    {
        var stopTimeout = emergencyStopTimeout ?? TimeSpan.FromSeconds(4);
        IDisposable? shutdownBlock = null;
        try
        {
            if (services is not null)
            {
                shutdownBlock = services.GetService<IAutomationSessionGate>()?.BlockNewSessions();

                var emergencyStopCompleted = false;
                try
                {
                    var controller = services.GetService<IAutomationController>();
                    if (controller is null || controller.EmergencyStopAsync().Wait(stopTimeout))
                    {
                        emergencyStopCompleted = true;
                    }
                    else
                    {
                        logger?.LogWarning("Timed out waiting for emergency stop during shutdown; running held-input release backstop.");
                    }
                }
                catch (Exception ex)
                {
                    logger?.LogError(ex, "Emergency stop failed during shutdown.");
                }

                if (!emergencyStopCompleted)
                {
                    ReleaseHeldInputsBackstop(services, logger);
                }

                var coordinator = services.GetService<ApplicationSettingsCoordinator>();
                try
                {
                    if (coordinator is not null && !coordinator.FlushAsync().Wait(TimeSpan.FromSeconds(4)))
                    {
                        logger?.LogWarning("Timed out flushing application settings during shutdown.");
                    }
                }
                catch (Exception ex)
                {
                    logger?.LogError(ex, "Failed to flush application settings during shutdown.");
                }
                finally
                {
                    coordinator?.Dispose();
                }

                var profiles = services.GetService<ProfileCoordinator>();
                try
                {
                    if (profiles is not null && !profiles.FlushAsync().Wait(TimeSpan.FromSeconds(4)))
                    {
                        logger?.LogWarning("Timed out flushing active profile during shutdown.");
                    }
                }
                catch (Exception ex)
                {
                    logger?.LogError(ex, "Failed to flush active profile during shutdown.");
                }
                finally
                {
                    profiles?.Dispose();
                }

                try
                {
                    services.GetService<OverlayCoordinator>()?.CloseForShutdown();
                }
                catch (Exception ex)
                {
                    logger?.LogError(ex, "Failed to close Overlay during shutdown.");
                }

                try
                {
                    services.GetService<SystemTrayService>()?.Dispose();
                }
                catch (Exception ex)
                {
                    logger?.LogError(ex, "Failed to dispose SystemTrayService during shutdown.");
                }

                try
                {
                    (services.GetService<IHotkeyManager>() as IDisposable)?.Dispose();
                }
                catch (Exception ex)
                {
                    logger?.LogError(ex, "Failed to dispose HotkeyManager during shutdown.");
                }

                try
                {
                    (services.GetService<IThemeService>() as IDisposable)?.Dispose();
                }
                catch (Exception ex)
                {
                    logger?.LogError(ex, "Failed to dispose ThemeService during shutdown.");
                }
            }

            if (host is not null)
            {
                try
                {
                    host.StopAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    logger?.LogError(ex, "Failed to stop Generic Host during shutdown.");
                }
                finally
                {
                    host.Dispose();
                }
            }
        }
        finally
        {
            shutdownBlock?.Dispose();
        }
    }

    private static void ReleaseHeldInputsBackstop(IServiceProvider services, ILogger? logger)
    {
        foreach (var releaser in services.GetServices<IHeldInputReleaser>())
        {
            try
            {
                var released = releaser.ReleaseAll();
                if (released > 0)
                {
                    logger?.LogWarning(
                        "Shutdown backstop force-released {Count} held input(s) via {Releaser}.",
                        released,
                        releaser.GetType().Name);
                }
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "Shutdown held-input release backstop failed for {Releaser}.", releaser.GetType().Name);
            }
        }
    }

    private void HandleDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger?.LogError(e.Exception, "An unhandled UI exception occurred.");
        e.Handled = true;

        if (_handlingDispatcherException)
        {
            return;
        }

        _handlingDispatcherException = true;
        try
        {
            MessageBox.Show(
                $"An unexpected error occurred. Details were written to the application log.{Environment.NewLine}{e.Exception.Message}",
                "AutoClicker",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _handlingDispatcherException = false;
        }
    }

    private void HandleDomainException(object? sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
        {
            _logger?.LogCritical(exception, "An unhandled application-domain exception occurred.");
            Debug.WriteLine(exception);
        }
    }

    private void HandleUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _logger?.LogError(e.Exception, "An unobserved task exception occurred.");
        e.SetObserved();
    }

    private static void HandleExtendedHotkey(IServiceProvider provider, HotkeyAction action)
    {
        var macroVm = provider.GetRequiredService<MacroRecorderViewModel>();
        switch (action)
        {
            case HotkeyAction.MacroPlaybackStartStop:
            {
                var player = provider.GetRequiredService<IMacroPlayer>();
                if (player.State is AutomationState.Running or AutomationState.Paused)
                {
                    if (macroVm.StopPlaybackCommand.CanExecute(null))
                    {
                        macroVm.StopPlaybackCommand.Execute(null);
                    }
                }
                else if (macroVm.PlayCommand.CanExecute(null))
                {
                    macroVm.PlayCommand.Execute(null);
                }
                break;
            }

            case HotkeyAction.MacroPlaybackPauseResume:
            {
                var player = provider.GetRequiredService<IMacroPlayer>();
                if (player.State == AutomationState.Running && macroVm.PausePlaybackCommand.CanExecute(null))
                {
                    macroVm.PausePlaybackCommand.Execute(null);
                }
                else if (player.State == AutomationState.Paused && macroVm.ResumePlaybackCommand.CanExecute(null))
                {
                    macroVm.ResumePlaybackCommand.Execute(null);
                }
                break;
            }

            case HotkeyAction.MacroRecordingToggle:
            {
                var recorder = provider.GetRequiredService<IMacroRecorder>();
                if (recorder.State != RecordingState.Idle)
                {
                    if (macroVm.StopRecordingCommand.CanExecute(null))
                    {
                        macroVm.StopRecordingCommand.Execute(null);
                    }
                }
                else
                {
                    var gate = provider.GetRequiredService<IAutomationSessionGate>();
                    if (!gate.IsBusy && macroVm.StartRecordingCommand.CanExecute(null))
                    {
                        macroVm.StartRecordingCommand.Execute(null);
                    }
                }
                break;
            }

            case HotkeyAction.OverlayShowHide:
                provider.GetRequiredService<OverlayCoordinator>().Toggle();
                break;
        }
    }
}
