using System.Collections.ObjectModel;
using System.Windows.Input;
using AutoClicker.App.Services;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Enums;
using AutoClicker.Core.Settings;

namespace AutoClicker.App.ViewModels;

public sealed class SettingsViewModel : ObservableObject, IDisposable
{
    private enum ResetStatusKind
    {
        None,
        Success,
        PartialHotkeyError,
        CriticalEmergencyError,
        SaveError
    }

    private readonly IThemeService _themeService;
    private readonly ILocalizationService _localization;
    private readonly ApplicationSettingsCoordinator _coordinator;
    private readonly SynchronizationContext? _context;
    private AppTheme _selectedTheme;
    private AppLanguage _selectedLanguage;
    private SettingsPersistenceOperation? _lastPersistenceOperation;
    private string _persistenceErrorMessage = string.Empty;
    private bool _isResetConfirmationVisible;
    private bool _isResetting;
    private ResetStatusKind _resetStatusKind;
    private string _resetStatusMessage = string.Empty;
    private bool _isResetStatusError;
    private bool _disposed;

    public SettingsViewModel(
        IThemeService themeService,
        ILocalizationService localization,
        HotkeysViewModel hotkeys,
        ApplicationSettingsCoordinator coordinator,
        SynchronizationContext? context = null)
    {
        _themeService = themeService ?? throw new ArgumentNullException(nameof(themeService));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        Hotkeys = hotkeys ?? throw new ArgumentNullException(nameof(hotkeys));
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _context = context;

        _selectedTheme = _themeService.CurrentTheme;
        _selectedLanguage = _localization.CurrentLanguage;

        ThemeOptions =
        [
            new SelectableOptionViewModel<AppTheme>(AppTheme.Light, _localization.GetString("Theme.Light")),
            new SelectableOptionViewModel<AppTheme>(AppTheme.Dark, _localization.GetString("Theme.Dark"))
        ];
        LanguageOptions =
        [
            new SelectableOptionViewModel<AppLanguage>(AppLanguage.English, "English"),
            new SelectableOptionViewModel<AppLanguage>(AppLanguage.Vietnamese, "Tiếng Việt")
        ];

        _themeService.ThemeChanged += OnThemeChanged;
        _localization.LanguageChanged += OnLanguageChanged;
        _coordinator.PersistenceFailed += OnPersistenceFailed;
        _coordinator.OverlaySettingsChanged += OnOverlaySettingsChanged;

        RequestResetCommand = new RelayCommand(RequestReset, () => !_isResetting);
        CancelResetCommand = new RelayCommand(CancelReset, () => !_isResetting);
        ConfirmResetCommand = new RelayCommand(() => _ = ConfirmResetAsync(), () => !_isResetting && IsResetConfirmationVisible);

        if (_coordinator.LastErrorOperation is { } operation)
        {
            SetPersistenceError(operation);
        }
    }

    public HotkeysViewModel Hotkeys { get; }

    public ICommand RequestResetCommand { get; }

    public ICommand CancelResetCommand { get; }

    public ICommand ConfirmResetCommand { get; }

    public ObservableCollection<SelectableOptionViewModel<AppTheme>> ThemeOptions { get; }

    public ObservableCollection<SelectableOptionViewModel<AppLanguage>> LanguageOptions { get; }

    public string this[string key] => _localization.GetString(key);

    public AppTheme SelectedTheme
    {
        get => _selectedTheme;
        set
        {
            _themeService.SetTheme(value);
            SetProperty(ref _selectedTheme, value);
        }
    }

    public AppLanguage SelectedLanguage
    {
        get => _selectedLanguage;
        set
        {
            _localization.SetLanguage(value);
            SetProperty(ref _selectedLanguage, value);
        }
    }

    public string PersistenceErrorMessage
    {
        get => _persistenceErrorMessage;
        private set
        {
            if (SetProperty(ref _persistenceErrorMessage, value))
            {
                OnPropertyChanged(nameof(HasPersistenceError));
            }
        }
    }

    public bool HasPersistenceError => !string.IsNullOrEmpty(PersistenceErrorMessage);

