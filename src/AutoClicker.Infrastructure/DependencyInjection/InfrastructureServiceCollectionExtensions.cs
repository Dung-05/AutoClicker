using AutoClicker.Application.Automation;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Application.Macros;
using AutoClicker.Application.Storage;
using AutoClicker.Infrastructure.Hotkeys;
using AutoClicker.Infrastructure.Storage;
using AutoClicker.Infrastructure.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AutoClicker.Infrastructure.DependencyInjection;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IScreenInfo, Win32ScreenInfo>();
        services.TryAddSingleton<Win32MouseInput>();
        services.TryAddSingleton<IMouseInput>(provider => provider.GetRequiredService<Win32MouseInput>());
        services.AddSingleton<IHeldInputReleaser>(provider => provider.GetRequiredService<Win32MouseInput>());
        services.TryAddSingleton<Win32KeyboardInput>();
        services.TryAddSingleton<IKeyboardInput>(provider => provider.GetRequiredService<Win32KeyboardInput>());
        services.AddSingleton<IHeldInputReleaser>(provider => provider.GetRequiredService<Win32KeyboardInput>());
        services.TryAddSingleton<IInputHook, Win32InputHook>();
        services.AddSingleton<IRecordingFilter, OwnWindowRecordingFilter>();
        services.TryAddSingleton<IHotkeyRegistrar, Win32HotkeyRegistrar>();
        services.TryAddSingleton<IAutomationClock, SystemAutomationClock>();
        services.TryAddSingleton<IStoragePathProvider, StoragePathResolver>();
        services.TryAddSingleton<ISettingsStore, JsonSettingsStore>();
        services.TryAddSingleton<IProfileStore, JsonProfileStore>();
        services.AddSingleton<IMacroStore, SqliteMacroStore>();
        return services;
    }
}
