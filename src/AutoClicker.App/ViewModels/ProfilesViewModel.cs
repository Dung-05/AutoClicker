using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using AutoClicker.App.Services;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Profiles;

namespace AutoClicker.App.ViewModels;

public sealed class ProfileItemViewModel : ObservableObject
{
    private readonly ILocalizationService _localization;
    private readonly Func<bool> _isCoordinatorBusy;
    private bool _isRenaming;
    private string _renameDraft;
    private bool _isConfirmingDelete;

    internal ProfileItemViewModel(
        AutomationProfile profile,
        bool isActive,
        bool isDefault,
        bool canDelete,
        ILocalizationService localization,
        Func<bool> isCoordinatorBusy,
        Func<ProfileItemViewModel, Task> activateAsync,
        Action<ProfileItemViewModel> setDefault,
        Action<ProfileItemViewModel> duplicate,
        Action<ProfileItemViewModel> commitRename,
        Func<ProfileItemViewModel, Task> confirmDeleteAsync)
    {
        Profile = profile;
        Id = profile.Id;
        Name = profile.Name;
        IsActive = isActive;
        IsDefault = isDefault;
        CanDelete = canDelete;
        _localization = localization;
        _isCoordinatorBusy = isCoordinatorBusy;
        _renameDraft = profile.Name;

        ActivateCommand = new RelayCommand(() => _ = activateAsync(this), () => CanActivate && !_isCoordinatorBusy());
        SetDefaultCommand = new RelayCommand(() => setDefault(this), () => CanSetDefault && !_isCoordinatorBusy());
        DuplicateCommand = new RelayCommand(() => duplicate(this), () => !_isCoordinatorBusy());
        BeginRenameCommand = new RelayCommand(BeginRename, () => !_isCoordinatorBusy());
        CommitRenameCommand = new RelayCommand(() => commitRename(this), () => !_isCoordinatorBusy());
        CancelRenameCommand = new RelayCommand(CancelRename);
        RequestDeleteCommand = new RelayCommand(RequestDelete, () => CanDelete && !_isCoordinatorBusy());
        ConfirmDeleteCommand = new RelayCommand(() => _ = confirmDeleteAsync(this), () => CanDelete && !_isCoordinatorBusy());
        CancelDeleteCommand = new RelayCommand(CancelDelete);
    }

    public AutomationProfile Profile { get; }

    public Guid Id { get; }

    public string Name { get; }

    public bool IsActive { get; }

    public bool IsDefault { get; }

    public bool CanDelete { get; }

    public bool CanActivate => !IsActive;

    public bool CanSetDefault => !IsDefault;

