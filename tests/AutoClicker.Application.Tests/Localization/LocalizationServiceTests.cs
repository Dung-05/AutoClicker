using AutoClicker.Application.Localization;
using AutoClicker.Core.Enums;

namespace AutoClicker.Application.Tests.Localization;

public sealed class LocalizationServiceTests
{
    [Fact]
    public void SetLanguage_ChangesLocalizedStringsAndRaisesEvent()
    {
        var service = new LocalizationService();
        var changeCount = 0;
        service.LanguageChanged += (_, _) => changeCount++;

        var englishTitle = service.GetString("Nav.Hotkeys");
        service.SetLanguage(AppLanguage.Vietnamese);

        Assert.Equal("Hotkeys", englishTitle);
        Assert.Equal("Phím tắt", service.GetString("Nav.Hotkeys"));
        Assert.Equal("Auto Click", service.GetString("Nav.Dashboard"));
        Assert.Equal(AppLanguage.Vietnamese, service.CurrentLanguage);
        Assert.Equal(1, changeCount);
    }

    [Fact]
    public void SetLanguage_ToCurrentLanguage_DoesNotRaiseChangeEvent()
    {
        var service = new LocalizationService();
        var changeCount = 0;
        service.LanguageChanged += (_, _) => changeCount++;

        service.SetLanguage(AppLanguage.English);

        Assert.Equal(0, changeCount);
    }

    [Fact]
    public void GetString_UnknownKey_Throws()
    {
        var service = new LocalizationService();

        Assert.Throws<KeyNotFoundException>(() => service.GetString("Missing.Resource"));
    }

    [Fact]
    public void SetLanguage_UnsupportedValue_Throws()
    {
        var service = new LocalizationService();

        Assert.Throws<ArgumentOutOfRangeException>(() => service.SetLanguage((AppLanguage)int.MaxValue));
    }
}
