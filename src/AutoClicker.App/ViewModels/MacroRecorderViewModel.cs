using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using AutoClicker.App.Services;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Application.Localization;
using AutoClicker.Application.Macros;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Macros;

namespace AutoClicker.App.ViewModels;

public sealed class MacroOptionViewModel(
    MacroDocument? document,
    string label,
    Guid? id = null,
    string? name = null,
    DateTimeOffset? createdUtc = null) : ObservableObject
{
    private string _label = label;

    public Guid? Id { get; } = id;

    public MacroDocument? Document { get; } = document;

    public string Name { get; } = name ?? document?.Name ?? string.Empty;

    public DateTimeOffset? CreatedUtc { get; } = createdUtc ?? document?.CreatedUtc;

    public string Label
    {
        get => _label;
        set => SetProperty(ref _label, value);
    }

    public override string ToString() => _label;
}

public sealed class MacroRecorderViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(150);

    private readonly IMacroRecorder _recorder;
    private readonly IMacroPlayer _player;
    private readonly IMacroStore _store;
    private readonly ILocalizationService _localization;
    private readonly SynchronizationContext? _context;
    private readonly Timer _poll;
    private IHotkeyManager? _hotkeys;
    private readonly object _pollSync = new();
    private bool _polling;
    private int _disposed;

    private bool _recordMouse = true;
    private bool _recordMovement = true;
    private bool _recordKeyboard;
    private bool _keyboardAcknowledged;
    private string _moveIntervalText = "20";
    private MacroOptionViewModel? _latest;
    private MacroOptionViewModel? _selected;
    private MacroDocument? _lastSeenRecording;
    private MacroPlaybackMode _loopMode = MacroPlaybackMode.Once;
    private string _repeatCountText = "2";
    private string _speedText = "1";
    private bool _stepMode;
    private string _message = string.Empty;
    private bool _messageIsError;
    private AutomationState _lastPlayerState = AutomationState.Idle;

    public MacroRecorderViewModel(
        IMacroRecorder recorder,
        IMacroPlayer player,
        IMacroStore store,
        ILocalizationService localization,
        SynchronizationContext? context = null,
        IMacroTransferService? transfer = null,
        IPositionPicker? picker = null,
        IMacroDialogService? dialogs = null)
    {
        _recorder = recorder;
        _player = player;
        _store = store;
        _localization = localization;
        _context = context;

        Timeline = new MacroTimelineViewModel(localization, picker, OnTimelineChanged);
        Library = new MacroLibraryViewModel(
            store,
            transfer ?? new MacroTransferService(),
            dialogs ?? new MacroDialogService(),
            localization,
            getLatestRecording: () => _latest?.Document,
            clearLatestRecording: () => _latest = null,
            getTimelineDocument: () => Timeline.HasActions ? Timeline.ToDocument() : null,
            getTimelineMacroId: () => Timeline.MacroId,
            isTimelineDirty: () => Timeline.IsDirty,
            loadIntoTimeline: doc => Timeline.LoadStored(doc),
            loadNewIntoTimeline: (doc, dirty) => Timeline.LoadNew(doc, dirty),
            markTimelineSaved: saved => Timeline.MarkSaved(saved),
            syncTimelineRenamed: name => Timeline.SyncRenamed(name),
            setMessage: SetMessage,
            onChanged: savedDoc =>
            {
                if (savedDoc is not null)
                {
                    RebuildMacros(select: savedDoc, selectId: Timeline.MacroId);
                }

                RaiseAll();
            });
        LoopOptions =
        [
            new SelectableOptionViewModel<MacroPlaybackMode>(MacroPlaybackMode.Once, localization.GetString("Macro.Loop.Once")),
            new SelectableOptionViewModel<MacroPlaybackMode>(MacroPlaybackMode.Repeat, localization.GetString("Macro.Loop.Repeat")),
            new SelectableOptionViewModel<MacroPlaybackMode>(MacroPlaybackMode.Infinite, localization.GetString("Macro.Loop.Infinite"))
        ];
        Macros = [];

        StartRecordingCommand = new RelayCommand(StartRecording, () => CanStartRecording);
        PauseRecordingCommand = new RelayCommand(() => _recorder.Pause(), () => _recorder.State == RecordingState.Recording);
        ResumeRecordingCommand = new RelayCommand(ResumeRecording, () => _recorder.State == RecordingState.Paused);
        StopRecordingCommand = new RelayCommand(StopRecording, () => _recorder.State != RecordingState.Idle);
        PlayCommand = new RelayCommand(Play, () => CanPlay);
        PausePlaybackCommand = new RelayCommand(() => _player.Pause(), () => _player.State == AutomationState.Running);
        ResumePlaybackCommand = new RelayCommand(() => _player.Resume(), () => _player.State == AutomationState.Paused);
        StopPlaybackCommand = new RelayCommand(() => _player.Stop(), () => IsPlaybackActive);
        StepCommand = new RelayCommand(() => _player.Step(), () => _player.State == AutomationState.Paused);

        _recorder.StateChanged += OnRecorderChanged;
        _player.StateChanged += OnPlayerChanged;
        _store.Changed += OnStoreChanged;
        _localization.LanguageChanged += OnLanguageChanged;
        _poll = new Timer(OnPollTimer, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        RebuildMacros();
    }

    public MacroTimelineViewModel Timeline { get; }

    public MacroLibraryViewModel Library { get; }

    public ObservableCollection<SelectableOptionViewModel<MacroPlaybackMode>> LoopOptions { get; }

    public ObservableCollection<MacroOptionViewModel> Macros { get; }

    public ICommand StartRecordingCommand { get; }

    public ICommand PauseRecordingCommand { get; }

    public ICommand ResumeRecordingCommand { get; }

    public ICommand StopRecordingCommand { get; }

    public ICommand PlayCommand { get; }

    public ICommand PausePlaybackCommand { get; }

    public ICommand ResumePlaybackCommand { get; }

    public ICommand StopPlaybackCommand { get; }

    public ICommand StepCommand { get; }

    public string this[string key] => _localization.GetString(key);

    public bool RecordMouse
    {
        get => _recordMouse;
        set
        {
            if (SetProperty(ref _recordMouse, value))
            {
                if (!value)
                {
                    RecordMovement = false;
                }

                OnPropertyChanged(nameof(CanEditMovement));
                RefreshCommands();
            }
        }
    }

    public bool RecordMovement
    {
        get => _recordMovement;
        set => SetProperty(ref _recordMovement, value);
    }

    public bool CanEditMovement => _recordMouse && !IsRecordingActive;

    public bool CanEditOptions => !IsRecordingActive;

    public bool RecordKeyboard
    {
        get => _recordKeyboard;
        set
        {
            if (SetProperty(ref _recordKeyboard, value))
            {
                if (!value)
                {
                    KeyboardAcknowledged = false;
                }

                OnPropertyChanged(nameof(ShowKeyboardWarning));
                RefreshCommands();
            }
        }
    }

    public bool KeyboardAcknowledged
    {
        get => _keyboardAcknowledged;
        set
        {
            if (SetProperty(ref _keyboardAcknowledged, value))
            {
                RefreshCommands();
            }
        }
    }

    public bool ShowKeyboardWarning => _recordKeyboard;

    public string MoveIntervalText
    {
        get => _moveIntervalText;
        set => SetProperty(ref _moveIntervalText, value);
    }

    public bool IsBusy => IsRecordingActive || IsPlaybackActive;

    public MacroOptionViewModel? SelectedMacro
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value))
            {
                RefreshCommands();
            }
        }
    }

    public MacroPlaybackMode LoopMode
    {
        get => _loopMode;
        set
        {
            if (SetProperty(ref _loopMode, value))
            {
                OnPropertyChanged(nameof(IsRepeatCountEnabled));
            }
        }
    }

    public bool IsRepeatCountEnabled => _loopMode == MacroPlaybackMode.Repeat;

    public string RepeatCountText
    {
        get => _repeatCountText;
        set => SetProperty(ref _repeatCountText, value);
    }

    public string SpeedText
    {
        get => _speedText;
        set => SetProperty(ref _speedText, value);
    }

    public bool StepMode
    {
        get => _stepMode;
        set => SetProperty(ref _stepMode, value);
    }

    public string Message
    {
        get => _message;
        private set
        {
            if (SetProperty(ref _message, value))
            {
                OnPropertyChanged(nameof(HasMessage));
            }
        }
    }

    public bool HasMessage => _message.Length > 0;

    public bool MessageIsError
    {
        get => _messageIsError;
        private set => SetProperty(ref _messageIsError, value);
    }

    public bool IsRecordingActive => _recorder.State != RecordingState.Idle;

    public bool IsPlaybackActive => _player.State is AutomationState.Running or AutomationState.Paused;

    public bool HasUnsavedRecording => _latest is not null && !IsRecordingActive && !IsPlaybackActive;

    public string RecordHotkeyText => FormatHotkey(HotkeyAction.MacroRecordingToggle);
    public bool HasRecordHotkey => !string.IsNullOrEmpty(RecordHotkeyText);
    public string PlayStopHotkeyText => FormatHotkey(HotkeyAction.MacroPlaybackStartStop);
    public bool HasPlayStopHotkey => !string.IsNullOrEmpty(PlayStopHotkeyText);
    public string PauseResumeHotkeyText => FormatHotkey(HotkeyAction.MacroPlaybackPauseResume);
    public bool HasPauseResumeHotkey => !string.IsNullOrEmpty(PauseResumeHotkeyText);

    internal void AttachHotkeys(IHotkeyManager hotkeys)
    {
        ArgumentNullException.ThrowIfNull(hotkeys);
        if (_hotkeys is not null)
        {
            _hotkeys.Changed -= OnHotkeysChanged;
        }

        _hotkeys = hotkeys;
        _hotkeys.Changed += OnHotkeysChanged;
        RaiseHotkeyProperties();
    }

    public bool CanStartRecording =>
        _recorder.State == RecordingState.Idle
        && !IsPlaybackActive
        && (_recordMouse || _recordKeyboard)
        && (!_recordKeyboard || _keyboardAcknowledged);

    public bool CanPlay =>
        _recorder.State == RecordingState.Idle && !IsPlaybackActive && (Timeline.HasActions || _selected is not null);

    /// <summary>True while the global recording indicator must be visible.</summary>
    public bool IsIndicatorVisible => _recorder.State != RecordingState.Idle;

    public string IndicatorText => _recorder.State == RecordingState.Paused
        ? string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.IndicatorPaused"), FormatDuration(_recorder.Elapsed))
        : string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.Indicator"), FormatDuration(_recorder.Elapsed));

    public string StatusText => ComputeStatus();

    public string DurationText => FormatDuration(_recorder.Elapsed);

    public string ActionCountText => _recorder.ActionCount.ToString(CultureInfo.CurrentCulture);

    public string ProgressText
    {
        get
        {
            var progress = _player.Progress;
            if (progress.ActionCount == 0)
            {
                return "-";
            }

            var total = progress.TotalIterations?.ToString(CultureInfo.CurrentCulture) ?? "∞";
            return string.Format(
                CultureInfo.CurrentCulture,
                _localization.GetString("Macro.ProgressFormat"),
                progress.Iteration,
                total,
                progress.ActionIndex,
                progress.ActionCount);
        }
    }

    public double ProgressPercent
    {
        get
        {
            var progress = _player.Progress;
            if (progress.ActionCount == 0 || progress.Iteration == 0)
            {
                return 0;
            }

            var done = progress.ActionIndex / (double)progress.ActionCount;
            return progress.TotalIterations is { } total
                ? Math.Min(100, ((progress.Iteration - 1) + done) / total * 100)
                : done * 100;
        }
    }

    public string CurrentActionText => _player.Progress.Current is { } action
        ? MacroActionFormatter.Describe(action, _localization, "-")
        : "-";

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _recorder.StateChanged -= OnRecorderChanged;
        _player.StateChanged -= OnPlayerChanged;
        _store.Changed -= OnStoreChanged;
        _localization.LanguageChanged -= OnLanguageChanged;
        if (_hotkeys is not null)
        {
            _hotkeys.Changed -= OnHotkeysChanged;
        }

        lock (_pollSync)
        {
            _polling = false;
            _poll.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _poll.Dispose();
        }

        (_recorder as IDisposable)?.Dispose();
    }

    public void DiscardLatestRecording()
    {
        if (!HasUnsavedRecording)
        {
            return;
        }

        _latest = null;
        if (Timeline.MacroId is null && Timeline.IsDirty)
        {
            Timeline.LoadNew(new MacroDocument { Name = string.Empty }, dirty: false);
        }

        Message = string.Empty;
        MessageIsError = false;
        RebuildMacros();
        RaiseAll();
    }

    /// <summary>Re-reads recorder and player state; also called by the poll timer while a session is active.</summary>
    public void Refresh()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (_recorder.State == RecordingState.Idle
            && _recorder.LastRecording is { } recording
            && !ReferenceEquals(recording, _lastSeenRecording))
        {
            _lastSeenRecording = recording;
            _latest = new MacroOptionViewModel(recording, string.Empty);
            Timeline.LoadNew(recording, dirty: true);
            RebuildMacros(selectLatest: true);
            SetMessage(string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.Recorded"), recording.Actions.Count), false);
        }

        if (_player.State != _lastPlayerState)
        {
            var previous = _lastPlayerState;
            _lastPlayerState = _player.State;
            if (_player.State == AutomationState.Error && _player.LastError is { } error)
            {
                SetMessage(string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.Error.Playback"), error), true);
            }
            else if (previous != AutomationState.Idle && _player.State is AutomationState.Completed or AutomationState.Stopped)
            {
                Message = string.Empty;
            }
        }

        if (_recorder.State == RecordingState.Idle && _recorder.LastError is { } recorderError && !HasMessage)
        {
            SetMessage(string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.Error.Recording"), recorderError), true);
        }

        Timeline.IsLocked = IsBusy;
        Library.IsLocked = IsBusy;
        UpdatePolling();
        RaiseAll();
    }

    private void StartRecording()
    {
        Message = string.Empty;
        if (!int.TryParse(MoveIntervalText.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var interval)
            || interval < 1 || interval > 1000)
        {
            SetMessage(_localization.GetString("Macro.Error.Interval"), true);
            return;
        }

        try
        {
            _recorder.Start(new RecordingOptions
            {
                RecordMouse = RecordMouse,
                RecordMovement = RecordMouse && RecordMovement,
                RecordKeyboard = RecordKeyboard,
                KeyboardAcknowledged = KeyboardAcknowledged,
                MoveInterval = TimeSpan.FromMilliseconds(interval)
            });
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            SetMessage(string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.Error.Recording"), exception.Message), true);
        }

        Refresh();
    }

    private void ResumeRecording()
    {
        if (!_recorder.Resume())
        {
            SetMessage(string.Format(CultureInfo.CurrentCulture, _localization.GetString("Macro.Error.Recording"), _recorder.LastError ?? string.Empty), true);
        }

        Refresh();
    }

    private void StopRecording()
    {
        _recorder.Stop();
        Refresh();
    }

    private void Play()
    {
        var docToPlay = ResolveDocumentToPlay();

        if (docToPlay is null)
        {
            SetMessage(_localization.GetString("Macro.Error.NoMacro"), true);
            return;
        }

        if (!double.TryParse(SpeedText.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var speed)
            || speed < MacroPlaybackSettings.MinSpeed || speed > MacroPlaybackSettings.MaxSpeed)
        {
            SetMessage(_localization.GetString("Macro.Error.Speed"), true);
            return;
        }

        var count = 1;
        if (LoopMode == MacroPlaybackMode.Repeat
            && (!int.TryParse(RepeatCountText.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out count) || count < 1))
        {
            SetMessage(_localization.GetString("Macro.Error.Count"), true);
            return;
        }

        var settings = new MacroPlaybackSettings { Mode = LoopMode, Count = count, Speed = speed, StepMode = StepMode };
        try
        {
            // Playback is always an explicit user action; saved or recorded macros never start on their own.
            _ = _player.StartAsync(docToPlay, settings);
            Message = string.Empty;
        }
        catch (InvalidOperationException)
        {
            SetMessage(_localization.GetString("Macro.Error.Busy"), true);
        }
        catch (ArgumentException)
        {
            SetMessage(_localization.GetString("Macro.Error.Invalid"), true);
        }

        Refresh();
    }

    private MacroDocument? ResolveDocumentToPlay()
    {
        if (_selected is { } selected)
        {
            if (selected.Id is { } selectedId)
            {
                if (Timeline.MacroId == selectedId && Timeline.HasActions)
                {
                    return Timeline.ToDocument();
                }

                return _store.Load(selectedId)?.Document ?? selected.Document;
            }

            return Timeline.MacroId is null && Timeline.HasActions
                ? Timeline.ToDocument()
                : selected.Document;
        }

        return Timeline.HasActions ? Timeline.ToDocument() : null;
    }

    private void RebuildMacros(bool selectLatest = false, MacroDocument? select = null, Guid? selectId = null)
    {
        var previousId = _selected?.Id;
        var previous = _selected?.Document;
        Macros.Clear();
        if (_latest is not null)
        {
            _latest.Label = _localization.GetString("Macro.Latest");
            Macros.Add(_latest);
        }

        foreach (var summary in _store.ListSummaries())
        {
            Macros.Add(new MacroOptionViewModel(
                document: null,
                label: $"{summary.Name} ({summary.ActionCount})",
                id: summary.Id,
                name: summary.Name,
                createdUtc: summary.CreatedUtc));
        }

        MacroOptionViewModel? next = null;
        if (selectLatest)
        {
            next = _latest;
        }
        else if (selectId is { } targetId)
        {
            next = Macros.FirstOrDefault(option => option.Id == targetId);
        }
        else if (select is not null)
        {
            next = Macros.FirstOrDefault(option =>
                (option.Document is not null && ReferenceEquals(option.Document, select))
                || (option.Name == select.Name && option.CreatedUtc == select.CreatedUtc));
        }
        else if (previousId is { } prevId)
        {
            next = Macros.FirstOrDefault(option => option.Id == prevId);
        }
        else if (previous is not null)
        {
            next = Macros.FirstOrDefault(option =>
                (option.Document is not null && ReferenceEquals(option.Document, previous))
                || (option.Name == previous.Name && option.CreatedUtc == previous.CreatedUtc));
        }

        SelectedMacro = next ?? Macros.FirstOrDefault();
        Library.RebuildLibrary();
    }

    private void OnTimelineChanged()
    {
        OnPropertyChanged(nameof(CanPlay));
        RefreshCommands();
    }

    private string ComputeStatus()
    {
        switch (_recorder.State)
        {
            case RecordingState.Recording:
                return _localization.GetString("Macro.Status.Recording");
            case RecordingState.Paused:
                return _localization.GetString("Macro.Status.RecordingPaused");
        }

        return _player.State switch
        {
            AutomationState.Running => _localization.GetString("Macro.Status.Playing"),
            AutomationState.Paused => _localization.GetString(_player.IsStepMode ? "Macro.Status.Stepping" : "Macro.Status.PlayingPaused"),
            AutomationState.Completed => _localization.GetString("Macro.Status.Completed"),
            AutomationState.Stopped => _localization.GetString("Macro.Status.Stopped"),
            AutomationState.Error => _localization.GetString("Macro.Status.Error"),
            _ => _localization.GetString("Macro.Status.Idle")
        };
    }

    private static string FormatDuration(TimeSpan value) =>
        string.Create(CultureInfo.InvariantCulture, $"{(int)value.TotalMinutes:00}:{value.Seconds:00}.{value.Milliseconds / 100}");

    private void SetMessage(string text, bool isError)
    {
        MessageIsError = isError;
        Message = text;
    }

    private void UpdatePolling()
    {
        var active = IsRecordingActive || IsPlaybackActive;
        lock (_pollSync)
        {
            if (Volatile.Read(ref _disposed) != 0 || active == _polling)
            {
                return;
            }

            _polling = active;
            _poll.Change(active ? PollInterval : Timeout.InfiniteTimeSpan, active ? PollInterval : Timeout.InfiniteTimeSpan);
        }
    }

    private void OnPollTimer(object? state)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        Post(Refresh);
    }

    private void OnRecorderChanged(object? sender, EventArgs e) => Post(Refresh);

    private void OnPlayerChanged(object? sender, AutomationStateChangedEventArgs e) => Post(Refresh);

    private void OnStoreChanged(object? sender, EventArgs e) => Post(() => RebuildMacros());

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        foreach (var option in LoopOptions)
        {
            option.DisplayName = _localization.GetString($"Macro.Loop.{option.Value}");
        }

        if (_latest is not null)
        {
            _latest.Label = _localization.GetString("Macro.Latest");
        }

        // Messages were formatted in the previous language, so they are dropped rather than shown stale.
        SetMessage(string.Empty, false);
        Timeline.RefreshLocalization();
        OnPropertyChanged("Item[]");
        RaiseAll();
    }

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

    private void OnHotkeysChanged(object? sender, EventArgs e) => Post(RaiseHotkeyProperties);

    private void RaiseHotkeyProperties()
    {
        OnPropertyChanged(nameof(RecordHotkeyText));
        OnPropertyChanged(nameof(HasRecordHotkey));
        OnPropertyChanged(nameof(PlayStopHotkeyText));
        OnPropertyChanged(nameof(HasPlayStopHotkey));
        OnPropertyChanged(nameof(PauseResumeHotkeyText));
        OnPropertyChanged(nameof(HasPauseResumeHotkey));
    }

    private void Post(Action action)
    {
        if (Volatile.Read(ref _disposed) != 0)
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
                if (Volatile.Read(ref _disposed) == 0)
                {
                    action();
                }
            }, null);
        }
    }

    private void RaiseAll()
    {
        OnPropertyChanged(nameof(IsRecordingActive));
        OnPropertyChanged(nameof(IsPlaybackActive));
        OnPropertyChanged(nameof(HasUnsavedRecording));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanEditMovement));
        OnPropertyChanged(nameof(CanEditOptions));
        OnPropertyChanged(nameof(IsIndicatorVisible));
        OnPropertyChanged(nameof(IndicatorText));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(DurationText));
        OnPropertyChanged(nameof(ActionCountText));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(ProgressPercent));
        OnPropertyChanged(nameof(CurrentActionText));
        OnPropertyChanged(nameof(CanStartRecording));
        OnPropertyChanged(nameof(CanPlay));
        RefreshCommands();
    }

    private void RefreshCommands()
    {
        foreach (var command in new[]
                 {
                     StartRecordingCommand, PauseRecordingCommand, ResumeRecordingCommand, StopRecordingCommand,
                     PlayCommand, PausePlaybackCommand, ResumePlaybackCommand, StopPlaybackCommand, StepCommand
                 })
        {
            (command as RelayCommand)?.RaiseCanExecuteChanged();
        }

        Library.RefreshCommands();
    }
}
