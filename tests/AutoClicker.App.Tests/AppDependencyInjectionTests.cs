using System.IO;
using System.Windows;
using System.Windows.Threading;
using AutoClicker.App.Services;
using AutoClicker.App.ViewModels;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Application.Storage;
using AutoClicker.Core.Hotkeys;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AutoClicker.App.Tests;

[Collection("WpfApplication")]
public sealed class AppDependencyInjectionTests : IDisposable
{
    private readonly string _tempDir;

    public AppDependencyInjectionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerDiTests", Guid.NewGuid().ToString("N"));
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

    private sealed class StubRegistrar : IHotkeyRegistrar
    {
#pragma warning disable CS0067
        public event EventHandler<int>? HotkeyPressed;
#pragma warning restore CS0067
        public HotkeyRegistrationResult Register(int id, HotkeyBinding binding) => HotkeyRegistrationResult.Ok;
        public bool Unregister(int id) => true;
        public void Dispose() { }
    }

    [Fact]
    public async Task AppConfigureServices_ResolvesCriticalSingletons_WithoutCircularDependency()
    {
        await RunOnStaAsync(async () =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            var services = new ServiceCollection();
            services.AddLogging();
            App.ConfigureServices(services, dispatcher, () => { });
            services.Replace(ServiceDescriptor.Singleton<IStoragePathProvider>(new TestPathProvider(_tempDir)));
            services.Replace(ServiceDescriptor.Singleton<IHotkeyRegistrar, StubRegistrar>());

            await using var provider = services.BuildServiceProvider();

            var settingsCoordinator = provider.GetRequiredService<ApplicationSettingsCoordinator>();
            var hotkeys = provider.GetRequiredService<IHotkeyManager>();
            var controller = provider.GetRequiredService<IAutomationController>();
            var dashboard = provider.GetRequiredService<DashboardViewModel>();
            var dashboardStarter = provider.GetRequiredService<IDashboardStarter>();
            var macroVm = provider.GetRequiredService<MacroRecorderViewModel>();
            var overlayVm = provider.GetRequiredService<OverlayViewModel>();
            var profiles = provider.GetRequiredService<ProfileCoordinator>();
            var mainWindow = provider.GetRequiredService<MainWindow>();
            var overlayCoordinator = provider.GetRequiredService<OverlayCoordinator>();
            var trayService = provider.GetRequiredService<SystemTrayService>();

            Assert.IsType<HotkeyManager>(hotkeys);
            Assert.IsType<AutomationController>(controller);
            Assert.Same(dashboard, dashboardStarter);
            Assert.Same(hotkeys, provider.GetRequiredService<IHotkeyManager>());
            Assert.Same(dashboard, provider.GetRequiredService<DashboardViewModel>());
            Assert.NotNull(macroVm);
            Assert.NotNull(overlayVm);
            Assert.NotNull(mainWindow);
            Assert.NotNull(overlayCoordinator);
            Assert.NotNull(trayService);

            settingsCoordinator.Initialize();
            dashboard.AttachHotkeys(hotkeys);
            profiles.Initialize();

            Assert.True(dashboard.HasStartHotkey);
            Assert.Equal(HotkeyDefaults.For(HotkeyAction.StartStop)!.Value.ToString(), dashboard.StartHotkeyText);

            var updated = new HotkeyBinding(HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x77);
            hotkeys.Assign(HotkeyAction.StartStop, updated);
            Assert.Equal(updated.ToString(), dashboard.StartHotkeyText);

            hotkeys.SetEnabled(HotkeyAction.StartStop, false);
            Assert.False(dashboard.HasStartHotkey);
            Assert.Equal(string.Empty, dashboard.StartHotkeyText);

            await settingsCoordinator.FlushAsync();
            await profiles.FlushAsync();
            await dispatcher.InvokeAsync(() =>
            {
                mainWindow.CloseForShutdown();
                overlayCoordinator.CloseForShutdown();
            });
        });
    }

    private static Task RunOnStaAsync(Func<Task> action)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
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

                var frame = new DispatcherFrame();
                _ = ExecuteAsync();
                Dispatcher.PushFrame(frame);

                async Task ExecuteAsync()
                {
                    try
                    {
                        await action();
                        tcs.SetResult();
                    }
                    catch (Exception ex)
                    {
                        tcs.SetException(ex);
                    }
                    finally
                    {
                        frame.Continue = false;
                    }
                }
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }
}
