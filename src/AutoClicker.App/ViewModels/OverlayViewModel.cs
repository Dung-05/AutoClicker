using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using AutoClicker.App.Services;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Settings;

namespace AutoClicker.App.ViewModels;

public enum OverlayMode
{
    AutoClicker,
    Macro
}

/// <summary>
/// Compact Overlay ViewModel sharing authoritative state and commands with
/// <see cref="DashboardViewModel"/>, <see cref="MacroRecorderViewModel"/>,
/// <see cref="IAutomationSessionGate"/>, and <see cref="ProfileCoordinator"/>.
/// </summary>
public sealed class OverlayViewModel : ObservableObject, IDisposable
{
    private readonly ILocalizationService _localization;
    private readonly ApplicationSettingsCoordinator _settingsCoordinator;
    private readonly DashboardViewModel _dashboard;
    private readonly MacroRecorderViewModel _macroRecorder;
    private readonly IAutomationController _automationController;
    private readonly IAutomationSessionGate _sessionGate;
    private readonly ProfileCoordinator? _profileCoordinator;
    private readonly ISequenceEngine? _sequenceEngine;
    private readonly IHotkeyManager? _hotkeys;
    private readonly SynchronizationContext? _context;

    private readonly RelayCommand _autoClickStartCommand;
    private readonly RelayCommand _autoClickPauseResumeCommand;
    private readonly RelayCommand _autoClickStopCommand;
    private readonly RelayCommand _macroPlayCommand;
    private readonly RelayCommand _macroPauseResumeCommand;
    private readonly RelayCommand _macroStopCommand;
    private readonly RelayCommand _recordToggleCommand;
    private readonly RelayCommand _recordPauseResumeCommand;
    private readonly RelayCommand _saveRecordingCommand;
    private readonly RelayCommand _discardRecordingCommand;
    private readonly RelayCommand _miniPrimaryCommand;
    private readonly RelayCommand _miniStopCommand;

    private OverlayMode _selectedMode = OverlayMode.AutoClicker;
    private bool _alwaysOnTop;
    private double _opacity;
    private bool _miniMode;
    private bool _isVisible;
    private bool _disposed;

