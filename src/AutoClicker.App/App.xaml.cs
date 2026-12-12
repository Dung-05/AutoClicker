using System.Diagnostics;
using AutoClicker.App.Services;
using AutoClicker.App.ViewModels;
using AutoClicker.Application.Automation;
using AutoClicker.Application.DependencyInjection;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Application.Localization;
using AutoClicker.Application.Macros;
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

    public App()
    {
        DispatcherUnhandledException += HandleDispatcherException;
        AppDomain.CurrentDomain.UnhandledException += HandleDomainException;
        TaskScheduler.UnobservedTaskException += HandleUnobservedTaskException;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            _host = Host.CreateDefaultBuilder()
                .ConfigureLogging(logging =>
                {
                    logging.ClearProviders();
                    logging.AddDebug();
                    logging.SetMinimumLevel(LogLevel.Information);
                })
                .ConfigureServices((_, services) =>
                {
                    services.AddApplication();
                    services.AddInfrastructure();
                    services.AddSingleton<IThemeService, ThemeService>();
                    services.AddSingleton<ApplicationSettingsCoordinator>();
                    services.AddSingleton<ProfileCoordinator>();
                    services.AddSingleton<IPositionPicker, ScreenPositionPicker>();
                    services.AddSingleton<IPositionPreview, ScreenPositionPreview>();
                    services.AddSingleton<IMacroDialogService, MacroDialogService>();
                    services.AddSingleton(provider => new DashboardViewModel(
                        provider.GetRequiredService<IAutoClickEngine>(),
                        provider.GetRequiredService<IMouseInput>(),
                        provider.GetRequiredService<IScreenInfo>(),
                        provider.GetRequiredService<IPositionPicker>(),
                        provider.GetRequiredService<ILocalizationService>(),
                        new DispatcherSynchronizationContext(Dispatcher),
                        gate: provider.GetRequiredService<IAutomationSessionGate>()));
                    services.AddSingleton(provider => new AdvancedViewModel(
                        provider.GetRequiredService<ISequenceEngine>(),
                        provider.GetRequiredService<IScreenInfo>(),
                        provider.GetRequiredService<IPositionPicker>(),
                        provider.GetRequiredService<IPositionPreview>(),
                        provider.GetRequiredService<ILocalizationService>(),
                        provider.GetRequiredService<IAutomationSessionGate>(),
                        new DispatcherSynchronizationContext(Dispatcher)));
                    services.AddSingleton<IDashboardStarter>(provider => provider.GetRequiredService<DashboardViewModel>());
                    services.AddSingleton<IHotkeyManager>(provider => new HotkeyManager(
                        provider.GetRequiredService<IHotkeyRegistrar>(),
                        provider.GetRequiredService<IAutomationController>(),
                        provider.GetRequiredService<ILogger<HotkeyManager>>(),
                        new DispatcherSynchronizationContext(Dispatcher)));
                    services.AddSingleton(provider => new HotkeysViewModel(
                        provider.GetRequiredService<IHotkeyManager>(),
                        provider.GetRequiredService<ILocalizationService>(),
                        new DispatcherSynchronizationContext(Dispatcher)));
                    services.AddSingleton(provider => new SettingsViewModel(
                        provider.GetRequiredService<IThemeService>(),
                        provider.GetRequiredService<ILocalizationService>(),
                        provider.GetRequiredService<HotkeysViewModel>(),
                        provider.GetRequiredService<ApplicationSettingsCoordinator>(),
                        new DispatcherSynchronizationContext(Dispatcher)));
                    services.AddSingleton(provider => new ProfilesViewModel(
                        provider.GetRequiredService<ProfileCoordinator>(),
                        provider.GetRequiredService<ILocalizationService>(),
                        new DispatcherSynchronizationContext(Dispatcher)));
                    services.AddSingleton<IRecordingFilter>(provider => new HotkeyRecordingFilter(() => provider.GetRequiredService<IHotkeyManager>()));
                    services.AddSingleton(provider => new MacroRecorderViewModel(
                        provider.GetRequiredService<IMacroRecorder>(),
                        provider.GetRequiredService<IMacroPlayer>(),
                        provider.GetRequiredService<IMacroStore>(),
                        provider.GetRequiredService<ILocalizationService>(),
                        new DispatcherSynchronizationContext(Dispatcher),
                        provider.GetRequiredService<IMacroTransferService>(),
                        provider.GetRequiredService<IPositionPicker>(),
                        provider.GetRequiredService<IMacroDialogService>()));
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
                            new DispatcherSynchronizationContext(Dispatcher),
                            System.Media.SystemSounds.Exclamation.Play),
                        provider.GetRequiredService<ProfilesViewModel>(),
                        provider.GetRequiredService<ProfileCoordinator>(),
                        new DispatcherSynchronizationContext(Dispatcher)));
                    services.AddSingleton<MainWindow>();
                })
                .Build();

            _host.Start();
            _logger = _host.Services.GetRequiredService<ILogger<App>>();
            _host.Services.GetRequiredService<ApplicationSettingsCoordinator>().Initialize();
            _host.Services.GetRequiredService<ProfileCoordinator>().Initialize();

            var window = _host.Services.GetRequiredService<MainWindow>();
            MainWindow = window;
            window.Show();
        }
        catch (Exception exception)
        {
            _logger?.LogCritical(exception, "The application could not start.");
            MessageBox.Show(
                $"AutoClicker could not start.{Environment.NewLine}{exception.Message}",
                "AutoClicker",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            if (_host is not null)
            {
                // Release anything still held before the process goes away.
                _host.Services.GetRequiredService<IAutomationController>().EmergencyStopAsync().Wait(TimeSpan.FromSeconds(4));
                var coordinator = _host.Services.GetService<ApplicationSettingsCoordinator>();
                try
                {
                    if (coordinator is not null && !coordinator.FlushAsync().Wait(TimeSpan.FromSeconds(4)))
                    {
                        _logger?.LogWarning("Timed out flushing application settings during shutdown.");
                    }
                }
                catch (Exception ex)
                {
                    _logger?.LogError(ex, "Failed to flush application settings during shutdown.");
                }
                finally
                {
                    coordinator?.Dispose();
                }

                var profiles = _host.Services.GetService<ProfileCoordinator>();
                try
                {
                    if (profiles is not null && !profiles.FlushAsync().Wait(TimeSpan.FromSeconds(4)))
                    {
                        _logger?.LogWarning("Timed out flushing active profile during shutdown.");
                    }
                }
                catch (Exception ex)
                {
                    _logger?.LogError(ex, "Failed to flush active profile during shutdown.");
                }
                finally
                {
                    profiles?.Dispose();
                }

                (_host.Services.GetService<IHotkeyManager>() as IDisposable)?.Dispose();
            }

            _host?.StopAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        }
        catch (Exception exception)
        {
            _logger?.LogError(exception, "An error occurred while stopping application services.");
        }
        finally
        {
            _host?.Dispose();
            base.OnExit(e);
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
}
