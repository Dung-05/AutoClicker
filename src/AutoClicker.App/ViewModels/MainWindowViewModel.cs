using AutoClicker.App.Services;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Enums;
using AutoClicker.Core.Navigation;
using System.Collections.ObjectModel;

namespace AutoClicker.App.ViewModels;

public sealed class SidebarProfileOptionViewModel(Guid id, string name, bool isActive)
{
    public Guid Id { get; } = id;

    public string Name { get; } = name;

    public bool IsActive { get; } = isActive;

    public override string ToString() => Name;
}

public sealed class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly ILocalizationService _localization;
    private readonly IThemeService _themeService;
    private readonly ProfileCoordinator? _profileCoordinator;
    private readonly SynchronizationContext? _context;
    private AppTheme _selectedTheme;
    private AppLanguage _selectedLanguage;
    private Guid? _selectedSidebarProfileId;
    private string _activeProfileName = string.Empty;
    private string _profileSwitchError = string.Empty;
    private string? _profileErrorKey;
    private bool _isSwitchingProfile;
    private bool _disposed;
    private readonly DashboardViewModel _dashboard;
    private readonly AdvancedViewModel _advanced;
    private readonly HotkeysViewModel _hotkeys;
    private readonly ProfilesViewModel? _profiles;
    private readonly SettingsViewModel _settings;
    private ObservableObject _currentPage;

    public MainWindowViewModel(
        ILocalizationService localization,
        IThemeService themeService,
        DashboardViewModel dashboard,
        AdvancedViewModel advanced,
        HotkeysViewModel hotkeys,
        MacroRecorderViewModel macroRecorder,
        SettingsViewModel settings,
        Func<Action, NotificationCenterViewModel> notificationsFactory,
        ProfilesViewModel? profiles = null,
        ProfileCoordinator? profileCoordinator = null,
        SynchronizationContext? context = null)
    {
        _hotkeys = hotkeys;
        _profiles = profiles;
        _settings = settings;
        _profileCoordinator = profileCoordinator;
        _context = context;
        MacroRecorder = macroRecorder;
        Notifications = notificationsFactory(ShowHotkeys);
        _localization = localization;
        _dashboard = dashboard;
        _advanced = advanced;
        _themeService = themeService;
        _selectedTheme = themeService.CurrentTheme;
        _selectedLanguage = localization.CurrentLanguage;

        NavigationItems = new ObservableCollection<NavigationItemViewModel>(
            PageCatalog.All
                .Where(definition => definition.Id != ApplicationPage.Advanced)
                .Select(definition => new NavigationItemViewModel(
                    definition,
                    localization.GetString(definition.TitleResourceKey),
                    () => Navigate(definition))));

        ThemeOptions =
        [
            new SelectableOptionViewModel<AppTheme>(AppTheme.Light, localization.GetString("Theme.Light")),
            new SelectableOptionViewModel<AppTheme>(AppTheme.Dark, localization.GetString("Theme.Dark"))
        ];
        LanguageOptions =
        [
            new SelectableOptionViewModel<AppLanguage>(AppLanguage.English, "English"),
            new SelectableOptionViewModel<AppLanguage>(AppLanguage.Vietnamese, "Tiếng Việt")
        ];

        _currentPage = CreatePage(PageCatalog.All[0]);
        NavigationItems[0].IsSelected = true;
        themeService.ThemeChanged += OnThemeChanged;
        localization.LanguageChanged += OnLanguageChanged;

        if (_profileCoordinator is not null)
        {
            _profileCoordinator.ProfilesChanged += OnProfilesChanged;
            _profileCoordinator.OperationFailed += OnProfileOperationFailed;
            RefreshSidebarProfiles();
        }
    }

    public NotificationCenterViewModel Notifications { get; }

    public MacroRecorderViewModel MacroRecorder { get; }

    public ObservableCollection<NavigationItemViewModel> NavigationItems { get; }

    public ObservableCollection<SelectableOptionViewModel<AppTheme>> ThemeOptions { get; }

    public ObservableCollection<SelectableOptionViewModel<AppLanguage>> LanguageOptions { get; }

    public string WindowTitle => _localization.GetString("Application.Title");

    public string ThemeLabel => _localization.GetString("Settings.Theme");

    public string LanguageLabel => _localization.GetString("Settings.Language");

    public string ActiveProfileLabel => _localization.GetString("Sidebar.ActiveProfile");

    public bool HasProfileSelector => _profileCoordinator is not null;

    public ObservableCollection<SidebarProfileOptionViewModel> SidebarProfiles { get; } = [];

    public string ActiveProfileName
    {
        get => _activeProfileName;
        private set => SetProperty(ref _activeProfileName, value);
    }

    public Guid? SelectedSidebarProfileId
    {
        get => _selectedSidebarProfileId;
        set
        {
            if (_disposed || _profileCoordinator is null || value is null)
            {
                return;
            }

            if (_isSwitchingProfile || value.Value == _profileCoordinator.ActiveProfileId)
            {
                _selectedSidebarProfileId = _profileCoordinator.ActiveProfileId;
                Post(() => OnPropertyChanged(nameof(SelectedSidebarProfileId)));
                return;
            }

            _ = SwitchSidebarProfileAsync(value.Value);
        }
    }

    public string ProfileSwitchError
    {
        get => _profileSwitchError;
        private set
        {
            if (SetProperty(ref _profileSwitchError, value))
            {
                OnPropertyChanged(nameof(HasProfileSwitchError));
            }
        }
    }

    public bool HasProfileSwitchError => !string.IsNullOrEmpty(ProfileSwitchError);

    public bool IsSwitchingProfile
    {
        get => _isSwitchingProfile;
        private set => SetProperty(ref _isSwitchingProfile, value);
    }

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

    public ObservableObject CurrentPage
    {
        get => _currentPage;
        private set => SetProperty(ref _currentPage, value);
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
        if (_profileCoordinator is not null)
        {
            _profileCoordinator.ProfilesChanged -= OnProfilesChanged;
            _profileCoordinator.OperationFailed -= OnProfileOperationFailed;
        }

        Notifications.Dispose();
        _profiles?.Dispose();
        _settings.Dispose();
        _hotkeys.Dispose();
        MacroRecorder.Dispose();
    }

    public void ShowHotkeys() => Navigate(PageCatalog.All.First(page => page.Id == ApplicationPage.Hotkeys));

    public void ShowSettings() => Navigate(PageCatalog.All.First(page => page.Id == ApplicationPage.Settings));

    private void Navigate(PageDefinition definition)
    {
        foreach (var item in NavigationItems)
        {
            item.IsSelected = item.Definition.Id == definition.Id;
        }

        CurrentPage = CreatePage(definition);
    }

    // The dashboard is a singleton so a running session and its settings survive navigation.
    private ObservableObject CreatePage(PageDefinition definition) =>
        definition.Id switch
        {
            ApplicationPage.Dashboard => _dashboard,
            ApplicationPage.Advanced => _advanced,
            ApplicationPage.Hotkeys => _hotkeys,
            ApplicationPage.MacroRecorder => MacroRecorder,
            ApplicationPage.Profiles => _profiles ?? (ObservableObject)new PageContentViewModel(definition, _localization),
            ApplicationPage.Settings => _settings,
            ApplicationPage.About => new AboutViewModel(_localization),
            _ => new PageContentViewModel(definition, _localization)
        };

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

        foreach (var item in NavigationItems)
        {
            item.Title = _localization.GetString(item.Definition.TitleResourceKey);
        }

        ThemeOptions[0].DisplayName = _localization.GetString("Theme.Light");
        ThemeOptions[1].DisplayName = _localization.GetString("Theme.Dark");
        (CurrentPage as PageContentViewModel)?.RefreshLocalization();
        (CurrentPage as AboutViewModel)?.RefreshLocalization();
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(ThemeLabel));
        OnPropertyChanged(nameof(LanguageLabel));
        OnPropertyChanged(nameof(ActiveProfileLabel));
        if (_profileErrorKey is not null)
        {
            ProfileSwitchError = _localization.GetString(_profileErrorKey);
        }
    }

    public async Task<ProfileOperationResult> SwitchSidebarProfileAsync(Guid targetProfileId)
    {
        if (_disposed || _profileCoordinator is null)
        {
            return ProfileOperationResult.Fail(ProfileOperationStatus.NotFound);
        }

        if (_isSwitchingProfile)
        {
            return ProfileOperationResult.Fail(ProfileOperationStatus.Busy);
        }

        if (targetProfileId == _profileCoordinator.ActiveProfileId)
        {
            return ProfileOperationResult.Ok(_profileCoordinator.CurrentProfile);
        }

        IsSwitchingProfile = true;
        _profileErrorKey = null;
        ProfileSwitchError = string.Empty;

        try
        {
            var result = await _profileCoordinator.SwitchProfileAsync(targetProfileId);
            if (result.Succeeded)
            {
                RefreshSidebarProfiles();
            }
            else
            {
                _profileErrorKey = MapProfileErrorKey(result.Status);
                ProfileSwitchError = _localization.GetString(_profileErrorKey);
                _selectedSidebarProfileId = _profileCoordinator.ActiveProfileId;
                Post(() => OnPropertyChanged(nameof(SelectedSidebarProfileId)));
            }

            return result;
        }
        finally
        {
            IsSwitchingProfile = false;
        }
    }

    private void OnProfilesChanged(object? sender, EventArgs e) => Post(() =>
    {
        if (_disposed)
        {
            return;
        }

        _profileErrorKey = null;
        ProfileSwitchError = string.Empty;
        RefreshSidebarProfiles();
    });

    private void OnProfileOperationFailed(object? sender, Exception e) => Post(() =>
    {
        if (_disposed)
        {
            return;
        }

        if (_profileErrorKey is null)
        {
            _profileErrorKey = MapExceptionErrorKey(e);
            ProfileSwitchError = _localization.GetString(_profileErrorKey);
        }
    });

    private static string MapExceptionErrorKey(Exception ex)
    {
        var primary = ex is AggregateException agg && agg.InnerExceptions.Count > 0 ? agg.InnerExceptions[0] : ex;
        return primary switch
        {
            Core.Profiles.ProfileFormatException => "Profiles.Error.Validation",
            NotSupportedException or InvalidOperationException => "Profiles.Error.HydrationFailed",
            _ => "Profiles.Error.PersistenceFailed"
        };
    }

    private void RefreshSidebarProfiles()
    {
        if (_profileCoordinator is null)
        {
            return;
        }

        var activeId = _profileCoordinator.ActiveProfileId;
        var defaultId = _profileCoordinator.DefaultProfileId;
        var ordered = _profileCoordinator.Profiles
            .OrderByDescending(p => p.Id == activeId)
            .ThenByDescending(p => p.Id == defaultId)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        SidebarProfiles.Clear();
        foreach (var profile in ordered)
        {
            SidebarProfiles.Add(new SidebarProfileOptionViewModel(profile.Id, profile.Name, profile.Id == activeId));
        }

        ActiveProfileName = _profileCoordinator.CurrentProfile.Name;
        _selectedSidebarProfileId = activeId;
        OnPropertyChanged(nameof(SelectedSidebarProfileId));
    }

    private static string MapProfileErrorKey(ProfileOperationStatus status) => status switch
    {
        ProfileOperationStatus.Busy => "Profiles.Error.Busy",
        ProfileOperationStatus.ValidationFailed => "Profiles.Error.Validation",
        ProfileOperationStatus.NotFound => "Profiles.Error.NotFound",
        ProfileOperationStatus.CannotDeleteLastProfile => "Profiles.Error.CannotDeleteLast",
        ProfileOperationStatus.InvalidInput => "Profiles.Error.InvalidInput",
        ProfileOperationStatus.HydrationFailed => "Profiles.Error.HydrationFailed",
        _ => "Profiles.Error.PersistenceFailed"
    };

    private void Post(Action action)
    {
        if (_context is null || SynchronizationContext.Current == _context)
        {
            action();
            return;
        }

        _context.Post(_ => action(), null);
    }
}
