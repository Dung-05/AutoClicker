using AutoClicker.Application.Localization;
using AutoClicker.Core.Navigation;
using System.Globalization;

namespace AutoClicker.App.ViewModels;

public sealed class PageContentViewModel : ObservableObject
{
    private readonly ILocalizationService _localization;

    public PageContentViewModel(PageDefinition definition, ILocalizationService localization)
    {
        Definition = definition;
        _localization = localization;
    }

    public PageDefinition Definition { get; }

    public string Title => _localization.GetString(Definition.TitleResourceKey);

    public string Description => _localization.GetString(Definition.DescriptionResourceKey);

    public string FoundationTitle => _localization.GetString("Page.Foundation.Title");

    public string FoundationDescription => _localization.GetString("Page.Foundation.Description");

    public string PlannedPhase => string.Format(
        _localization.CurrentLanguage == AutoClicker.Core.Enums.AppLanguage.Vietnamese
            ? CultureInfo.GetCultureInfo("vi-VN")
            : CultureInfo.GetCultureInfo("en-US"),
        _localization.GetString("Page.Phase"),
        Definition.PlannedPhase);

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(FoundationTitle));
        OnPropertyChanged(nameof(FoundationDescription));
        OnPropertyChanged(nameof(PlannedPhase));
    }
}
