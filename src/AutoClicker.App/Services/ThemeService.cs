using AutoClicker.Core.Enums;
using System.Windows;

namespace AutoClicker.App.Services;

public sealed class ThemeService : IThemeService
{
    private static readonly IReadOnlyDictionary<AppTheme, string> ThemePaths =
        new Dictionary<AppTheme, string>
        {
            [AppTheme.Light] = "Themes/Light.xaml",
            [AppTheme.Dark] = "Themes/Dark.xaml"
        };

    public AppTheme CurrentTheme { get; private set; } = AppTheme.Light;

    public event EventHandler? ThemeChanged;

    public void SetTheme(AppTheme theme)
    {
        if (!ThemePaths.TryGetValue(theme, out var themePath))
        {
            throw new ArgumentOutOfRangeException(nameof(theme), theme, "Unsupported application theme.");
        }

        if (CurrentTheme == theme)
        {
            return;
        }

        var application = System.Windows.Application.Current
            ?? throw new InvalidOperationException("The WPF application is not available.");

        var dictionaries = application.Resources.MergedDictionaries;
        for (var index = dictionaries.Count - 1; index >= 0; index--)
        {
            var source = dictionaries[index].Source?.OriginalString;
            if (source is not null && source.Contains("Themes/", StringComparison.OrdinalIgnoreCase))
            {
                dictionaries.RemoveAt(index);
            }
        }

        dictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"/AutoClicker.App;component/{themePath}", UriKind.Relative)
        });

        CurrentTheme = theme;
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }
}
