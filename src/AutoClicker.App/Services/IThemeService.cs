using AutoClicker.Core.Enums;

namespace AutoClicker.App.Services;

public interface IThemeService
{
    AppTheme CurrentTheme { get; }

    event EventHandler? ThemeChanged;

    void SetTheme(AppTheme theme);
}
