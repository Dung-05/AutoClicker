using AutoClicker.Application.Storage;
using AutoClicker.Core.Settings;
using AutoClicker.Infrastructure.DependencyInjection;
using AutoClicker.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace AutoClicker.Infrastructure.Tests.DependencyInjection;

public sealed class InfrastructureServiceCollectionExtensionsTests
{
    [Fact]
    public void AddInfrastructure_RegistersSystemTimeProvider()
    {
        var services = new ServiceCollection();
        services.AddInfrastructure();

        using var provider = services.BuildServiceProvider();

        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
    }

    [Fact]
    public void AddInfrastructure_PreservesAnExistingTimeProvider()
    {
        var customProvider = new ManualTimeProvider();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(customProvider);
        services.AddInfrastructure();

        using var provider = services.BuildServiceProvider();

        Assert.Same(customProvider, provider.GetRequiredService<TimeProvider>());
    }

    [Fact]
    public void AddInfrastructure_RegistersJsonSettingsStore()
    {
        var services = new ServiceCollection();
        services.AddInfrastructure();

        using var provider = services.BuildServiceProvider();

        Assert.IsType<JsonSettingsStore>(provider.GetRequiredService<ISettingsStore>());
    }

    [Fact]
    public void AddInfrastructure_PreservesAnExistingSettingsStore()
    {
        var customStore = new StubSettingsStore();
        var services = new ServiceCollection();
        services.AddSingleton<ISettingsStore>(customStore);
        services.AddInfrastructure();

        using var provider = services.BuildServiceProvider();

        Assert.Same(customStore, provider.GetRequiredService<ISettingsStore>());
    }

    [Fact]
    public void AddInfrastructure_RegistersJsonProfileStore()
    {
        var services = new ServiceCollection();
        services.AddInfrastructure();

        using var provider = services.BuildServiceProvider();

        Assert.IsType<JsonProfileStore>(provider.GetRequiredService<IProfileStore>());
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
    }

    private sealed class StubSettingsStore : ISettingsStore
    {
        public string SettingsPath => "settings.json";

        public ApplicationSettings Load() => ApplicationSettings.CreateDefault();

        public void Save(ApplicationSettings settings)
        {
        }
    }
}
