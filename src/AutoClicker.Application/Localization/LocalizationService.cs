using System.Globalization;
using System.Resources;
using AutoClicker.Core.Enums;

namespace AutoClicker.Application.Localization;

public sealed class LocalizationService : ILocalizationService
{
    private static readonly ResourceManager Resources = new(
        "AutoClicker.Application.Localization.Strings",
        typeof(LocalizationService).Assembly);

    private CultureInfo _culture = CultureInfo.GetCultureInfo("en-US");

    public AppLanguage CurrentLanguage { get; private set; } = AppLanguage.English;

    public event EventHandler? LanguageChanged;

    public string GetString(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        return Resources.GetString(key, _culture)
            ?? throw new KeyNotFoundException($"The localization resource '{key}' was not found for '{_culture.Name}'.");
    }

    public void SetLanguage(AppLanguage language)
    {
        var culture = language switch
        {
            AppLanguage.English => CultureInfo.GetCultureInfo("en-US"),
            AppLanguage.Vietnamese => CultureInfo.GetCultureInfo("vi-VN"),
            _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Unsupported application language.")
        };

        if (CurrentLanguage == language)
        {
            return;
        }

        CurrentLanguage = language;
        _culture = culture;
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }
}