    public OverlayViewModel(
        ILocalizationService localization,
        ApplicationSettingsCoordinator settingsCoordinator,
        DashboardViewModel dashboard,
        MacroRecorderViewModel macroRecorder,
        IAutomationController automationController,
        IAutomationSessionGate sessionGate,
        ProfileCoordinator? profileCoordinator = null,
        ISequenceEngine? sequenceEngine = null,
        SynchronizationContext? context = null,
        IHotkeyManager? hotkeys = null)
    {
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _settingsCoordinator = settingsCoordinator ?? throw new ArgumentNullException(nameof(settingsCoordinator));
        _dashboard = dashboard ?? throw new ArgumentNullException(nameof(dashboard));
        _macroRecorder = macroRecorder ?? throw new ArgumentNullException(nameof(macroRecorder));
        _automationController = automationController ?? throw new ArgumentNullException(nameof(automationController));
        _sessionGate = sessionGate ?? throw new ArgumentNullException(nameof(sessionGate));
        _profileCoordinator = profileCoordinator;
        _sequenceEngine = sequenceEngine;
        _hotkeys = hotkeys;
        _context = context;

        var overlay = _settingsCoordinator.CurrentSettings.Overlay;
        _alwaysOnTop = overlay.AlwaysOnTop;
        _opacity = overlay.Opacity;
        _miniMode = overlay.MiniMode;

        HideCommand = new RelayCommand(() => HideRequested?.Invoke(this, EventArgs.Empty));
        ToggleAlwaysOnTopCommand = new RelayCommand(() => AlwaysOnTop = !AlwaysOnTop);
        ToggleMiniModeCommand = new RelayCommand(() => MiniMode = !MiniMode);
        SelectAutoClickerModeCommand = new RelayCommand(() => SelectedMode = OverlayMode.AutoClicker);
        SelectMacroModeCommand = new RelayCommand(() => SelectedMode = OverlayMode.Macro);

        _autoClickStartCommand = new RelayCommand(
            () => _dashboard.StartCommand.Execute(null),
            () => !_sessionGate.IsBusy && !_sessionGate.IsRecording && _dashboard.StartCommand.CanExecute(null));
        _autoClickPauseResumeCommand = new RelayCommand(
            ExecuteAutoClickPauseResume,
            () => _dashboard.PauseCommand.CanExecute(null) || _dashboard.ResumeCommand.CanExecute(null));
        _autoClickStopCommand = new RelayCommand(
            () => _dashboard.StopCommand.Execute(null),
            () => _dashboard.StopCommand.CanExecute(null));

        _macroPlayCommand = new RelayCommand(
            () => _macroRecorder.PlayCommand.Execute(null),
            () => !_sessionGate.IsBusy && !_sessionGate.IsRecording && _macroRecorder.PlayCommand.CanExecute(null));
        _macroPauseResumeCommand = new RelayCommand(
            ExecuteMacroPauseResume,
            () => _macroRecorder.PausePlaybackCommand.CanExecute(null) || _macroRecorder.ResumePlaybackCommand.CanExecute(null));
        _macroStopCommand = new RelayCommand(
            () => _macroRecorder.StopPlaybackCommand.Execute(null),
            () => _macroRecorder.StopPlaybackCommand.CanExecute(null));

        _recordToggleCommand = new RelayCommand(
            ExecuteRecordToggle,
            () => _macroRecorder.StopRecordingCommand.CanExecute(null)
                || (!_sessionGate.IsBusy && !_sessionGate.IsRecording && _macroRecorder.StartRecordingCommand.CanExecute(null)));
        _recordPauseResumeCommand = new RelayCommand(
            ExecuteRecordPauseResume,
            () => _macroRecorder.PauseRecordingCommand.CanExecute(null) || _macroRecorder.ResumeRecordingCommand.CanExecute(null));

        _saveRecordingCommand = new RelayCommand(
            () => _macroRecorder.Library.SaveMacroCommand.Execute(null),
            () => _macroRecorder.HasUnsavedRecording && _macroRecorder.Library.SaveMacroCommand.CanExecute(null));
        _discardRecordingCommand = new RelayCommand(
            () => _macroRecorder.DiscardLatestRecording(),
            () => _macroRecorder.HasUnsavedRecording);
        _miniPrimaryCommand = new RelayCommand(ExecuteMiniPrimary, CanExecuteMiniPrimary);
        _miniStopCommand = new RelayCommand(
            () => _ = _automationController.EmergencyStopAsync(),
            () => _sessionGate.HasActiveSession || _sessionGate.IsRecording || _dashboard.IsSessionActive || _macroRecorder.IsRecordingActive || _macroRecorder.IsPlaybackActive);

        _localization.LanguageChanged += OnLanguageChanged;
        _settingsCoordinator.OverlaySettingsChanged += OnOverlaySettingsChanged;
        _dashboard.PropertyChanged += OnDependencyPropertyChanged;
        _macroRecorder.PropertyChanged += OnDependencyPropertyChanged;
        _macroRecorder.Macros.CollectionChanged += OnMacrosCollectionChanged;
        _sessionGate.BusyChanged += OnCrossThreadChanged;
        _automationController.NoticePublished += OnNoticePublished;
        if (_profileCoordinator is not null)
        {
            _profileCoordinator.ProfilesChanged += OnCrossThreadChanged;
        }

        if (_sequenceEngine is not null)
        {
            _sequenceEngine.StateChanged += OnCrossThreadChanged;
        }

        if (_hotkeys is not null)
        {
            _hotkeys.Changed += OnHotkeysChanged;
        }
    }

    public event EventHandler? HideRequested;

    public ICommand HideCommand { get; }

    public ICommand ToggleAlwaysOnTopCommand { get; }

    public ICommand ToggleMiniModeCommand { get; }

    public ICommand SelectAutoClickerModeCommand { get; }

    public ICommand SelectMacroModeCommand { get; }

    public ICommand AutoClickStartCommand => _autoClickStartCommand;

    public ICommand AutoClickPauseResumeCommand => _autoClickPauseResumeCommand;

    public ICommand AutoClickStopCommand => _autoClickStopCommand;

