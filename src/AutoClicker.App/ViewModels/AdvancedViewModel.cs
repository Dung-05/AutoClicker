using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Enums;
using AutoClicker.Core.Profiles;
using ProfileAutomationSource = AutoClicker.Core.Profiles.AutomationSource;

namespace AutoClicker.App.ViewModels;

public enum AutomationSource
{
    Sequence,
    Positions
}

/// <summary>View model of the Advanced page: sequence/positions editors, run options, preview and run control.</summary>
public sealed class AdvancedViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan DefaultRefreshInterval = TimeSpan.FromMilliseconds(100);

    private readonly ISequenceEngine _engine;
    private readonly IScreenInfo _screen;
    private readonly IAutomationSessionGate? _gate;
    private readonly ILocalizationService _localization;
    private readonly SynchronizationContext? _context;
    private readonly Timer? _timer;
    private readonly RelayCommand _startCommand;
    private readonly RelayCommand _pauseCommand;
    private readonly RelayCommand _resumeCommand;
    private readonly RelayCommand _stopCommand;

    private AutomationSource _source = AutomationSource.Sequence;
    private RepeatMode _repeat = RepeatMode.Once;
    private string _repeatCount = "5";
    private string _startHours = "0";
    private string _startMinutes = "0";
    private string _startSeconds = "0";
    private bool _stopByDuration;
    private string _stopHours = "0";
    private string _stopMinutes = "1";
    private string _stopSeconds = "0";
    private bool _stopBySequences;
    private string _stopSequences = "10";

    private AutomationState _state;
    private string? _engineError;
    private SequenceProgress _progress = SequenceProgress.Empty;
    private int _runActionCount;
    private bool _disposed;
    private bool _suppressSettingsChanged;
    private SequenceRunSettings? _settings;
    private IReadOnlyList<SequenceIssue> _issues = [];
    private List<string> _inputErrors = [];
    private string _estimatedText = string.Empty;

    public AdvancedViewModel(
        ISequenceEngine engine,
        IScreenInfo screen,
        IPositionPicker picker,
        IPositionPreview preview,
        ILocalizationService localization,
        IAutomationSessionGate? gate = null,
        SynchronizationContext? context = null,
        TimeSpan? refreshInterval = null)
    {
        _engine = engine;
        _screen = screen;
        _gate = gate;
        _localization = localization;
        _context = context;
        _state = engine.State;
        _engineError = engine.LastError;

        SequenceEditor = new StepEditorViewModel(localization, picker, preview, positionsMode: false, OnStepsChanged);
        PositionsEditor = new StepEditorViewModel(localization, picker, preview, positionsMode: true, OnStepsChanged);
        SourceOptions = [new(AutomationSource.Sequence, string.Empty), new(AutomationSource.Positions, string.Empty)];
        RepeatOptions = [new(RepeatMode.Once, string.Empty), new(RepeatMode.Count, string.Empty), new(RepeatMode.Infinite, string.Empty)];
        UpdateOptionNames();

        _startCommand = new RelayCommand(Start, () => !IsSessionActive && !IsOtherSessionActive && _settings is not null);
        _pauseCommand = new RelayCommand(() => _engine.Pause(), () => _state == AutomationState.Running);
        _resumeCommand = new RelayCommand(() => _engine.Resume(), () => _state == AutomationState.Paused);
        _stopCommand = new RelayCommand(() => _engine.Stop(), () => IsSessionActive);

        Revalidate();
        RebuildPreview();

        _engine.StateChanged += OnEngineStateChanged;
        _localization.LanguageChanged += OnLanguageChanged;
        if (_gate is not null)
        {
            _gate.BusyChanged += OnGateChanged;
        }

        var interval = refreshInterval ?? DefaultRefreshInterval;
        if (interval > TimeSpan.Zero && interval != Timeout.InfiniteTimeSpan)
        {
            _timer = new Timer(_ => Post(Tick), null, interval, interval);
        }
    }

    public StepEditorViewModel SequenceEditor { get; }

    public StepEditorViewModel PositionsEditor { get; }

    public IReadOnlyList<SelectableOptionViewModel<AutomationSource>> SourceOptions { get; }

    public IReadOnlyList<SelectableOptionViewModel<RepeatMode>> RepeatOptions { get; }

    public ObservableCollection<StepRowViewModel> PreviewRows { get; } = [];

    public StepEditorViewModel ActiveEditor => _source == AutomationSource.Sequence ? SequenceEditor : PositionsEditor;

    public ICommand StartCommand => _startCommand;

    public ICommand PauseCommand => _pauseCommand;

    public ICommand ResumeCommand => _resumeCommand;

    public ICommand StopCommand => _stopCommand;

    public string this[string key] => _localization.GetString(key);

    public AutomationSource SelectedSource
    {
        get => _source;
        set
        {
            if (SetProperty(ref _source, value))
            {
                OnPropertyChanged(nameof(ActiveEditor));
                OnStepsChanged();
            }
        }
    }

    public RepeatMode SelectedRepeat
    {
        get => _repeat;
        set
        {
            if (SetInput(ref _repeat, value))
            {
                OnPropertyChanged(nameof(IsRepeatCountVisible));
            }
        }
    }

    public bool IsRepeatCountVisible => _repeat == RepeatMode.Count;

    public string RepeatCountText
    {
        get => _repeatCount;
        set => SetInput(ref _repeatCount, value);
    }

    public string StartHours
    {
        get => _startHours;
        set => SetInput(ref _startHours, value);
    }

    public string StartMinutes
    {
        get => _startMinutes;
        set => SetInput(ref _startMinutes, value);
    }

    public string StartSeconds
    {
        get => _startSeconds;
        set => SetInput(ref _startSeconds, value);
    }

    public bool StopByDuration
    {
        get => _stopByDuration;
        set => SetInput(ref _stopByDuration, value);
    }

    public string StopHours
    {
        get => _stopHours;
        set => SetInput(ref _stopHours, value);
    }

    public string StopMinutes
    {
        get => _stopMinutes;
        set => SetInput(ref _stopMinutes, value);
    }

    public string StopSeconds
    {
        get => _stopSeconds;
        set => SetInput(ref _stopSeconds, value);
    }

    public bool StopBySequences
    {
        get => _stopBySequences;
        set => SetInput(ref _stopBySequences, value);
    }

    public string StopSequencesText
    {
        get => _stopSequences;
        set => SetInput(ref _stopSequences, value);
    }

    public event EventHandler? SettingsChanged;

    public AutomationState State => _state;

    public bool IsSessionActive => _state is AutomationState.Waiting or AutomationState.Running or AutomationState.Paused;

    public bool IsOtherSessionActive => !IsSessionActive && (_gate?.IsBusy ?? false);

    public bool CanEdit => !IsSessionActive;

    public string StateText => _localization.GetString($"State.{_state}");

    public bool HasCountdown => _state == AutomationState.Waiting;

    public string CountdownText => string.Format(
        Culture,
        _localization.GetString("Adv.Countdown"),
        FormatClock(TimeSpan.FromSeconds(Math.Ceiling(_progress.StartDelayRemaining.TotalSeconds))));

    public string ErrorText => string.Join(Environment.NewLine, DescribeErrors());

    public string WarningText => string.Join(Environment.NewLine, _issues.Where(i => i.Severity == ValidationSeverity.Warning).Select(Describe));

    public bool HasError => DescribeErrors().Any();

    public bool HasWarning => _issues.Any(i => i.Severity == ValidationSeverity.Warning);

    public string SessionErrorText => _state == AutomationState.Error
        ? string.Format(Culture, _localization.GetString("Dashboard.RunError"), _engineError)
        : string.Empty;

    public bool HasSessionError => _state == AutomationState.Error;

    public string EndReasonText => !IsSessionActive && _state != AutomationState.Idle && _progress.EndReason != SequenceEndReason.None
        ? _localization.GetString($"End.{_progress.EndReason}")
        : string.Empty;

    public bool HasEndReason => EndReasonText.Length > 0;

    public string EstimatedText => _estimatedText;

    public bool IsPreviewEmpty => PreviewRows.Count == 0;

    public string SequencesText => _progress.CompletedSequences.ToString("N0", Culture);

    public string ActionsText => _progress.ExecutedActions.ToString("N0", Culture);

    public string ClicksText => _progress.PhysicalClicks.ToString("N0", Culture);

    public string ElapsedText => FormatClock(_progress.Elapsed, includeMilliseconds: true);

    public string CurrentActionText => _progress.CurrentActionIndex is { } index && IsSessionActive
        ? string.Create(Culture, $"{index + 1} / {_runActionCount}")
        : "—";

    private CultureInfo Culture => CultureInfo.GetCultureInfo(
        _localization.CurrentLanguage == AppLanguage.Vietnamese ? "vi-VN" : "en-US");

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer?.Dispose();
        _engine.StateChanged -= OnEngineStateChanged;
        _localization.LanguageChanged -= OnLanguageChanged;
        if (_gate is not null)
        {
            _gate.BusyChanged -= OnGateChanged;
        }
    }

    private void Start()
    {
        // The settings object holds an immutable copy of the steps, so later editor changes cannot affect this run.
        if (_settings is not { } settings)
        {
            return;
        }

        _runActionCount = settings.Sequence.Actions.Count;
        try
        {
            _ = _engine.StartAsync(settings);
        }
        catch (InvalidOperationException)
        {
            SyncEngineState();
        }
    }

    private void OnStepsChanged()
    {
        RebuildPreview();
        Revalidate();
        if (!_suppressSettingsChanged)
        {
            SettingsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void RebuildPreview()
    {
        var steps = ActiveEditor.Steps;
        PreviewRows.Clear();
        for (var i = 0; i < steps.Count; i++)
        {
            PreviewRows.Add(new StepRowViewModel(i + 1, steps[i], _localization));
        }

        var estimate = new ClickSequence(steps).EstimatedPassDuration;
        _estimatedText = string.Format(
            Culture,
            _localization.GetString("Adv.Preview.Estimated"),
            steps.Count,
            StepRowViewModel.FormatDuration(estimate, "0 ms"));
        OnPropertyChanged(nameof(EstimatedText));
        OnPropertyChanged(nameof(IsPreviewEmpty));
    }

    internal bool TryCaptureProfileSettings(out AdvancedProfileSettings? settings)
    {
        settings = null;
        if (!int.TryParse(_repeatCount.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var repeatCount)
            || repeatCount is < 1 or > SequenceRunSettings.MaximumRepeatCount)
        {
            return false;
        }

        if (!TryParseClock(_startHours, _startMinutes, _startSeconds, out var startDelay)
            || startDelay < TimeSpan.Zero || startDelay > SequenceRunSettings.MaximumStartDelay)
        {
            return false;
        }

        if (!TryParseClock(_stopHours, _stopMinutes, _stopSeconds, out var stopDuration)
            || stopDuration <= TimeSpan.Zero || stopDuration > SequenceRunSettings.MaximumStopDuration)
        {
            return false;
        }

        if (!int.TryParse(_stopSequences.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var stopSequences)
            || stopSequences is < 1 or > SequenceRunSettings.MaximumRepeatCount)
        {
            return false;
        }

        settings = new AdvancedProfileSettings
        {
            Source = _source == AutomationSource.Positions ? ProfileAutomationSource.Positions : ProfileAutomationSource.Sequence,
            RepeatMode = _repeat,
            RepeatCount = repeatCount,
            StartDelay = startDelay,
            StopByDuration = _stopByDuration,
            StopAfterDuration = stopDuration,
            StopBySequences = _stopBySequences,
            StopAfterSequences = stopSequences,
            SequenceActions = SequenceEditor.Steps,
            PositionActions = PositionsEditor.Steps
        }.NormalizeAndValidate();
        return true;
    }

    internal void ApplyProfileSettings(AdvancedProfileSettings settings)
    {
        var normalized = settings.NormalizeAndValidate();
        _suppressSettingsChanged = true;
        try
        {
            _source = normalized.Source == ProfileAutomationSource.Positions ? AutomationSource.Positions : AutomationSource.Sequence;
            _repeat = normalized.RepeatMode;
            _repeatCount = normalized.RepeatCount.ToString(CultureInfo.InvariantCulture);
            _startHours = ((long)normalized.StartDelay.TotalHours).ToString(CultureInfo.InvariantCulture);
            _startMinutes = normalized.StartDelay.Minutes.ToString(CultureInfo.InvariantCulture);
            _startSeconds = normalized.StartDelay.Seconds.ToString(CultureInfo.InvariantCulture);
            _stopByDuration = normalized.StopByDuration;
            _stopHours = ((long)normalized.StopAfterDuration.TotalHours).ToString(CultureInfo.InvariantCulture);
            _stopMinutes = normalized.StopAfterDuration.Minutes.ToString(CultureInfo.InvariantCulture);
            _stopSeconds = normalized.StopAfterDuration.Seconds.ToString(CultureInfo.InvariantCulture);
            _stopBySequences = normalized.StopBySequences;
            _stopSequences = normalized.StopAfterSequences.ToString(CultureInfo.InvariantCulture);

            SequenceEditor.LoadSteps(normalized.SequenceActions);
            PositionsEditor.LoadSteps(normalized.PositionActions);

            OnPropertyChanged(string.Empty);
            RebuildPreview();
            Revalidate();
        }
        finally
        {
            _suppressSettingsChanged = false;
        }
    }

    private bool SetInput<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (!SetProperty(ref field, value, name))
        {
            return false;
        }

        Revalidate();
        if (!_suppressSettingsChanged)
        {
            SettingsChanged?.Invoke(this, EventArgs.Empty);
        }

        return true;
    }

    private void Revalidate()
    {
        var inputErrors = new List<string>();
        var repeatCount = 1;
        if (_repeat == RepeatMode.Count
            && (!int.TryParse(_repeatCount.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out repeatCount)))
        {
            inputErrors.Add("Input.RepeatCount");
            repeatCount = 1;
        }

        if (!TryParseClock(_startHours, _startMinutes, _startSeconds, out var startDelay))
        {
            inputErrors.Add("Input.StartDelay");
        }

        TimeSpan? stopDuration = null;
        if (_stopByDuration)
        {
            if (TryParseClock(_stopHours, _stopMinutes, _stopSeconds, out var parsed))
            {
                stopDuration = parsed;
            }
            else
            {
                inputErrors.Add("Input.StopDuration");
            }
        }

        int? stopSequences = null;
        if (_stopBySequences)
        {
            if (int.TryParse(_stopSequences.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                stopSequences = parsed;
            }
            else
            {
                inputErrors.Add("Input.StopSequences");
            }
        }

        var bounds = _screen.GetVirtualScreenBounds();
        var candidate = new SequenceRunSettings(
            new ClickSequence(ActiveEditor.Steps),
            _repeat,
            repeatCount,
            startDelay,
            stopDuration,
            stopSequences);

        _inputErrors = inputErrors;
        _issues = candidate.Validate(bounds.Width > 0 && bounds.Height > 0 ? bounds : null);
        _settings = inputErrors.Count == 0 && _issues.All(i => i.Severity != ValidationSeverity.Error) ? candidate : null;

        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(WarningText));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(HasWarning));
        NotifyCommandState();
    }

    private IEnumerable<string> DescribeErrors() =>
        _inputErrors.Select(code => _localization.GetString($"Sequence.{code}"))
            .Concat(_issues.Where(i => i.Severity == ValidationSeverity.Error).Select(Describe));

    private string Describe(SequenceIssue issue) => string.Format(
        Culture,
        _localization.GetString($"Sequence.Issue.{issue.Code}"),
        (issue.ActionIndex ?? 0) + 1);

    private static bool TryParseClock(string hours, string minutes, string seconds, out TimeSpan value)
    {
        value = TimeSpan.Zero;
        if (!TryParseNonNegative(hours, out var h) || !TryParseNonNegative(minutes, out var m) || !TryParseNonNegative(seconds, out var s))
        {
            return false;
        }

        var total = h * 3600.0 + m * 60.0 + s;
        if (total > TimeSpan.FromDays(30).TotalSeconds)
        {
            return false;
        }

        value = TimeSpan.FromSeconds(total);
        return true;
    }

    private static bool TryParseNonNegative(string text, out int value) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value);

    private void NotifyCommandState()
    {
        _startCommand.RaiseCanExecuteChanged();
        _pauseCommand.RaiseCanExecuteChanged();
        _resumeCommand.RaiseCanExecuteChanged();
        _stopCommand.RaiseCanExecuteChanged();
    }

    private void OnEngineStateChanged(object? sender, AutomationStateChangedEventArgs e) => Post(SyncEngineState);

    private void OnGateChanged(object? sender, EventArgs e) => Post(() =>
    {
        OnPropertyChanged(nameof(IsOtherSessionActive));
        NotifyCommandState();
    });

    // Always read the engine's current state: events are delivered asynchronously and may arrive out of order.
    private void SyncEngineState()
    {
        if (_disposed)
        {
            return;
        }

        _state = _engine.State;
        _engineError = _engine.LastError;
        RefreshProgress(force: true);
        var locked = IsSessionActive;
        SequenceEditor.IsLocked = locked;
        PositionsEditor.IsLocked = locked;
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(IsSessionActive));
        OnPropertyChanged(nameof(IsOtherSessionActive));
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(HasCountdown));
        OnPropertyChanged(nameof(SessionErrorText));
        OnPropertyChanged(nameof(HasSessionError));
        OnPropertyChanged(nameof(EndReasonText));
        OnPropertyChanged(nameof(HasEndReason));
        NotifyCommandState();
    }

    private void Tick()
    {
        if (!_disposed && IsSessionActive)
        {
            RefreshProgress(force: false);
        }
    }

    private void RefreshProgress(bool force)
    {
        var progress = _engine.GetProgress();
        if (!force && progress == _progress)
        {
            return;
        }

        _progress = progress;
        OnPropertyChanged(nameof(CountdownText));
        OnPropertyChanged(nameof(SequencesText));
        OnPropertyChanged(nameof(ActionsText));
        OnPropertyChanged(nameof(ClicksText));
        OnPropertyChanged(nameof(ElapsedText));
        OnPropertyChanged(nameof(CurrentActionText));
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        UpdateOptionNames();
        SequenceEditor.RefreshLocalization();
        PositionsEditor.RefreshLocalization();
        RebuildPreview();
        Revalidate();
        OnPropertyChanged("Item[]");
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(SessionErrorText));
        OnPropertyChanged(nameof(EndReasonText));
        OnPropertyChanged(nameof(CountdownText));
        OnPropertyChanged(nameof(SequencesText));
        OnPropertyChanged(nameof(ActionsText));
        OnPropertyChanged(nameof(ClicksText));
        OnPropertyChanged(nameof(ElapsedText));
    }

    private void UpdateOptionNames()
    {
        foreach (var option in SourceOptions)
        {
            option.DisplayName = _localization.GetString($"Source.{option.Value}");
        }

        foreach (var option in RepeatOptions)
        {
            option.DisplayName = _localization.GetString($"Repeat.{option.Value}");
        }
    }

    private void Post(Action action)
    {
        if (_context is null)
        {
            action();
        }
        else
        {
            _context.Post(_ => action(), null);
        }
    }

    private static string FormatClock(TimeSpan value, bool includeMilliseconds = false)
    {
        var text = string.Create(CultureInfo.InvariantCulture, $"{(long)value.TotalHours:00}:{value.Minutes:00}:{value.Seconds:00}");
        return includeMilliseconds ? string.Create(CultureInfo.InvariantCulture, $"{text}.{value.Milliseconds:000}") : text;
    }
}
