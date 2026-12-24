using System.IO;
using AutoClicker.App.ViewModels;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Storage;
using AutoClicker.Core.Profiles;
using Microsoft.Extensions.Logging;

namespace AutoClicker.App.Services;

public enum ProfileOperationStatus
{
    Succeeded,
    Busy,
    InvalidInput,
    NotFound,
    CannotDeleteLastProfile,
    ValidationFailed,
    PersistenceFailed,
    HydrationFailed
}

public sealed record ProfileOperationResult(
    bool Succeeded,
    ProfileOperationStatus Status,
    AutomationProfile? Profile = null,
    Exception? Error = null)
{
    public static ProfileOperationResult Ok(AutomationProfile? profile = null) =>
        new(true, ProfileOperationStatus.Succeeded, profile);

    public static ProfileOperationResult Fail(ProfileOperationStatus status, Exception? error = null) =>
        new(false, status, Error: error);
}

/// <summary>
/// Authoritative coordinator for Profile lifecycle, startup recovery, auto-save, and atomic switching.
/// </summary>
public sealed class ProfileCoordinator : IDisposable
{
    private readonly IProfileStore _store;
    private readonly IAutomationSessionGate _gate;
    private readonly IReadOnlyList<IHeldInputReleaser> _releasers;
    private readonly DashboardViewModel _dashboard;
    private readonly AdvancedViewModel _advanced;
    private readonly ApplicationSettingsCoordinator _settingsCoordinator;
    private readonly TimeProvider _time;
    private readonly ILogger<ProfileCoordinator> _logger;
    private readonly SynchronizationContext? _uiContext;
    private readonly object _sync = new();
    private readonly object _saveSync = new();
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    private List<AutomationProfile> _profiles = [];
    private AutomationProfile _currentProfile = AutomationProfile.CreateDefault();
    private Guid _activeProfileId;
    private Guid _defaultProfileId;
    private Exception? _lastError;
    private Exception? _flushException;
    private long _desiredVersion;
    private long _savedVersion;
    private Task _activeSaveTask = Task.CompletedTask;
    private bool _suppressAutoSave;
    private bool _subscribed;
    private bool _disposed;

    public ProfileCoordinator(
        IProfileStore store,
        IAutomationSessionGate gate,
        IEnumerable<IHeldInputReleaser> releasers,
        DashboardViewModel dashboard,
        AdvancedViewModel advanced,
        ApplicationSettingsCoordinator settingsCoordinator,
        ILogger<ProfileCoordinator> logger,
        TimeProvider? time = null,
        SynchronizationContext? uiContext = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _gate = gate ?? throw new ArgumentNullException(nameof(gate));
        _releasers = (releasers ?? throw new ArgumentNullException(nameof(releasers))).ToArray();
        _dashboard = dashboard ?? throw new ArgumentNullException(nameof(dashboard));
        _advanced = advanced ?? throw new ArgumentNullException(nameof(advanced));
        _settingsCoordinator = settingsCoordinator ?? throw new ArgumentNullException(nameof(settingsCoordinator));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _time = time ?? TimeProvider.System;
        _uiContext = uiContext;
    }

    public event EventHandler? ProfilesChanged;

    public event EventHandler<Exception>? OperationFailed;

    public IReadOnlyList<AutomationProfile> Profiles
    {
        get { lock (_sync) { return _profiles.ToArray(); } }
    }

    public AutomationProfile CurrentProfile
    {
        get { lock (_sync) { return _currentProfile; } }
    }

    public Guid ActiveProfileId
    {
        get { lock (_sync) { return _activeProfileId; } }
    }

    public Guid DefaultProfileId
    {
        get { lock (_sync) { return _defaultProfileId; } }
    }

    public Exception? LastError
    {
        get { lock (_sync) { return _lastError; } }
    }

    public bool CanSwitchProfile =>
        !_gate.IsBusy
        && !_gate.IsRecording
        && !_gate.IsPicking
        && !_releasers.Any(r => r.HasHeldInputs);

