using System.IO;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Application.Localization;
using AutoClicker.Application.Storage;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Settings;
using Microsoft.Extensions.Logging;

namespace AutoClicker.App.Services;

public enum SettingsPersistenceOperation
{
    Load,
    Save
}

public sealed class SettingsPersistenceErrorEventArgs(SettingsPersistenceOperation operation, Exception exception) : EventArgs
{
    public SettingsPersistenceOperation Operation { get; } = operation;

    public Exception Exception { get; } = exception;
}

public sealed record SettingsResetResult(
    bool Succeeded,
    bool HasHotkeyFailures,
    bool PersistenceFailed,
    Exception? Error = null,
    bool CriticalEmergencyStopFailure = false);

/// <summary>
/// Single authoritative coordinator for startup settings loading and serialized runtime auto-save.
/// </summary>
public sealed class ApplicationSettingsCoordinator : IDisposable
{
    private readonly ISettingsStore _store;
    private readonly IThemeService _themeService;
    private readonly ILocalizationService _localization;
    private readonly IHotkeyManager _hotkeyManager;
    private readonly ILogger<ApplicationSettingsCoordinator> _logger;
    private readonly object _sync = new();

    private ApplicationSettings _current = ApplicationSettings.CreateDefault();
    private Exception? _lastError;
    private SettingsPersistenceOperation? _lastErrorOperation;
    private long _desiredVersion;
    private long _savedVersion;
    private Task _activeSaveTask = Task.CompletedTask;
    private Task<SettingsResetResult>? _activeResetTask;
    private bool _suppressAutoSave;
    private bool _subscribed;
    private bool _disposed;

    public ApplicationSettingsCoordinator(
        ISettingsStore store,
        IThemeService themeService,
        ILocalizationService localization,
        IHotkeyManager hotkeyManager,
        ILogger<ApplicationSettingsCoordinator> logger)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _themeService = themeService ?? throw new ArgumentNullException(nameof(themeService));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _hotkeyManager = hotkeyManager ?? throw new ArgumentNullException(nameof(hotkeyManager));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public event EventHandler<SettingsPersistenceErrorEventArgs>? PersistenceFailed;

    public event EventHandler? OverlaySettingsChanged;

    public ApplicationSettings CurrentSettings
    {
        get { lock (_sync) { return _current; } }
    }

    public Exception? LastError
    {
        get { lock (_sync) { return _lastError; } }
    }

    public SettingsPersistenceOperation? LastErrorOperation
    {
        get { lock (_sync) { return _lastErrorOperation; } }
    }

    public void Initialize()
    {
        SettingsPersistenceErrorEventArgs? loadError = null;
        ApplicationSettings loaded;

        try
        {
            loaded = _store.Load().NormalizeAndValidate();
        }
        catch (SettingsFormatException ex)
        {
            _logger.LogError(ex, "Settings file at '{Path}' is invalid. Using session defaults without overwriting the file.", _store.SettingsPath);
            loadError = new SettingsPersistenceErrorEventArgs(SettingsPersistenceOperation.Load, ex);
            loaded = ApplicationSettings.CreateDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Settings file at '{Path}' could not be accessed. Using session defaults.", _store.SettingsPath);
            loadError = new SettingsPersistenceErrorEventArgs(SettingsPersistenceOperation.Load, ex);
            loaded = ApplicationSettings.CreateDefault();
        }

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _current = loaded;
            _lastError = loadError?.Exception;
            _lastErrorOperation = loadError?.Operation;
            _suppressAutoSave = true;

            if (!_subscribed)
            {
                _themeService.ThemeChanged += OnThemeChanged;
                _localization.LanguageChanged += OnLanguageChanged;
                _hotkeyManager.Changed += OnHotkeysChanged;
                _subscribed = true;
            }
        }

        try
        {
            _themeService.SetTheme(loaded.Theme);
            _localization.SetLanguage(loaded.Language);
            _hotkeyManager.Initialize(loaded);
        }
        finally
        {
            lock (_sync)
            {
                _suppressAutoSave = false;
            }
        }

