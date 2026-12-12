using AutoClicker.Application.Automation;
using AutoClicker.Application.Localization;
using AutoClicker.Application.Macros;
using Microsoft.Extensions.DependencyInjection;

namespace AutoClicker.Application.DependencyInjection;

public static class ApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<IAutomationSessionGate, AutomationSessionGate>();
        services.AddSingleton<IAutoClickEngine, AutoClickEngine>();
        services.AddSingleton<ISequenceEngine, SequenceEngine>();
        services.AddSingleton<IAutomationController, AutomationController>();
        services.AddSingleton<IMacroPlayer, MacroPlayer>();
        services.AddSingleton<IMacroRecorder, MacroRecorder>();
        services.AddSingleton<IMacroTransferService, MacroTransferService>();
        services.AddSingleton<IMacroStore, InMemoryMacroStore>();
        return services;
    }
}