    public void Initialize()
    {
        Exception? startupError = null;
        ProfileIndex? loadedIndex = null;
        var indexCorruptOrMissing = false;

        try
        {
            loadedIndex = _store.LoadIndex();
            if (loadedIndex is null)
            {
                indexCorruptOrMissing = true;
            }
        }
        catch (Exception ex) when (ex is ProfileFormatException or IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Could not load profile index at '{Path}'. Recovering from valid profile files.", _store.IndexPath);
            startupError = ex;
            indexCorruptOrMissing = true;
        }

        var loadedProfiles = new List<AutomationProfile>();
        try
        {
            loadedProfiles.AddRange(_store.ListProfiles());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Could not enumerate profiles directory '{Directory}'.", _store.ProfilesDirectory);
            startupError ??= ex;
        }

        AutomationProfile activeProfile;
        Guid defaultProfileId;
        var shouldSaveIndex = indexCorruptOrMissing;

        if (loadedProfiles.Count == 0)
        {
            activeProfile = AutomationProfile.CreateDefault("Default", _time.GetUtcNow());
            defaultProfileId = activeProfile.Id;
            loadedProfiles.Add(activeProfile);

            try
            {
                // Persist the profile file before persisting index.json.
                _store.SaveProfile(activeProfile);
                _store.SaveIndex(new ProfileIndex
                {
                    ActiveProfileId = activeProfile.Id,
                    DefaultProfileId = defaultProfileId
                });
                shouldSaveIndex = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProfileFormatException)
            {
                _logger.LogError(ex, "Could not persist initial Default profile.");
                startupError ??= ex;
            }
        }
        else
        {
            var defaultCandidate = loadedIndex is not null
                ? loadedProfiles.FirstOrDefault(p => p.Id == loadedIndex.DefaultProfileId)
                : null;
            if (defaultCandidate is null)
            {
                defaultCandidate = loadedProfiles.FirstOrDefault(p => string.Equals(p.Name, "Default", StringComparison.OrdinalIgnoreCase))
                    ?? loadedProfiles[0];
                shouldSaveIndex = true;
            }

            defaultProfileId = defaultCandidate.Id;

            var activeCandidate = loadedIndex is not null
                ? loadedProfiles.FirstOrDefault(p => p.Id == loadedIndex.ActiveProfileId)
                : null;
            if (activeCandidate is null)
            {
                activeCandidate = defaultCandidate;
                shouldSaveIndex = true;
            }

            activeProfile = activeCandidate;

            if (shouldSaveIndex)
            {
                try
                {
                    _store.SaveIndex(new ProfileIndex
                    {
                        ActiveProfileId = activeProfile.Id,
                        DefaultProfileId = defaultProfileId
                    });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProfileFormatException)
                {
                    _logger.LogError(ex, "Could not persist recovered profile index.");
                    startupError ??= ex;
                }
            }
        }

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _profiles = loadedProfiles;
            _currentProfile = activeProfile;
            _activeProfileId = activeProfile.Id;
            _defaultProfileId = defaultProfileId;
            _lastError = startupError;
            _suppressAutoSave = true;

            if (!_subscribed)
            {
                _dashboard.SettingsChanged += OnProfileSettingsEdited;
                _advanced.SettingsChanged += OnProfileSettingsEdited;
                _subscribed = true;
            }
        }

        try
        {
            HydrateViewModels(activeProfile);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to hydrate ViewModels for profile '{ProfileId}'. Falling back to in-memory defaults.", activeProfile.Id);
            startupError ??= ex;
            var fallback = AutomationProfile.CreateDefault("Default", _time.GetUtcNow());
            lock (_sync)
            {
                _currentProfile = fallback;
                _lastError = startupError;
            }

            HydrateViewModels(fallback);
        }
        finally
        {
            lock (_sync)
            {
                _suppressAutoSave = false;
            }
        }

