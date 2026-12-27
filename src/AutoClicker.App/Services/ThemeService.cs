using System.ComponentModel;
using System.Windows;
using AutoClicker.Core.Enums;

namespace AutoClicker.App.Services;

public sealed class ThemeService : IThemeService, IDisposable
{
    private const string HighContrastThemePath = "Themes/HighContrast.xaml";

    private static readonly IReadOnlyDictionary<AppTheme, string> ThemePaths =
        new Dictionary<AppTheme, string>
        {
            [AppTheme.Light] = "Themes/Light.xaml",
            [AppTheme.Dark] = "Themes/Dark.xaml"
        };

    private readonly Func<bool> _isHighContrastProvider;
    private bool _isListening;
    private bool _disposed;

    public ThemeService()
        : this(() => SystemParameters.HighContrast)
    {
    }

    internal ThemeService(Func<bool> isHighContrastProvider)
    {
        _isHighContrastProvider = isHighContrastProvider ?? throw new ArgumentNullException(nameof(isHighContrastProvider));
        IsHighContrastActive = _isHighContrastProvider();
    }

    public AppTheme CurrentTheme { get; private set; } = AppTheme.Light;

    public bool IsHighContrastActive { get; private set; }

    public string ActiveThemePath => IsHighContrastActive
        ? HighContrastThemePath
        : ThemePaths[CurrentTheme];

    public event EventHandler? ThemeChanged;

    public event EventHandler? HighContrastChanged;

    public void Initialize()
    {
        if (_disposed)
        {
            return;
        }

        if (!_isListening)
        {
            SystemParameters.StaticPropertyChanged += OnSystemParametersPropertyChanged;
            _isListening = true;
        }

        IsHighContrastActive = _isHighContrastProvider();
        if (System.Windows.Application.Current is not null)
        {
            ApplyThemeDictionary(ActiveThemePath);
        }
    }

    public void SetTheme(AppTheme theme)
    {
        if (!ThemePaths.TryGetValue(theme, out _))
        {
            throw new ArgumentOutOfRangeException(nameof(theme), theme, "Unsupported application theme.");
        }

        var highContrastNow = _isHighContrastProvider();
        var highContrastChanged = highContrastNow != IsHighContrastActive;
        IsHighContrastActive = highContrastNow;

        if (CurrentTheme == theme && !highContrastChanged)
        {
            return;
        }

        var themeChanged = CurrentTheme != theme;
        CurrentTheme = theme;

        ApplyThemeDictionary(ActiveThemePath);

        if (themeChanged)
        {
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }

        if (highContrastChanged)
        {
            HighContrastChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal void RefreshHighContrastState()
    {
        if (_disposed)
        {
            return;
        }

        var highContrastNow = _isHighContrastProvider();
        if (highContrastNow == IsHighContrastActive)
        {
            return;
        }

        IsHighContrastActive = highContrastNow;

        if (System.Windows.Application.Current is not null)
        {
            ApplyThemeDictionary(ActiveThemePath);
        }

        HighContrastChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnSystemParametersPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!string.Equals(e.PropertyName, nameof(SystemParameters.HighContrast), StringComparison.Ordinal))
        {
            return;
        }

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(RefreshHighContrastState);
            return;
        }

        RefreshHighContrastState();
    }

    private static void ApplyThemeDictionary(string themePath)
    {
        var application = System.Windows.Application.Current
            ?? throw new InvalidOperationException("The WPF application is not available.");

        var dictionaries = application.Resources.MergedDictionaries;
        var insertIndex = dictionaries.Count;

        for (var index = dictionaries.Count - 1; index >= 0; index--)
        {
            var source = dictionaries[index].Source?.OriginalString;
            if (source is not null && source.Contains("Themes/", StringComparison.OrdinalIgnoreCase))
            {
                dictionaries.RemoveAt(index);
                insertIndex = index;
            }
        }

        var next = new ResourceDictionary
        {
            Source = new Uri($"/AutoClicker.App;component/{themePath}", UriKind.Relative)
        };

        if (insertIndex >= 0 && insertIndex <= dictionaries.Count)
        {
            dictionaries.Insert(insertIndex, next);
        }
        else
        {
            dictionaries.Insert(0, next);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_isListening)
        {
            SystemParameters.StaticPropertyChanged -= OnSystemParametersPropertyChanged;
            _isListening = false;
        }
    }
}