    public string CreatedText => string.Format(
        CultureInfo.CurrentCulture,
        _localization.GetString("Profiles.Meta.Created"),
        Profile.CreatedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));

    public string UpdatedText => string.Format(
        CultureInfo.CurrentCulture,
        _localization.GetString("Profiles.Meta.Updated"),
        Profile.UpdatedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));

    public string DeleteConfirmPrompt => string.Format(
        CultureInfo.CurrentCulture,
        _localization.GetString("Profiles.Delete.ConfirmPrompt"),
        Name);

    public bool IsRenaming
    {
        get => _isRenaming;
        private set => SetProperty(ref _isRenaming, value);
    }

    public string RenameDraft
    {
        get => _renameDraft;
        set => SetProperty(ref _renameDraft, value);
    }

    public bool IsConfirmingDelete
    {
        get => _isConfirmingDelete;
        private set => SetProperty(ref _isConfirmingDelete, value);
    }

    public ICommand ActivateCommand { get; }

    public ICommand SetDefaultCommand { get; }

    public ICommand DuplicateCommand { get; }

    public ICommand BeginRenameCommand { get; }

    public ICommand CommitRenameCommand { get; }

    public ICommand CancelRenameCommand { get; }

    public ICommand RequestDeleteCommand { get; }

    public ICommand ConfirmDeleteCommand { get; }

    public ICommand CancelDeleteCommand { get; }

    public void BeginRename()
    {
        IsConfirmingDelete = false;
        RenameDraft = Name;
        IsRenaming = true;
    }

    public void CancelRename()
    {
        RenameDraft = Name;
        IsRenaming = false;
    }

    public void RequestDelete()
    {
        if (!CanDelete)
        {
            return;
        }

        IsRenaming = false;
        IsConfirmingDelete = true;
    }

    public void CancelDelete() => IsConfirmingDelete = false;

    internal void RefreshLocalization()
    {
        OnPropertyChanged(nameof(CreatedText));
        OnPropertyChanged(nameof(UpdatedText));
        OnPropertyChanged(nameof(DeleteConfirmPrompt));
    }

    internal void RaiseCommandStates()
    {
        (ActivateCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (SetDefaultCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (DuplicateCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (BeginRenameCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (CommitRenameCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (RequestDeleteCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (ConfirmDeleteCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }
}

public sealed class ProfilesViewModel : ObservableObject, IDisposable
{
    private readonly ProfileCoordinator _coordinator;
    private readonly ILocalizationService _localization;
    private readonly SynchronizationContext? _context;
    private string _newProfileName = string.Empty;
    private string _activeProfileName = string.Empty;
    private string _defaultProfileName = string.Empty;
    private string _statusMessage = string.Empty;
    private string? _statusResourceKey;
    private string? _statusArg;
    private bool _isStatusError;
    private bool _isBusy;
    private bool _disposed;

    public ProfilesViewModel(
        ProfileCoordinator coordinator,
        ILocalizationService localization,
        SynchronizationContext? context = null)
    {
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _context = context;

        CreateProfileCommand = new RelayCommand(() => _ = CreateProfileAsync(), () => !IsBusy);

        _coordinator.ProfilesChanged += OnProfilesChanged;
        _coordinator.OperationFailed += OnOperationFailed;
        _localization.LanguageChanged += OnLanguageChanged;

        RefreshProfiles();
    }

    public string this[string key] => _localization.GetString(key);

    public ObservableCollection<ProfileItemViewModel> Profiles { get; } = [];

    public string ActiveProfileName
    {
        get => _activeProfileName;
        private set => SetProperty(ref _activeProfileName, value);
    }

    public string DefaultProfileName
    {
        get => _defaultProfileName;
        private set => SetProperty(ref _defaultProfileName, value);
    }

    public string NewProfileName
    {
        get => _newProfileName;
        set => SetProperty(ref _newProfileName, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetProperty(ref _statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatusMessage));
            }
        }
    }

    public bool HasStatusMessage => !string.IsNullOrEmpty(StatusMessage);

    public bool IsStatusError
    {
        get => _isStatusError;
        private set => SetProperty(ref _isStatusError, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                (CreateProfileCommand as RelayCommand)?.RaiseCanExecuteChanged();
                foreach (var item in Profiles)
                {
                    item.RaiseCommandStates();
                }
            }
        }
    }

    public ICommand CreateProfileCommand { get; }

    public async Task CreateProfileAsync()
    {
        if (IsBusy || _disposed)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _coordinator.CreateProfileAsync(NewProfileName);
            if (result.Succeeded)
            {
                NewProfileName = string.Empty;
                SetStatus("Profiles.Status.Created", isError: false, result.Profile?.Name);
            }
            else
            {
                SetErrorStatus(result.Status);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ActivateProfileAsync(ProfileItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (IsBusy || _disposed || item.IsActive)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _coordinator.SwitchProfileAsync(item.Id);
            if (result.Succeeded)
            {
                SetStatus("Profiles.Status.Switched", isError: false, result.Profile?.Name ?? item.Name);
            }
            else
            {
                SetErrorStatus(result.Status);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void SetDefaultProfile(ProfileItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (IsBusy || _disposed || item.IsDefault)
        {
            return;
        }

        var result = _coordinator.SetDefaultProfile(item.Id);
        if (result.Succeeded)
        {
            SetStatus("Profiles.Status.DefaultUpdated", isError: false, result.Profile?.Name ?? item.Name);
        }
        else
        {
            SetErrorStatus(result.Status);
        }
    }

    public void DuplicateProfile(ProfileItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (IsBusy || _disposed)
        {
            return;
        }

        var result = _coordinator.DuplicateProfile(item.Id);
        if (result.Succeeded)
        {
            SetStatus("Profiles.Status.Duplicated", isError: false, result.Profile?.Name ?? item.Name);
        }
        else
        {
            SetErrorStatus(result.Status);
        }
    }

    public void CommitRename(ProfileItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (IsBusy || _disposed)
        {
            return;
        }

        var result = _coordinator.RenameProfile(item.Id, item.RenameDraft);
        if (result.Succeeded)
        {
            item.CancelRename();
            SetStatus("Profiles.Status.Renamed", isError: false, result.Profile?.Name ?? item.RenameDraft);
        }
        else
        {
            SetErrorStatus(result.Status);
        }
    }

    public async Task ConfirmDeleteProfileAsync(ProfileItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (IsBusy || _disposed)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _coordinator.DeleteProfileAsync(item.Id);
            if (result.Succeeded)
            {
                SetStatus("Profiles.Status.Deleted", isError: false, item.Name);
            }
            else
            {
                SetErrorStatus(result.Status);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void RefreshProfiles()
    {
        var activeId = _coordinator.ActiveProfileId;
        var defaultId = _coordinator.DefaultProfileId;
        var ordered = _coordinator.Profiles
            .OrderByDescending(p => p.Id == activeId)
            .ThenByDescending(p => p.Id == defaultId)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        var canDelete = ordered.Length > 1;
        Profiles.Clear();
        foreach (var profile in ordered)
        {
            Profiles.Add(new ProfileItemViewModel(
                profile,
                isActive: profile.Id == activeId,
                isDefault: profile.Id == defaultId,
                canDelete: canDelete,
                _localization,
                () => IsBusy,
                ActivateProfileAsync,
                SetDefaultProfile,
                DuplicateProfile,
                CommitRename,
                ConfirmDeleteProfileAsync));
        }

        ActiveProfileName = ordered.FirstOrDefault(p => p.Id == activeId)?.Name ?? _coordinator.CurrentProfile.Name;
        DefaultProfileName = ordered.FirstOrDefault(p => p.Id == defaultId)?.Name ?? "-";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _coordinator.ProfilesChanged -= OnProfilesChanged;
        _coordinator.OperationFailed -= OnOperationFailed;
        _localization.LanguageChanged -= OnLanguageChanged;
    }

    private void OnProfilesChanged(object? sender, EventArgs e) => Post(() =>
    {
        if (_disposed)
        {
            return;
        }

        RefreshProfiles();
    });

    private void OnOperationFailed(object? sender, Exception e) => Post(() =>
    {
        if (_disposed)
        {
            return;
        }

        if (!HasStatusMessage || !IsStatusError)
        {
            var primary = e is AggregateException agg && agg.InnerExceptions.Count > 0 ? agg.InnerExceptions[0] : e;
            var key = primary switch
            {
                Core.Profiles.ProfileFormatException => "Profiles.Error.Validation",
                NotSupportedException or InvalidOperationException => "Profiles.Error.HydrationFailed",
                _ => "Profiles.Error.PersistenceFailed"
            };
            SetStatus(key, isError: true);
        }
    });

    private void OnLanguageChanged(object? sender, EventArgs e) => Post(() =>
    {
        if (_disposed)
        {
            return;
        }

        OnPropertyChanged("Item[]");
        foreach (var item in Profiles)
        {
            item.RefreshLocalization();
        }

        if (_statusResourceKey is not null)
        {
            SetStatus(_statusResourceKey, _isStatusError, _statusArg);
        }
    });

    private void SetErrorStatus(ProfileOperationStatus status)
    {
        var key = status switch
        {
            ProfileOperationStatus.Busy => "Profiles.Error.Busy",
            ProfileOperationStatus.ValidationFailed => "Profiles.Error.Validation",
            ProfileOperationStatus.NotFound => "Profiles.Error.NotFound",
            ProfileOperationStatus.CannotDeleteLastProfile => "Profiles.Error.CannotDeleteLast",
            ProfileOperationStatus.InvalidInput => "Profiles.Error.InvalidInput",
            ProfileOperationStatus.HydrationFailed => "Profiles.Error.HydrationFailed",
            _ => "Profiles.Error.PersistenceFailed"
        };

        SetStatus(key, isError: true);
    }

    private void SetStatus(string resourceKey, bool isError, string? arg = null)
    {
        _statusResourceKey = resourceKey;
        _statusArg = arg;
        IsStatusError = isError;

        var template = _localization.GetString(resourceKey);
        StatusMessage = arg is null
            ? template
            : string.Format(CultureInfo.CurrentCulture, template, arg);
    }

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