    public ICommand MacroPlayCommand => _macroPlayCommand;

    public ICommand MacroPauseResumeCommand => _macroPauseResumeCommand;

    public ICommand MacroStopCommand => _macroStopCommand;

    public ICommand RecordToggleCommand => _recordToggleCommand;

    public ICommand RecordPauseResumeCommand => _recordPauseResumeCommand;

    public ICommand SaveRecordingCommand => _saveRecordingCommand;

    public ICommand DiscardRecordingCommand => _discardRecordingCommand;

    public ICommand MiniPrimaryCommand => _miniPrimaryCommand;

    public ICommand MiniStopCommand => _miniStopCommand;

    public string this[string key] => _localization.GetString(key);

    public string Title => _localization.GetString("Application.Title");

    public OverlayMode SelectedMode
    {
        get => _selectedMode;
        set
        {
            if (SetProperty(ref _selectedMode, value))
            {
                OnPropertyChanged(nameof(IsAutoClickerMode));
                OnPropertyChanged(nameof(IsMacroMode));
            }
        }
    }

    public bool IsAutoClickerMode => _selectedMode == OverlayMode.AutoClicker;

    public bool IsMacroMode => _selectedMode == OverlayMode.Macro;

    public bool AlwaysOnTop
    {
        get => _alwaysOnTop;
        set
        {
            if (SetProperty(ref _alwaysOnTop, value))
            {
                _settingsCoordinator.UpdateOverlay(o => o with { AlwaysOnTop = value });
            }
        }
    }

    public double Opacity
    {
        get => _opacity;
        set
        {
            var clamped = Math.Clamp(value, OverlaySettings.MinOpacity, OverlaySettings.MaxOpacity);
            if (SetProperty(ref _opacity, clamped))
            {
                OnPropertyChanged(nameof(OpacityPercentText));
                _settingsCoordinator.UpdateOverlay(o => o with { Opacity = clamped });
            }
        }
    }

    public double MinOpacity => OverlaySettings.MinOpacity;

    public double MaxOpacity => OverlaySettings.MaxOpacity;

    public string OpacityPercentText => $"{Math.Round(_opacity * 100):0}%";

    public bool MiniMode
    {
        get => _miniMode;
        set
        {
            if (SetProperty(ref _miniMode, value))
            {
                OnPropertyChanged(nameof(IsNormalMode));
                _settingsCoordinator.UpdateOverlay(o => o with { MiniMode = value });
            }
        }
    }

    public bool IsNormalMode => !_miniMode;

    public string MiniPrimaryLabel => ComputeMiniPrimaryLabel();

    public bool IsVisible
    {
        get => _isVisible;
        internal set => SetProperty(ref _isVisible, value);
    }

    public string ActiveProfileName => _profileCoordinator?.CurrentProfile.Name ?? string.Empty;

    public bool HasActiveProfile => !string.IsNullOrEmpty(ActiveProfileName);

    public ObservableCollection<MacroOptionViewModel> Macros => _macroRecorder.Macros;

    public MacroOptionViewModel? SelectedMacro
    {
        get => _macroRecorder.SelectedMacro;
        set
        {
            if (!ReferenceEquals(_macroRecorder.SelectedMacro, value))
            {
                _macroRecorder.SelectedMacro = value;
                OnPropertyChanged();
                RefreshCommandStates();
            }
        }
    }

    public bool HasMacros => _macroRecorder.Macros.Count > 0;

    public bool HasUnsavedRecording => _macroRecorder.HasUnsavedRecording;

    public bool IsRecordingActive => _macroRecorder.IsRecordingActive;

    public bool IsPlaybackActive => _macroRecorder.IsPlaybackActive;

    public bool IsClickingActive => _dashboard.IsSessionActive;

    public string StatusText => ComputeStatusText();

    public string StatusDetailText => ComputeStatusDetailText();

    public string AutoClickPauseResumeLabel => _dashboard.ResumeCommand.CanExecute(null)
        ? _localization.GetString("Overlay.Action.Resume")
        : _localization.GetString("Overlay.Action.Pause");