        ProfilesChanged?.Invoke(this, EventArgs.Empty);
        if (startupError is not null)
        {
            OperationFailed?.Invoke(this, startupError);
        }
    }

    public async Task FlushAsync()
    {
        Task activeTask;
        bool needsRetry;

        lock (_sync)
        {
            activeTask = _activeSaveTask;
            needsRetry = activeTask.IsCompleted && _savedVersion < _desiredVersion;
            if (needsRetry)
            {
                _flushException = null;
                activeTask = Task.Run(FlushLoopAsync);
                _activeSaveTask = activeTask;
            }
        }

        await activeTask.ConfigureAwait(false);

        lock (_sync)
        {
            if (_flushException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(_flushException).Throw();
            }
        }
    }

    public async Task<ProfileOperationResult> SwitchProfileAsync(Guid targetProfileId)
    {
        ThrowIfDisposed();
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();

            using var reservation = _gate.TryReserveTransition(() => _releasers.Any(r => r.HasHeldInputs));
            if (reservation is null)
            {
                return ProfileOperationResult.Fail(ProfileOperationStatus.Busy);
            }

            try
            {
                await _settingsCoordinator.FlushAsync().ConfigureAwait(false);
                await FlushAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                ReportFailure(ex);
                return ProfileOperationResult.Fail(ProfileOperationStatus.PersistenceFailed, ex);
            }

            AutomationProfile previousProfile;
            Guid defaultId;
            lock (_sync)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                previousProfile = _currentProfile;
                defaultId = _defaultProfileId;
            }

            if (previousProfile.Id == targetProfileId)
            {
                return ProfileOperationResult.Ok(previousProfile);
            }

            if (!TryCaptureFromViewModels(previousProfile, out var capturedCurrent, out var captureError))
            {
                ReportFailure(captureError!);
                return ProfileOperationResult.Fail(ProfileOperationStatus.InvalidInput, captureError);
            }

            try
            {
                lock (_saveSync)
                {
                    _store.SaveProfile(capturedCurrent!);
                }

                MarkCurrentVersionFlushed();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProfileFormatException)
            {
                ReportFailure(ex);
                return ProfileOperationResult.Fail(ProfileOperationStatus.PersistenceFailed, ex);
            }

            AutomationProfile? targetProfile;
            try
            {
                targetProfile = _store.LoadProfile(targetProfileId);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProfileFormatException)
            {
                ReportFailure(ex);
                return ProfileOperationResult.Fail(ProfileOperationStatus.ValidationFailed, ex);
            }

            if (targetProfile is null)
            {
                return ProfileOperationResult.Fail(ProfileOperationStatus.NotFound);
            }

            return await ActivateTargetProfileCoreAsync(capturedCurrent!, targetProfile, defaultId).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task<ProfileOperationResult> CreateProfileAsync(string name)
    {
        ThrowIfDisposed();

        AutomationProfile created;
        try
        {
            created = AutomationProfile.CreateDefault(name, _time.GetUtcNow());
        }
        catch (ProfileFormatException ex)
        {
            ReportFailure(ex);
            return ProfileOperationResult.Fail(ProfileOperationStatus.ValidationFailed, ex);
        }

        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();

            using var reservation = _gate.TryReserveTransition(() => _releasers.Any(r => r.HasHeldInputs));
            if (reservation is null)
            {
                return ProfileOperationResult.Fail(ProfileOperationStatus.Busy);
            }

            try
            {
                await _settingsCoordinator.FlushAsync().ConfigureAwait(false);
                await FlushAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                ReportFailure(ex);
                return ProfileOperationResult.Fail(ProfileOperationStatus.PersistenceFailed, ex);
            }

            AutomationProfile previousProfile;
            Guid defaultId;
            lock (_sync)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                previousProfile = _currentProfile;
                defaultId = _defaultProfileId;
            }

            if (!TryCaptureFromViewModels(previousProfile, out var capturedCurrent, out var captureError))
            {
                ReportFailure(captureError!);
                return ProfileOperationResult.Fail(ProfileOperationStatus.InvalidInput, captureError);
            }

            try
            {
                lock (_saveSync)
                {
                    _store.SaveProfile(capturedCurrent!);
                    _store.SaveProfile(created);
                }

                MarkCurrentVersionFlushed();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProfileFormatException)
            {
                ReportFailure(ex);
                return ProfileOperationResult.Fail(ProfileOperationStatus.PersistenceFailed, ex);
            }

            var result = await ActivateTargetProfileCoreAsync(capturedCurrent!, created, defaultId).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                try
                {
                    _store.DeleteProfile(created.Id);
                }
                catch (Exception cleanupEx) when (cleanupEx is IOException or UnauthorizedAccessException)
                {
                    _logger.LogError(cleanupEx, "Failed to clean up newly created profile '{ProfileId}' after activation failure.", created.Id);
                    var combined = result.Error is not null
                        ? new AggregateException("Profile creation failed and cleanup of the new profile file also failed.", result.Error, cleanupEx)
                        : cleanupEx;
                    ReportFailure(combined);
                    return ProfileOperationResult.Fail(result.Status, combined);
                }
            }

            return result;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public ProfileOperationResult DuplicateProfile(Guid sourceProfileId, string? newName = null)
    {
        ThrowIfDisposed();
        _lifecycleGate.Wait();
        try
        {
            ThrowIfDisposed();

            AutomationProfile? source;
            string[] existingNames;
            try
            {
                lock (_sync)
                {
                    source = sourceProfileId == _activeProfileId
                        ? _currentProfile
                        : _profiles.FirstOrDefault(p => p.Id == sourceProfileId);
                    existingNames = _profiles.Select(p => p.Name).ToArray();
                }

                source ??= _store.LoadProfile(sourceProfileId);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProfileFormatException)
            {
                ReportFailure(ex);
                return ProfileOperationResult.Fail(ProfileOperationStatus.ValidationFailed, ex);
            }

            if (source is null)
            {
                return ProfileOperationResult.Fail(ProfileOperationStatus.NotFound);
            }

            var duplicateName = newName ?? BuildCopyName(source.Name, existingNames);
            var now = _time.GetUtcNow();
            AutomationProfile copy;
            try
            {
                copy = (source with
                {
                    Id = Guid.NewGuid(),
                    Name = duplicateName,
                    CreatedUtc = now,
                    UpdatedUtc = now
                }).NormalizeAndValidate();
            }
            catch (ProfileFormatException ex)
            {
                ReportFailure(ex);
                return ProfileOperationResult.Fail(ProfileOperationStatus.ValidationFailed, ex);
            }

            try
            {
                lock (_saveSync)
                {
                    _store.SaveProfile(copy);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProfileFormatException)
            {
                ReportFailure(ex);
                return ProfileOperationResult.Fail(ProfileOperationStatus.PersistenceFailed, ex);
            }

            lock (_sync)
            {
                _profiles.Add(copy);
            }

            ProfilesChanged?.Invoke(this, EventArgs.Empty);
            return ProfileOperationResult.Ok(copy);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public ProfileOperationResult RenameProfile(Guid profileId, string newName)
    {
        ThrowIfDisposed();
        _lifecycleGate.Wait();
        try
        {
            ThrowIfDisposed();

            AutomationProfile updated;
            try
            {
                lock (_saveSync)
                {
                    AutomationProfile? existing;
                    lock (_sync)
                    {
                        existing = profileId == _activeProfileId
                            ? _currentProfile
                            : _profiles.FirstOrDefault(p => p.Id == profileId);
                    }

                    if (existing is null)
                    {
                        return ProfileOperationResult.Fail(ProfileOperationStatus.NotFound);
                    }

                    updated = (existing with
                    {
                        Name = newName,
                        UpdatedUtc = _time.GetUtcNow()
                    }).NormalizeAndValidate();

                    _store.SaveProfile(updated);

                    lock (_sync)
                    {
                        ReplaceProfileInList(updated);
                        if (_activeProfileId == updated.Id)
                        {
                            _currentProfile = updated;
                        }
                    }
                }
            }
            catch (ProfileFormatException ex)
            {
                ReportFailure(ex);
                return ProfileOperationResult.Fail(ProfileOperationStatus.ValidationFailed, ex);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ReportFailure(ex);
                return ProfileOperationResult.Fail(ProfileOperationStatus.PersistenceFailed, ex);
            }

            ProfilesChanged?.Invoke(this, EventArgs.Empty);
            return ProfileOperationResult.Ok(updated);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task<ProfileOperationResult> DeleteProfileAsync(Guid profileId)
    {
        ThrowIfDisposed();
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();

            using var reservation = _gate.TryReserveTransition(() => _releasers.Any(r => r.HasHeldInputs));
            if (reservation is null)
            {
                return ProfileOperationResult.Fail(ProfileOperationStatus.Busy);
            }

            try
            {
                await FlushAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                ReportFailure(ex);
                return ProfileOperationResult.Fail(ProfileOperationStatus.PersistenceFailed, ex);
            }

            AutomationProfile? target;
            AutomationProfile previous;
            Guid activeId;
            Guid defaultId;
            List<AutomationProfile> others;

            lock (_sync)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                target = _profiles.FirstOrDefault(p => p.Id == profileId);
                if (target is null)
                {
                    return ProfileOperationResult.Fail(ProfileOperationStatus.NotFound);
                }

                if (_profiles.Count <= 1)
                {
                    return ProfileOperationResult.Fail(ProfileOperationStatus.CannotDeleteLastProfile);
                }

                previous = _currentProfile;
                activeId = _activeProfileId;
                defaultId = _defaultProfileId;
                others = _profiles.Where(p => p.Id != profileId).ToList();
            }

            var nextDefaultId = defaultId == profileId ? others[0].Id : defaultId;
            var nextActiveProfile = activeId == profileId
                ? others.FirstOrDefault(p => p.Id == nextDefaultId) ?? others[0]
                : null;

            var indexUpdated = false;
            var viewModelsHydrated = false;

            if (nextActiveProfile is not null)
            {
                lock (_sync)
                {
                    _suppressAutoSave = true;
                }

                try
                {
                    try
                    {
                        await HydrateViewModelsAsync(nextActiveProfile).ConfigureAwait(false);
                        viewModelsHydrated = true;
                    }
                    catch (Exception ex)
                    {
                        var combined = await TryRollbackHydrationAsync(previous, ex).ConfigureAwait(false);
                        ReportFailure(combined);
                        return ProfileOperationResult.Fail(ProfileOperationStatus.HydrationFailed, combined);
                    }

                    try
                    {
                        _store.SaveIndex(new ProfileIndex
                        {
                            ActiveProfileId = nextActiveProfile.Id,
                            DefaultProfileId = nextDefaultId
                        });
                        indexUpdated = true;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProfileFormatException)
                    {
                        var combined = await TryRollbackHydrationAsync(previous, ex).ConfigureAwait(false);
                        ReportFailure(combined);
                        return ProfileOperationResult.Fail(ProfileOperationStatus.PersistenceFailed, combined);
                    }

                    try
                    {
                        _store.DeleteProfile(profileId);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        var combined = await RollbackDeleteFailureAsync(ex, activeId, defaultId, indexUpdated, viewModelsHydrated ? previous : null).ConfigureAwait(false);
                        ReportFailure(combined);
                        return ProfileOperationResult.Fail(ProfileOperationStatus.PersistenceFailed, combined);
                    }
                }
                finally
                {
                    lock (_sync)
                    {
                        _suppressAutoSave = false;
                    }
                }
            }
            else
            {
                if (defaultId == profileId)
                {
                    try
                    {
                        _store.SaveIndex(new ProfileIndex
                        {
                            ActiveProfileId = activeId,
                            DefaultProfileId = nextDefaultId
                        });
                        indexUpdated = true;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProfileFormatException)
                    {
                        ReportFailure(ex);
                        return ProfileOperationResult.Fail(ProfileOperationStatus.PersistenceFailed, ex);
                    }
                }

                try
                {
                    _store.DeleteProfile(profileId);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    var combined = await RollbackDeleteFailureAsync(ex, activeId, defaultId, indexUpdated, null).ConfigureAwait(false);
                    ReportFailure(combined);
                    return ProfileOperationResult.Fail(ProfileOperationStatus.PersistenceFailed, combined);
                }
            }

            lock (_sync)
            {
                _profiles.RemoveAll(p => p.Id == profileId);
                _defaultProfileId = nextDefaultId;
                if (nextActiveProfile is not null)
                {
                    _activeProfileId = nextActiveProfile.Id;
                    _currentProfile = nextActiveProfile;
                }

                _lastError = null;
            }

            ProfilesChanged?.Invoke(this, EventArgs.Empty);
            return ProfileOperationResult.Ok(nextActiveProfile ?? CurrentProfile);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public ProfileOperationResult SetDefaultProfile(Guid profileId)
    {
        ThrowIfDisposed();
        _lifecycleGate.Wait();
        try
        {
            ThrowIfDisposed();

            Guid activeId;
            AutomationProfile? target;
            lock (_sync)
            {
                target = _profiles.FirstOrDefault(p => p.Id == profileId);
                if (target is null)
                {
                    return ProfileOperationResult.Fail(ProfileOperationStatus.NotFound);
                }

                activeId = _activeProfileId;
            }

            try
            {
                _store.SaveIndex(new ProfileIndex
                {
                    ActiveProfileId = activeId,
                    DefaultProfileId = profileId
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProfileFormatException)
            {
                ReportFailure(ex);
                return ProfileOperationResult.Fail(ProfileOperationStatus.PersistenceFailed, ex);
            }

            lock (_sync)
            {
                _defaultProfileId = profileId;
            }

            ProfilesChanged?.Invoke(this, EventArgs.Empty);
            return ProfileOperationResult.Ok(target);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public ProfileOperationResult ImportProfile(string json)
    {
        ThrowIfDisposed();

        AutomationProfile imported;
        try
        {
            var parsed = ProfileSerializer.Deserialize(json);
            var now = _time.GetUtcNow();
            imported = (parsed with
            {
                Id = Guid.NewGuid(),
                CreatedUtc = now,
                UpdatedUtc = now
            }).NormalizeAndValidate();
        }
        catch (Exception ex) when (ex is ProfileFormatException or ArgumentNullException)
        {
            ReportFailure(ex);
            return ProfileOperationResult.Fail(ProfileOperationStatus.ValidationFailed, ex);
        }

        _lifecycleGate.Wait();
        try
        {
            ThrowIfDisposed();

            try
            {
                lock (_saveSync)
                {
                    _store.SaveProfile(imported);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProfileFormatException)
            {
                ReportFailure(ex);
                return ProfileOperationResult.Fail(ProfileOperationStatus.PersistenceFailed, ex);
            }

            lock (_sync)
            {
                _profiles.Add(imported);
            }

            ProfilesChanged?.Invoke(this, EventArgs.Empty);
            return ProfileOperationResult.Ok(imported);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public ProfileOperationResult<string> ExportProfile(Guid profileId)
    {
        AutomationProfile? profile;
        lock (_sync)
        {
            profile = profileId == _activeProfileId
                ? _currentProfile
                : _profiles.FirstOrDefault(p => p.Id == profileId);
        }

        if (profile is null)
        {
            return new ProfileOperationResult<string>(false, ProfileOperationStatus.NotFound);
        }

        try
        {
            var json = ProfileSerializer.Serialize(profile);
            return new ProfileOperationResult<string>(true, ProfileOperationStatus.Succeeded, json);
        }
        catch (ProfileFormatException ex)
        {
            ReportFailure(ex);
            return new ProfileOperationResult<string>(false, ProfileOperationStatus.ValidationFailed, Error: ex);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_subscribed)
            {
                _dashboard.SettingsChanged -= OnProfileSettingsEdited;
                _advanced.SettingsChanged -= OnProfileSettingsEdited;
                _subscribed = false;
            }
        }
    }

    private void OnProfileSettingsEdited(object? sender, EventArgs e)
    {
        AutomationProfile basis;
        lock (_sync)
        {
            if (_disposed || _suppressAutoSave)
            {
                return;
            }

            basis = _currentProfile;
        }

        if (!TryCaptureFromViewModels(basis, out var captured, out _))
        {
            return;
        }

        lock (_sync)
        {
            if (_disposed || _suppressAutoSave)
            {
                return;
            }

            if (_currentProfile.Id != basis.Id)
            {
                return;
            }

            var updated = (_currentProfile with
            {
                UpdatedUtc = captured!.UpdatedUtc,
                Basic = captured.Basic,
                Advanced = captured.Advanced
            }).NormalizeAndValidate();

            _currentProfile = updated;
            ReplaceProfileInList(updated);
            _desiredVersion++;
            _flushException = null;

            if (_activeSaveTask.IsCompleted)
            {
                _activeSaveTask = Task.Run(FlushLoopAsync);
            }
        }
    }

    private void FlushLoopAsync()
    {
        while (true)
        {
            try
            {
                lock (_saveSync)
                {
                    AutomationProfile snapshot;
                    long targetVersion;

                    lock (_sync)
                    {
                        if (_savedVersion >= _desiredVersion)
                        {
                            return;
                        }

                        snapshot = _currentProfile;
                        targetVersion = _desiredVersion;
                    }

                    _store.SaveProfile(snapshot);
                    lock (_sync)
                    {
                        if (targetVersion > _savedVersion)
                        {
                            _savedVersion = targetVersion;
                        }

                        _flushException = null;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to persist active profile during auto-save.");
                lock (_sync)
                {
                    _lastError = ex;
                    _flushException = ex;
                }

                OperationFailed?.Invoke(this, ex);
                return;
            }
        }
    }

    private async Task<ProfileOperationResult> ActivateTargetProfileCoreAsync(
        AutomationProfile capturedCurrent,
        AutomationProfile targetProfile,
        Guid defaultId)
    {
        lock (_sync)
        {
            _suppressAutoSave = true;
        }

        try
        {
            try
            {
                await HydrateViewModelsAsync(targetProfile).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                var combined = await TryRollbackHydrationAsync(capturedCurrent, ex).ConfigureAwait(false);
                ReportFailure(combined);
                return ProfileOperationResult.Fail(ProfileOperationStatus.HydrationFailed, combined);
            }

            try
            {
                _store.SaveIndex(new ProfileIndex
                {
                    ActiveProfileId = targetProfile.Id,
                    DefaultProfileId = defaultId
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProfileFormatException)
            {
                var combined = await TryRollbackHydrationAsync(capturedCurrent, ex).ConfigureAwait(false);
                ReportFailure(combined);
                return ProfileOperationResult.Fail(ProfileOperationStatus.PersistenceFailed, combined);
            }

            lock (_sync)
            {
                ReplaceProfileInList(capturedCurrent);
                ReplaceProfileInList(targetProfile);
                _currentProfile = targetProfile;
                _activeProfileId = targetProfile.Id;
                _lastError = null;
                _flushException = null;
                _savedVersion = _desiredVersion;
            }
        }
        finally
        {
            lock (_sync)
            {
                _suppressAutoSave = false;
            }
        }

        ProfilesChanged?.Invoke(this, EventArgs.Empty);
        return ProfileOperationResult.Ok(targetProfile);
    }

    private async Task<Exception> RollbackDeleteFailureAsync(
        Exception primaryException,
        Guid previousActiveId,
        Guid previousDefaultId,
        bool indexUpdated,
        AutomationProfile? previousHydration)
    {
        var failures = new List<Exception> { primaryException };

        if (indexUpdated)
        {
            try
            {
                _store.SaveIndex(new ProfileIndex
                {
                    ActiveProfileId = previousActiveId,
                    DefaultProfileId = previousDefaultId
                });
            }
            catch (Exception indexRollbackEx)
            {
                _logger.LogError(indexRollbackEx, "Failed to restore profile index after DeleteProfile failure.");
                failures.Add(indexRollbackEx);
            }
        }

        if (previousHydration is not null)
        {
            try
            {
                await HydrateViewModelsAsync(previousHydration).ConfigureAwait(false);
            }
            catch (Exception hydrationRollbackEx)
            {
                _logger.LogError(hydrationRollbackEx, "Failed to restore ViewModel hydration after DeleteProfile failure.");
                failures.Add(hydrationRollbackEx);
            }
        }

        return failures.Count == 1
            ? primaryException
            : new AggregateException("Profile deletion failed and rollback also encountered errors.", failures);
    }

    private void ThrowIfDisposed()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
        }
    }

    private bool TryCaptureFromViewModels(
        AutomationProfile basis,
        out AutomationProfile? captured,
        out Exception? error)
    {
        captured = null;
        error = null;

        if (!_dashboard.TryCaptureProfileSettings(out var basic) || basic is null)
        {
            error = new ProfileFormatException("Dashboard click settings are currently invalid.");
            return false;
        }

        if (!_advanced.TryCaptureProfileSettings(out var advanced) || advanced is null)
        {
            error = new ProfileFormatException("Advanced sequence settings are currently invalid.");
            return false;
        }

        try
        {
            captured = (basis with
            {
                UpdatedUtc = _time.GetUtcNow(),
                Basic = basic,
                Advanced = advanced
            }).NormalizeAndValidate();
            return true;
        }
        catch (ProfileFormatException ex)
        {
            error = ex;
            return false;
        }
    }

    private void HydrateViewModels(AutomationProfile profile)
    {
        _dashboard.ApplyProfileSettings(profile.Basic);
        _advanced.ApplyProfileSettings(profile.Advanced);
    }

    private Task HydrateViewModelsAsync(AutomationProfile profile) =>
        RunOnUiContextAsync(() => HydrateViewModels(profile));

    private async Task<Exception> TryRollbackHydrationAsync(AutomationProfile previous, Exception primaryException)
    {
        try
        {
            await HydrateViewModelsAsync(previous).ConfigureAwait(false);
            return primaryException;
        }
        catch (Exception rollbackEx)
        {
            _logger.LogError(rollbackEx, "Rollback of ViewModel hydration to profile '{ProfileId}' also failed.", previous.Id);
            return new AggregateException("Profile transition failed and rollback also failed.", primaryException, rollbackEx);
        }
    }

    private Task RunOnUiContextAsync(Action action)
    {
        if (_uiContext is null || SynchronizationContext.Current == _uiContext)
        {
            action();
            return Task.CompletedTask;
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _uiContext.Post(_ =>
        {
            try
            {
                action();
                tcs.SetResult();
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        }, null);
        return tcs.Task;
    }

    private void MarkCurrentVersionFlushed()
    {
        lock (_sync)
        {
            _savedVersion = _desiredVersion;
            _flushException = null;
        }
    }

    private void ReplaceProfileInList(AutomationProfile updated)
    {
        var index = _profiles.FindIndex(p => p.Id == updated.Id);
        if (index >= 0)
        {
            _profiles[index] = updated;
        }
        else
        {
            _profiles.Add(updated);
        }
    }

    private void ReportFailure(Exception ex)
    {
        _logger.LogError(ex, "Profile operation failed.");
        lock (_sync)
        {
            _lastError = ex;
        }

        OperationFailed?.Invoke(this, ex);
    }

    internal static string BuildCopyName(string baseName, IEnumerable<string>? existingNames = null)
    {
        var taken = new HashSet<string>(
            (existingNames ?? Array.Empty<string>()).Select(n => n.Trim()),
            StringComparer.OrdinalIgnoreCase);

        var trimmed = (baseName ?? string.Empty).Trim();

        for (var copyNumber = 1; ; copyNumber++)
        {
            var suffix = copyNumber == 1 ? " (Copy)" : $" (Copy {copyNumber})";
            var maxBase = AutomationProfile.MaxNameLength - suffix.Length;
            var prefix = trimmed.Length > maxBase
                ? trimmed[..Math.Max(0, maxBase)].TrimEnd()
                : trimmed;

            var candidate = prefix.Length == 0
                ? suffix.TrimStart()
                : $"{prefix}{suffix}";

            if (!taken.Contains(candidate))
            {
                return candidate;
            }
        }
    }
}

public sealed record ProfileOperationResult<T>(
    bool Succeeded,
    ProfileOperationStatus Status,
    T? Value = default,
    Exception? Error = null);