    public bool IsResetConfirmationVisible
    {
        get => _isResetConfirmationVisible;
        private set
        {
            if (SetProperty(ref _isResetConfirmationVisible, value))
            {
                (ConfirmResetCommand as RelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    public string ResetStatusMessage
    {
        get => _resetStatusMessage;
        private set
        {
            if (SetProperty(ref _resetStatusMessage, value))
            {
                OnPropertyChanged(nameof(HasResetStatus));
            }
        }
    }

    public bool HasResetStatus => !string.IsNullOrEmpty(ResetStatusMessage);

    public bool IsResetStatusError
    {
        get => _isResetStatusError;
        private set => SetProperty(ref _isResetStatusError, value);
    }

    public bool OverlayEnabled
    {
        get => _coordinator.CurrentSettings.Overlay.Enabled;
        set
        {
            if (value != _coordinator.CurrentSettings.Overlay.Enabled)
            {
                _coordinator.UpdateOverlay(o => o with { Enabled = value });
            }
        }
    }

    public bool OverlayStartHidden
    {
        get => _coordinator.CurrentSettings.Overlay.StartHidden;
        set
        {
            if (value != _coordinator.CurrentSettings.Overlay.StartHidden)
            {
                _coordinator.UpdateOverlay(o => o with { StartHidden = value });
            }
        }
    }

    public bool OverlayAlwaysOnTop
    {
        get => _coordinator.CurrentSettings.Overlay.AlwaysOnTop;
        set
        {
            if (value != _coordinator.CurrentSettings.Overlay.AlwaysOnTop)
            {
                _coordinator.UpdateOverlay(o => o with { AlwaysOnTop = value });
            }
        }
    }

    public double OverlayOpacity
    {
        get => _coordinator.CurrentSettings.Overlay.Opacity;
        set
        {
            var clamped = Math.Clamp(value, OverlaySettings.MinOpacity, OverlaySettings.MaxOpacity);
            if (!clamped.Equals(_coordinator.CurrentSettings.Overlay.Opacity))
            {
                _coordinator.UpdateOverlay(o => o with { Opacity = clamped });
            }
        }
    }

    public double OverlayMinOpacity => OverlaySettings.MinOpacity;

    public double OverlayMaxOpacity => OverlaySettings.MaxOpacity;

    public string OverlayOpacityText => $"{Math.Round(OverlayOpacity * 100):0}%";

    public bool OverlayMiniMode
    {
        get => _coordinator.CurrentSettings.Overlay.MiniMode;
        set
        {
            if (value != _coordinator.CurrentSettings.Overlay.MiniMode)
            {
                _coordinator.UpdateOverlay(o => o with { MiniMode = value });
            }
        }
    }

    public bool OverlayRememberPosition
    {
        get => _coordinator.CurrentSettings.Overlay.RememberPosition;
        set
        {
            if (value != _coordinator.CurrentSettings.Overlay.RememberPosition)
            {
                _coordinator.UpdateOverlay(o => o with { RememberPosition = value });
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _themeService.ThemeChanged -= OnThemeChanged;
        _localization.LanguageChanged -= OnLanguageChanged;
        _coordinator.PersistenceFailed -= OnPersistenceFailed;
        _coordinator.OverlaySettingsChanged -= OnOverlaySettingsChanged;
        Hotkeys.CancelCapture();
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        var current = _themeService.CurrentTheme;
        if (_selectedTheme != current)
        {
            _selectedTheme = current;
            OnPropertyChanged(nameof(SelectedTheme));
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        var current = _localization.CurrentLanguage;
        if (_selectedLanguage != current)
        {
            _selectedLanguage = current;
            OnPropertyChanged(nameof(SelectedLanguage));
        }

        ThemeOptions[0].DisplayName = _localization.GetString("Theme.Light");
        ThemeOptions[1].DisplayName = _localization.GetString("Theme.Dark");
        if (_lastPersistenceOperation is { } operation)
        {
            PersistenceErrorMessage = FormatPersistenceError(operation);
        }

        if (_resetStatusKind != ResetStatusKind.None)
        {
            ResetStatusMessage = FormatResetStatus(_resetStatusKind);
        }

        OnPropertyChanged("Item[]");
    }

    private void RequestReset()
    {
        if (_disposed || _isResetting)
        {
            return;
        }

        _resetStatusKind = ResetStatusKind.None;
        ResetStatusMessage = string.Empty;
        IsResetStatusError = false;
        IsResetConfirmationVisible = true;
    }

    private void CancelReset()
    {
        if (_disposed || _isResetting)
        {
            return;
        }

        IsResetConfirmationVisible = false;
    }

    public async Task ConfirmResetAsync()
    {
        if (_disposed || _isResetting || !IsResetConfirmationVisible)
        {
            return;
        }

        SetResetting(true);
        IsResetConfirmationVisible = false;

        try
        {
            var result = await _coordinator.ResetDefaultsAsync();
            if (_disposed)
            {
                return;
            }

            if (result.Succeeded)
            {
                _lastPersistenceOperation = null;
                PersistenceErrorMessage = string.Empty;
            }

            if (result.PersistenceFailed)
            {
                _resetStatusKind = ResetStatusKind.SaveError;
                IsResetStatusError = true;
            }
            else if (result.CriticalEmergencyStopFailure)
            {
                _resetStatusKind = ResetStatusKind.CriticalEmergencyError;
                IsResetStatusError = true;
            }
            else if (result.HasHotkeyFailures)
            {
                _resetStatusKind = ResetStatusKind.PartialHotkeyError;
                IsResetStatusError = true;
            }
            else
            {
                _resetStatusKind = ResetStatusKind.Success;
                IsResetStatusError = false;
            }

            ResetStatusMessage = FormatResetStatus(_resetStatusKind);
        }
        finally
        {
            SetResetting(false);
        }
    }

    private void SetResetting(bool value)
    {
        _isResetting = value;
        (RequestResetCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (CancelResetCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (ConfirmResetCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    private string FormatResetStatus(ResetStatusKind kind) => kind switch
    {
        ResetStatusKind.Success => _localization.GetString("Settings.Reset.Success"),
        ResetStatusKind.PartialHotkeyError => _localization.GetString("Settings.Reset.PartialHotkeyError"),
        ResetStatusKind.CriticalEmergencyError => _localization.GetString("Settings.Reset.CriticalEmergencyError"),
        ResetStatusKind.SaveError => _localization.GetString("Settings.Reset.SaveError"),
        _ => string.Empty
    };

    private void OnOverlaySettingsChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        void Refresh()
        {
            if (_disposed)
            {
                return;
            }

            OnPropertyChanged(nameof(OverlayEnabled));
            OnPropertyChanged(nameof(OverlayStartHidden));
            OnPropertyChanged(nameof(OverlayAlwaysOnTop));
            OnPropertyChanged(nameof(OverlayOpacity));
            OnPropertyChanged(nameof(OverlayOpacityText));
            OnPropertyChanged(nameof(OverlayMiniMode));
            OnPropertyChanged(nameof(OverlayRememberPosition));
        }

        if (_context is not null)
        {
            _context.Post(_ => Refresh(), null);
        }
        else
        {
            Refresh();
        }
    }

    private void OnPersistenceFailed(object? sender, SettingsPersistenceErrorEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (_context is not null)
        {
            _context.Post(_ =>
            {
                if (!_disposed)
                {
                    SetPersistenceError(e.Operation);
                }
            }, null);
        }
        else
        {
            SetPersistenceError(e.Operation);
        }
    }

    private void SetPersistenceError(SettingsPersistenceOperation operation)
    {
        _lastPersistenceOperation = operation;
        PersistenceErrorMessage = FormatPersistenceError(operation);
    }

    private string FormatPersistenceError(SettingsPersistenceOperation operation) => operation switch
    {
        SettingsPersistenceOperation.Load => _localization.GetString("Settings.Persistence.LoadError"),
        SettingsPersistenceOperation.Save => _localization.GetString("Settings.Persistence.SaveError"),
        _ => _localization.GetString("Settings.Persistence.SaveError")
    };
}