    public string MacroPauseResumeLabel => _macroRecorder.ResumePlaybackCommand.CanExecute(null)
        ? _localization.GetString("Overlay.Action.Resume")
        : _localization.GetString("Overlay.Action.Pause");

    public string RecordToggleLabel => _macroRecorder.IsRecordingActive
        ? _localization.GetString("Overlay.Action.StopRecord")
        : _localization.GetString("Overlay.Action.Record");

    public string RecordPauseResumeLabel => _macroRecorder.ResumeRecordingCommand.CanExecute(null)
        ? _localization.GetString("Overlay.Action.Resume")
        : _localization.GetString("Overlay.Action.Pause");

    public string AutoClickStartHotkeyText => FormatHotkey(HotkeyAction.StartStop);
    public string AutoClickPauseResumeHotkeyText => FormatHotkey(HotkeyAction.PauseResume);
    public string MacroPlayStopHotkeyText => FormatHotkey(HotkeyAction.MacroPlaybackStartStop);
    public string MacroPauseResumeHotkeyText => FormatHotkey(HotkeyAction.MacroPlaybackPauseResume);
    public string RecordHotkeyText => FormatHotkey(HotkeyAction.MacroRecordingToggle);
    public string ToggleOverlayHotkeyText => FormatHotkey(HotkeyAction.OverlayShowHide);

    public string UnsavedRecordingText => _macroRecorder.HasUnsavedRecording
        ? string.Format(
            CultureInfo.CurrentCulture,
            _localization.GetString("Overlay.Recording.Unsaved"),
            _macroRecorder.ActionCountText)
        : string.Empty;