        if (loadError is not null)
        {
            PersistenceFailed?.Invoke(this, loadError);
        }
    }

    public Task FlushAsync()
    {
        lock (_sync)
        {
            return _activeSaveTask;
        }
    }

    public void UpdateOverlay(Func<OverlaySettings, OverlaySettings> updater)
    {
        ArgumentNullException.ThrowIfNull(updater);
        var changed = false;
        UpdateAndScheduleSave(current =>
        {
            var nextOverlay = updater(current.Overlay).NormalizeAndValidate();
            if (nextOverlay == current.Overlay)
            {
                return current;
            }

            changed = true;
            return current with { Overlay = nextOverlay };
        });

        if (changed)
        {
            OverlaySettingsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public Task<SettingsResetResult> ResetDefaultsAsync()
    {
        Task<SettingsResetResult>? existing;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_activeResetTask is { IsCompleted: false })
            {
                return _activeResetTask;
            }

            _suppressAutoSave = true;
            _activeResetTask = existing = ResetDefaultsCoreAsync();
        }

        return existing;
    }

    private async Task<SettingsResetResult> ResetDefaultsCoreAsync()
    {
        var defaults = ApplicationSettings.CreateDefault();
        bool hasHotkeyFailures;
        bool isCriticalEmergencyFailure;

        try
        {
            _themeService.SetTheme(defaults.Theme);
            _localization.SetLanguage(defaults.Language);
            _hotkeyManager.ResetDefaults();

            var defaultEmergency = HotkeyDefaults.For(HotkeyAction.EmergencyStop);
            var entries = _hotkeyManager.Entries;
            var emergencyEntry = entries.First(e => e.Action == HotkeyAction.EmergencyStop);
            isCriticalEmergencyFailure = emergencyEntry.Status == HotkeyStatus.Failed;
            hasHotkeyFailures = entries.Any(e => e.Status == HotkeyStatus.Failed)
                || emergencyEntry.Binding != defaultEmergency;

            lock (_sync)
            {
                var appliedHotkeys = new Dictionary<HotkeyAction, HotkeySetting>(defaults.Hotkeys);
                foreach (var entry in entries)
                {
                    if (entry.Status == HotkeyStatus.Failed)
                    {
                        if (_current.Hotkeys.TryGetValue(entry.Action, out var previous))
                        {
                            appliedHotkeys[entry.Action] = previous;
                        }

                        continue;
                    }

                    appliedHotkeys[entry.Action] = new HotkeySetting(entry.Binding, entry.IsEnabled);
                }

                _current = defaults with { Hotkeys = appliedHotkeys };
                _lastError = null;
                _lastErrorOperation = null;
                _desiredVersion++;

                if (_activeSaveTask.IsCompleted)
                {
                    _activeSaveTask = Task.Run(FlushLoopAsync);
                }
            }
        }
        finally
        {
            lock (_sync)
            {
                _suppressAutoSave = false;
            }
        }

        await FlushAsync().ConfigureAwait(false);
        OverlaySettingsChanged?.Invoke(this, EventArgs.Empty);

        lock (_sync)
        {
            var persistenceFailed = _lastErrorOperation == SettingsPersistenceOperation.Save && _lastError is not null;
            var error = persistenceFailed ? _lastError : null;
            return new SettingsResetResult(
                Succeeded: !hasHotkeyFailures && !persistenceFailed,
                HasHotkeyFailures: hasHotkeyFailures,
                PersistenceFailed: persistenceFailed,
                Error: error,
                CriticalEmergencyStopFailure: isCriticalEmergencyFailure);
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
                _themeService.ThemeChanged -= OnThemeChanged;
                _localization.LanguageChanged -= OnLanguageChanged;
                _hotkeyManager.Changed -= OnHotkeysChanged;
                _subscribed = false;
            }
        }
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        UpdateAndScheduleSave(current =>
            current.Theme == _themeService.CurrentTheme
                ? current
                : current with { Theme = _themeService.CurrentTheme });
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        UpdateAndScheduleSave(current =>
            current.Language == _localization.CurrentLanguage
                ? current
                : current with { Language = _localization.CurrentLanguage });
    }

    private void OnHotkeysChanged(object? sender, EventArgs e)
    {
        var entries = _hotkeyManager.Entries;
        UpdateAndScheduleSave(current =>
        {
            var nextHotkeys = new Dictionary<HotkeyAction, HotkeySetting>(current.Hotkeys);
            foreach (var entry in entries)
            {
                if (entry.Status == HotkeyStatus.Failed)
                {
                    continue;
                }

                nextHotkeys[entry.Action] = new HotkeySetting(entry.Binding, entry.IsEnabled);
            }

            return HotkeysEqual(current.Hotkeys, nextHotkeys)
                ? current
                : current with { Hotkeys = nextHotkeys };
        });
    }

    private void UpdateAndScheduleSave(Func<ApplicationSettings, ApplicationSettings> updater)
    {
        lock (_sync)
        {
            if (_disposed || _suppressAutoSave)
            {
                return;
            }

            var next = updater(_current);
            if (ReferenceEquals(next, _current))
            {
                return;
            }

            _current = next;
            _desiredVersion++;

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
            ApplicationSettings snapshot;
            long targetVersion;

            lock (_sync)
            {
                if (_savedVersion >= _desiredVersion)
                {
                    return;
                }

                snapshot = _current;
                targetVersion = _desiredVersion;
            }

            try
            {
                _store.Save(snapshot);
                lock (_sync)
                {
                    if (targetVersion > _savedVersion)
                    {
                        _savedVersion = targetVersion;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to persist application settings to '{Path}'.", _store.SettingsPath);
                lock (_sync)
                {
                    _lastError = ex;
                    _lastErrorOperation = SettingsPersistenceOperation.Save;
                    if (targetVersion > _savedVersion)
                    {
                        _savedVersion = targetVersion;
                    }
                }

                PersistenceFailed?.Invoke(this, new SettingsPersistenceErrorEventArgs(SettingsPersistenceOperation.Save, ex));
            }
        }
    }

    private static bool HotkeysEqual(
        IReadOnlyDictionary<HotkeyAction, HotkeySetting> left,
        IReadOnlyDictionary<HotkeyAction, HotkeySetting> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        foreach (var (action, leftSetting) in left)
        {
            if (!right.TryGetValue(action, out var rightSetting) || leftSetting != rightSetting)
            {
                return false;
            }
        }

        return true;
    }
}
