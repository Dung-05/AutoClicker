using AutoClicker.Core.Enums;

namespace AutoClicker.Application.Localization;

public interface ILocalizationService
{
    AppLanguage CurrentLanguage { get; }

    event EventHandler? LanguageChanged;

    string GetString(string key);

    void SetLanguage(AppLanguage language);
}