    internal void SyncFromSettings(OverlaySettings settings)
    {
        SetProperty(ref _alwaysOnTop, settings.AlwaysOnTop, nameof(AlwaysOnTop));
        if (SetProperty(ref _opacity, settings.Opacity, nameof(Opacity)))
        {
            OnPropertyChanged(nameof(OpacityPercentText));
        }

        if (SetProperty(ref _miniMode, settings.MiniMode, nameof(MiniMode)))
        {
            OnPropertyChanged(nameof(IsNormalMode));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _localization.LanguageChanged -= OnLanguageChanged;
        _settingsCoordinator.OverlaySettingsChanged -= OnOverlaySettingsChanged;
        _dashboard.PropertyChanged -= OnDependencyPropertyChanged;
        _macroRecorder.PropertyChanged -= OnDependencyPropertyChanged;
        _macroRecorder.Macros.CollectionChanged -= OnMacrosCollectionChanged;
        _sessionGate.BusyChanged -= OnCrossThreadChanged;
        _automationController.NoticePublished -= OnNoticePublished;
        if (_profileCoordinator is not null)
        {
            _profileCoordinator.ProfilesChanged -= OnCrossThreadChanged;
        }

        if (_sequenceEngine is not null)
        {
            _sequenceEngine.StateChanged -= OnCrossThreadChanged;
        }

        if (_hotkeys is not null)
        {
            _hotkeys.Changed -= OnHotkeysChanged;
        }
    }

    private void ExecuteAutoClickPauseResume()
    {
        if (_dashboard.PauseCommand.CanExecute(null))
        {
            _dashboard.PauseCommand.Execute(null);
        }
        else if (_dashboard.ResumeCommand.CanExecute(null))
        {
            _dashboard.ResumeCommand.Execute(null);
        }
    }

    private void ExecuteMacroPauseResume()
    {
        if (_macroRecorder.PausePlaybackCommand.CanExecute(null))
        {
            _macroRecorder.PausePlaybackCommand.Execute(null);
        }
        else if (_macroRecorder.ResumePlaybackCommand.CanExecute(null))
        {
            _macroRecorder.ResumePlaybackCommand.Execute(null);
        }
    }

    private void ExecuteRecordToggle()
    {
        if (_macroRecorder.IsRecordingActive)
        {
            _macroRecorder.StopRecordingCommand.Execute(null);
        }
        else
        {
            _macroRecorder.StartRecordingCommand.Execute(null);
        }
    }

    private void ExecuteRecordPauseResume()
    {
        if (_macroRecorder.PauseRecordingCommand.CanExecute(null))
        {
            _macroRecorder.PauseRecordingCommand.Execute(null);
        }
        else if (_macroRecorder.ResumeRecordingCommand.CanExecute(null))
        {
            _macroRecorder.ResumeRecordingCommand.Execute(null);
        }
    }

    private string ComputeStatusText()
    {
        if (_automationController.IsEmergencyStopInProgress)
        {
            return _localization.GetString("Overlay.Status.Stopping");
        }

        if (_macroRecorder.IsRecordingActive)
        {
            return _macroRecorder.PauseRecordingCommand.CanExecute(null)
                ? _localization.GetString("Overlay.Status.Recording")
                : _localization.GetString("Overlay.Status.RecordingPaused");
        }

        if (_macroRecorder.IsPlaybackActive)
        {
            return _macroRecorder.PausePlaybackCommand.CanExecute(null)
                ? _localization.GetString("Overlay.Status.PlayingMacro")
                : _localization.GetString("Overlay.Status.PlaybackPaused");
        }

        if (_dashboard.IsSessionActive)
        {
            return _dashboard.PauseCommand.CanExecute(null)
                ? _localization.GetString("Overlay.Status.Clicking")
                : _localization.GetString("Overlay.Status.Paused");
        }

        if (_sequenceEngine is not null)
        {
            if (_sequenceEngine.State is AutomationState.Running or AutomationState.Waiting)
            {
                return _localization.GetString("Overlay.Status.Clicking");
            }

            if (_sequenceEngine.State == AutomationState.Paused)
            {
                return _localization.GetString("Overlay.Status.Paused");
            }
        }

        return _localization.GetString("Overlay.Status.Ready");
    }

    private string ComputeStatusDetailText()
    {
        if (_macroRecorder.IsRecordingActive)
        {
            return $"{_macroRecorder.DurationText} · {_macroRecorder.ActionCountText}";
        }

        if (_macroRecorder.IsPlaybackActive)
        {
            return _macroRecorder.ProgressText;
        }

        if (_dashboard.IsSessionActive)
        {
            return $"{_dashboard.ClicksText} · {_dashboard.ElapsedText}";
        }

        return _localization.GetString("Overlay.Hint.EmergencyStop");
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => Post(() =>
    {
        OnPropertyChanged("Item[]");
        OnPropertyChanged(nameof(Title));
        RefreshAll();
    });

    private void OnOverlaySettingsChanged(object? sender, EventArgs e) =>
        Post(() => SyncFromSettings(_settingsCoordinator.CurrentSettings.Overlay));

    private void OnHotkeysChanged(object? sender, EventArgs e) => Post(() =>
    {
        OnPropertyChanged(nameof(AutoClickStartHotkeyText));
        OnPropertyChanged(nameof(AutoClickPauseResumeHotkeyText));
        OnPropertyChanged(nameof(MacroPlayStopHotkeyText));
        OnPropertyChanged(nameof(MacroPauseResumeHotkeyText));
        OnPropertyChanged(nameof(RecordHotkeyText));
        OnPropertyChanged(nameof(ToggleOverlayHotkeyText));
        OnPropertyChanged(nameof(StatusDetailText));
    });

    private string FormatHotkey(HotkeyAction action)
    {
        if (_hotkeys is null)
        {
            return string.Empty;
        }

        var entry = _hotkeys.Get(action);
        return entry.IsEnabled && entry.Binding is { } binding
            ? binding.ToString()
            : string.Empty;
    }

    private void OnDependencyPropertyChanged(object? sender, PropertyChangedEventArgs e) => RefreshAll();

    private void OnMacrosCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshAll();

    private void OnCrossThreadChanged(object? sender, EventArgs e) => Post(RefreshAll);

    private void OnNoticePublished(object? sender, AutomationNotice e) => Post(RefreshAll);

    private void RefreshAll()
    {
        if (_disposed)
        {
            return;
        }

        OnPropertyChanged(nameof(ActiveProfileName));
        OnPropertyChanged(nameof(HasActiveProfile));
        OnPropertyChanged(nameof(SelectedMacro));
        OnPropertyChanged(nameof(HasMacros));
        OnPropertyChanged(nameof(HasUnsavedRecording));
        OnPropertyChanged(nameof(IsRecordingActive));
        OnPropertyChanged(nameof(IsPlaybackActive));
        OnPropertyChanged(nameof(IsClickingActive));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusDetailText));
        OnPropertyChanged(nameof(AutoClickPauseResumeLabel));
        OnPropertyChanged(nameof(MacroPauseResumeLabel));
        OnPropertyChanged(nameof(RecordToggleLabel));
        OnPropertyChanged(nameof(RecordPauseResumeLabel));
        OnPropertyChanged(nameof(UnsavedRecordingText));
        OnPropertyChanged(nameof(MiniPrimaryLabel));
        RefreshCommandStates();
    }

    private void RefreshCommandStates()
    {
        _autoClickStartCommand.RaiseCanExecuteChanged();
        _autoClickPauseResumeCommand.RaiseCanExecuteChanged();
        _autoClickStopCommand.RaiseCanExecuteChanged();
        _macroPlayCommand.RaiseCanExecuteChanged();
        _macroPauseResumeCommand.RaiseCanExecuteChanged();
        _macroStopCommand.RaiseCanExecuteChanged();
        _recordToggleCommand.RaiseCanExecuteChanged();
        _recordPauseResumeCommand.RaiseCanExecuteChanged();
        _saveRecordingCommand.RaiseCanExecuteChanged();
        _discardRecordingCommand.RaiseCanExecuteChanged();
        _miniPrimaryCommand.RaiseCanExecuteChanged();
        _miniStopCommand.RaiseCanExecuteChanged();
    }

    private bool CanExecuteMiniPrimary()
    {
        if (_dashboard.IsSessionActive)
        {
            return _dashboard.PauseCommand.CanExecute(null) || _dashboard.ResumeCommand.CanExecute(null);
        }

        if (_macroRecorder.IsPlaybackActive)
        {
            return _macroRecorder.PausePlaybackCommand.CanExecute(null) || _macroRecorder.ResumePlaybackCommand.CanExecute(null);
        }

        if (_macroRecorder.IsRecordingActive)
        {
            return _macroRecorder.PauseRecordingCommand.CanExecute(null) || _macroRecorder.ResumeRecordingCommand.CanExecute(null);
        }

        if (_sessionGate.IsBusy || _sessionGate.IsRecording)
        {
            return false;
        }

        return IsMacroMode
            ? _macroRecorder.PlayCommand.CanExecute(null)
            : _dashboard.StartCommand.CanExecute(null);
    }

    private void ExecuteMiniPrimary()
    {
        if (_dashboard.IsSessionActive)
        {
            ExecuteAutoClickPauseResume();
        }
        else if (_macroRecorder.IsPlaybackActive)
        {
            ExecuteMacroPauseResume();
        }
        else if (_macroRecorder.IsRecordingActive)
        {
            ExecuteRecordPauseResume();
        }
        else if (!_sessionGate.IsBusy && !_sessionGate.IsRecording)
        {
            if (IsMacroMode)
            {
                if (_macroRecorder.PlayCommand.CanExecute(null))
                {
                    _macroRecorder.PlayCommand.Execute(null);
                }
            }
            else if (_dashboard.StartCommand.CanExecute(null))
            {
                _dashboard.StartCommand.Execute(null);
            }
        }
    }

    private string ComputeMiniPrimaryLabel()
    {
        if (_dashboard.IsSessionActive)
        {
            return AutoClickPauseResumeLabel;
        }

        if (_macroRecorder.IsPlaybackActive)
        {
            return MacroPauseResumeLabel;
        }

        if (_macroRecorder.IsRecordingActive)
        {
            return RecordPauseResumeLabel;
        }

        return IsMacroMode
            ? _localization.GetString("Overlay.Action.Play")
            : _localization.GetString("Overlay.Action.Start");
    }

    private void Post(Action action)
    {
        if (_disposed)
        {
            return;
        }

        if (_context is null)
        {
            action();
        }
        else
        {
            _context.Post(_ =>
            {
                if (!_disposed)
                {
                    action();
                }
            }, null);
        }
    }
}
