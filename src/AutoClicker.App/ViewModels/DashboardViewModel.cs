using System.Globalization;
using System.Windows.Input;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Enums;
using AutoClicker.Core.Profiles;
using MouseButton = AutoClicker.Core.Automation.MouseButton;

namespace AutoClicker.App.ViewModels;

public sealed class DashboardViewModel : ObservableObject, IDashboardStarter, IDisposable
{
    private static readonly TimeSpan DefaultRefreshInterval = TimeSpan.FromMilliseconds(100);

    private readonly IAutoClickEngine _engine;
    private readonly IMouseInput _mouse;
    private readonly IScreenInfo _screen;
    private readonly IPositionPicker _picker;
    private readonly ILocalizationService _localization;
    private readonly SynchronizationContext? _context;
    private readonly IAutomationSessionGate? _gate;
    private readonly Timer? _timer;
    private readonly RelayCommand _startCommand;
    private readonly RelayCommand _pauseCommand;
    private readonly RelayCommand _resumeCommand;
    private readonly RelayCommand _stopCommand;
    private readonly RelayCommand _pickPositionCommand;

    private string _hours = "0";
    private string _minutes = "0";
    private string _seconds = "0";
    private string _milliseconds = "100";
    private string _clickCountText = "10";
    private string _positionX = "0";
    private string _positionY = "0";
    private bool _isInfinite;
    private bool _followCursor = true;
    private MouseButton _selectedButton = MouseButton.Left;
    private ClickType _selectedClickType = ClickType.Single;
    private ClickPositionMode _selectedPositionMode = ClickPositionMode.CurrentCursor;
    private AutomationState _state;
    private string? _engineError;
    private bool _isPicking;
    private bool _disposed;
    private bool _suppressSettingsChanged;
    private string _cursorText = string.Empty;
    private ClickStatistics _statistics = ClickStatistics.Empty;
    private ClickSettingsParseResult _parse;

    public DashboardViewModel(
        IAutoClickEngine engine,
        IMouseInput mouse,
        IScreenInfo screen,
        IPositionPicker picker,
        ILocalizationService localization,
        SynchronizationContext? context = null,
        TimeSpan? refreshInterval = null,
        IAutomationSessionGate? gate = null)
    {
        _gate = gate;
        _engine = engine;
        _mouse = mouse;
        _screen = screen;
        _picker = picker;
        _localization = localization;
        _context = context;
        _state = engine.State;
        _engineError = engine.LastError;

        ButtonOptions =
        [
            new(MouseButton.Left, string.Empty),
            new(MouseButton.Right, string.Empty),
            new(MouseButton.Middle, string.Empty)
        ];
        ClickTypeOptions = [new(ClickType.Single, string.Empty), new(ClickType.Double, string.Empty)];
        PositionModeOptions = [new(ClickPositionMode.CurrentCursor, string.Empty), new(ClickPositionMode.Fixed, string.Empty)];
        UpdateOptionNames();

        _parse = Parse();
        _startCommand = new RelayCommand(Start, () => !IsSessionActive && !IsOtherSessionActive && _parse.IsValid);
        _pauseCommand = new RelayCommand(() => _engine.Pause(), () => _state == AutomationState.Running);
        _resumeCommand = new RelayCommand(() => _engine.Resume(), () => _state == AutomationState.Paused);
        _stopCommand = new RelayCommand(() => _engine.Stop(), () => IsSessionActive);
        _pickPositionCommand = new RelayCommand(() => _ = PickPositionAsync(), () => !IsSessionActive && !_isPicking);

        _engine.StateChanged += OnEngineStateChanged;
        _localization.LanguageChanged += OnLanguageChanged;
        if (_gate is not null)
        {
            _gate.BusyChanged += OnGateChanged;
        }

        RefreshCursor();

        var interval = refreshInterval ?? DefaultRefreshInterval;
        if (interval > TimeSpan.Zero && interval != Timeout.InfiniteTimeSpan)
        {
            _timer = new Timer(_ => Post(Tick), null, interval, interval);
        }
    }

    public IReadOnlyList<SelectableOptionViewModel<MouseButton>> ButtonOptions { get; }

    public IReadOnlyList<SelectableOptionViewModel<ClickType>> ClickTypeOptions { get; }

    public IReadOnlyList<SelectableOptionViewModel<ClickPositionMode>> PositionModeOptions { get; }

    public ICommand StartCommand => _startCommand;

    public ICommand PauseCommand => _pauseCommand;

    public ICommand ResumeCommand => _resumeCommand;

    public ICommand StopCommand => _stopCommand;

    public ICommand PickPositionCommand => _pickPositionCommand;

    /// <summary>Localized text by resource key, so views can bind with <c>{Binding [Dashboard.Start]}</c>.</summary>
    public string this[string key] => _localization.GetString(key);

    public string Hours
    {
        get => _hours;
        set => SetInput(ref _hours, value);
    }

    public string Minutes
    {
        get => _minutes;
        set => SetInput(ref _minutes, value);
    }

    public string Seconds
    {
        get => _seconds;
        set => SetInput(ref _seconds, value);
    }

    public string Milliseconds
    {
        get => _milliseconds;
        set => SetInput(ref _milliseconds, value);
    }

    public string ClickCountText
    {
        get => _clickCountText;
        set => SetInput(ref _clickCountText, value);
    }

    public string PositionX
    {
        get => _positionX;
        set => SetInput(ref _positionX, value);
    }

    public string PositionY
    {
        get => _positionY;
        set => SetInput(ref _positionY, value);
    }

    public bool IsInfinite
    {
        get => _isInfinite;
        set
        {
            if (SetInput(ref _isInfinite, value))
            {
                OnPropertyChanged(nameof(IsCountEditable));
            }
        }
    }

    public bool FollowCursor
    {
        get => _followCursor;
        set => SetInput(ref _followCursor, value);
    }

    public MouseButton SelectedButton
    {
        get => _selectedButton;
        set => SetInput(ref _selectedButton, value);
    }

    public ClickType SelectedClickType
    {
        get => _selectedClickType;
        set => SetInput(ref _selectedClickType, value);
    }

    public ClickPositionMode SelectedPositionMode
    {
        get => _selectedPositionMode;
        set
        {
            if (SetInput(ref _selectedPositionMode, value))
            {
                OnPropertyChanged(nameof(IsFixedPosition));
                OnPropertyChanged(nameof(IsCurrentCursorPosition));
            }
        }
    }

    public event EventHandler? SettingsChanged;

    public bool IsFixedPosition => _selectedPositionMode == ClickPositionMode.Fixed;

    public bool IsCurrentCursorPosition => _selectedPositionMode == ClickPositionMode.CurrentCursor;

    public AutomationState State => _state;

    public bool IsSessionActive => _state is AutomationState.Waiting or AutomationState.Running or AutomationState.Paused;

    /// <summary>True while an advanced (sequence) session, rather than this page's session, holds the automation gate.</summary>
    public bool IsOtherSessionActive => !IsSessionActive && (_gate?.IsBusy ?? false);

    public bool CanEditSettings => !IsSessionActive;

    public bool IsCountEditable => CanEditSettings && !_isInfinite;

    public bool IsPicking => _isPicking;

    public string StateText => _localization.GetString($"State.{_state}");

    public string EffectiveIntervalText => string.Format(
        Culture,
        _localization.GetString("Dashboard.EffectiveInterval"),
        _parse.Interval is { } interval ? FormatDuration(interval, includeMilliseconds: true) : "â€”");

    public string ErrorText => string.Join(Environment.NewLine, _parse.Errors.Select(Describe));

    public string WarningText => string.Join(Environment.NewLine, _parse.Warnings.Select(Describe));

    public bool HasError => _parse.Errors.Any();

    public bool HasWarning => _parse.Warnings.Any();

    public string SessionErrorText => _state == AutomationState.Error
        ? string.Format(Culture, _localization.GetString("Dashboard.RunError"), _engineError)
        : string.Empty;

    public bool HasSessionError => _state == AutomationState.Error;

    public string CursorText => _cursorText;

    public string CyclesText => _statistics.CompletedCycles.ToString("N0", Culture);

    public string ClicksText => _statistics.PhysicalClicks.ToString("N0", Culture);

    public string ElapsedText => FormatDuration(_statistics.Elapsed, includeMilliseconds: true);

    public string RateText => _statistics.ClicksPerSecond.ToString("N1", Culture);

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

    private void Start() => TryStart();

    /// <summary>Starts a session from the current settings. Used by the Start button and the Start/Stop hotkey.</summary>
    public StartResult TryStart()
    {
        if (_parse.Settings is not { } settings)
        {
            return StartResult.InvalidSettings;
        }

        if (IsSessionActive || IsOtherSessionActive)
        {
            return StartResult.Unavailable;
        }

        try
        {
            // The returned task completes with the session and never faults; state changes arrive through events.
            _ = _engine.StartAsync(settings);
            return StartResult.Started;
        }
        catch (InvalidOperationException)
        {
            SyncEngineState();
            return StartResult.Unavailable;
        }
    }

    private async Task PickPositionAsync()
    {
        _isPicking = true;
        NotifyCommandState();
        try
        {
            if (await _picker.PickAsync() is { } point)
            {
                PositionX = point.X.ToString(CultureInfo.InvariantCulture);
                PositionY = point.Y.ToString(CultureInfo.InvariantCulture);
                SelectedPositionMode = ClickPositionMode.Fixed;
            }
        }
        finally
        {
            _isPicking = false;
            OnPropertyChanged(nameof(IsPicking));
            NotifyCommandState();
        }
    }

    internal bool TryCaptureProfileSettings(out BasicClickProfileSettings? settings)
    {
        var parsed = Parse();
        if (!parsed.IsValid || parsed.Settings is not { } click)
        {
            settings = null;
            return false;
        }

        if (!int.TryParse(_clickCountText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var clickCount))
        {
            clickCount = 10;
        }

        if (clickCount is < 1 or > ClickSettings.MaximumClickCount)
        {
            settings = null;
            return false;
        }

        settings = new BasicClickProfileSettings
        {
            Button = click.Button,
            ClickType = click.ClickType,
            Interval = click.Interval,
            ClickCount = clickCount,
            IsInfinite = _isInfinite,
            PositionMode = click.PositionMode,
            FixedPosition = click.FixedPosition,
            FollowCursor = click.FollowCursor
        }.NormalizeAndValidate();
        return true;
    }

    internal void ApplyProfileSettings(BasicClickProfileSettings settings)
    {
        var normalized = settings.NormalizeAndValidate();
        _suppressSettingsChanged = true;
        try
        {
            _hours = ((long)normalized.Interval.TotalHours).ToString(CultureInfo.InvariantCulture);
            _minutes = normalized.Interval.Minutes.ToString(CultureInfo.InvariantCulture);
            _seconds = normalized.Interval.Seconds.ToString(CultureInfo.InvariantCulture);
            _milliseconds = normalized.Interval.Milliseconds.ToString(CultureInfo.InvariantCulture);
            _clickCountText = normalized.ClickCount.ToString(CultureInfo.InvariantCulture);
            _isInfinite = normalized.IsInfinite;
            _selectedButton = normalized.Button;
            _selectedClickType = normalized.ClickType;
            _selectedPositionMode = normalized.PositionMode;
            _positionX = normalized.FixedPosition.X.ToString(CultureInfo.InvariantCulture);
            _positionY = normalized.FixedPosition.Y.ToString(CultureInfo.InvariantCulture);
            _followCursor = normalized.FollowCursor;

            OnPropertyChanged(string.Empty);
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

    private ClickSettingsParseResult Parse()
    {
        var bounds = _screen.GetVirtualScreenBounds();
        return ClickSettingsParser.Parse(
            new ClickSettingsInput(
                _hours,
                _minutes,
                _seconds,
                _milliseconds,
                _isInfinite,
                _clickCountText,
                _selectedButton,
                _selectedClickType,
                _selectedPositionMode,
                _positionX,
                _positionY,
                _followCursor),
            bounds.Width > 0 && bounds.Height > 0 ? bounds : null);
    }

    private void Revalidate()
    {
        _parse = Parse();
        OnPropertyChanged(nameof(EffectiveIntervalText));
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(WarningText));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(HasWarning));
        NotifyCommandState();
    }

    private string Describe(ValidationIssue issue) => _localization.GetString($"Validation.{issue.Code}");

    private void NotifyCommandState()
    {
        _startCommand.RaiseCanExecuteChanged();
        _pauseCommand.RaiseCanExecuteChanged();
        _resumeCommand.RaiseCanExecuteChanged();
        _stopCommand.RaiseCanExecuteChanged();
        _pickPositionCommand.RaiseCanExecuteChanged();
    }

    private void OnGateChanged(object? sender, EventArgs e) => Post(() =>
    {
        OnPropertyChanged(nameof(IsOtherSessionActive));
        NotifyCommandState();
    });

    private void OnEngineStateChanged(object? sender, AutomationStateChangedEventArgs e) => Post(SyncEngineState);

    // Always read the engine's current state: events are delivered asynchronously and may arrive out of order.
    private void SyncEngineState()
    {
        if (_disposed)
        {
            return;
        }

        _state = _engine.State;
        _engineError = _engine.LastError;
        RefreshStatistics();
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(IsSessionActive));
        OnPropertyChanged(nameof(IsOtherSessionActive));
        OnPropertyChanged(nameof(CanEditSettings));
        OnPropertyChanged(nameof(IsCountEditable));
        OnPropertyChanged(nameof(SessionErrorText));
        OnPropertyChanged(nameof(HasSessionError));
        NotifyCommandState();
    }

    private void Tick()
    {
        if (_disposed)
        {
            return;
        }

        if (IsFixedPosition)
        {
            RefreshCursor();
        }

        if (IsSessionActive)
        {
            RefreshStatistics();
        }
    }

    private void RefreshCursor()
    {
        try
        {
            var position = _mouse.GetCursorPosition();
            var text = string.Format(Culture, _localization.GetString("Dashboard.CursorNow"), position.X, position.Y);
            if (_cursorText != text)
            {
                _cursorText = text;
                OnPropertyChanged(nameof(CursorText));
            }
        }
        catch (MouseInputException)
        {
            // The preview is informational; a failed read must not disturb the UI.
        }
    }

    private void RefreshStatistics()
    {
        var statistics = _engine.GetStatistics();
        if (statistics == _statistics)
        {
            return;
        }

        _statistics = statistics;
        OnPropertyChanged(nameof(CyclesText));
        OnPropertyChanged(nameof(ClicksText));
        OnPropertyChanged(nameof(ElapsedText));
        OnPropertyChanged(nameof(RateText));
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        UpdateOptionNames();
        _cursorText = string.Empty;
        RefreshCursor();
        Revalidate();
        OnPropertyChanged("Item[]");
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(SessionErrorText));
        OnPropertyChanged(nameof(CyclesText));
        OnPropertyChanged(nameof(ClicksText));
        OnPropertyChanged(nameof(RateText));
    }

    private void UpdateOptionNames()
    {
        foreach (var option in ButtonOptions)
        {
            option.DisplayName = _localization.GetString($"Mouse.{option.Value}");
        }

        foreach (var option in ClickTypeOptions)
        {
            option.DisplayName = _localization.GetString($"ClickType.{option.Value}");
        }

        foreach (var option in PositionModeOptions)
        {
            option.DisplayName = _localization.GetString($"Position.{option.Value}");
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

    private static string FormatDuration(TimeSpan value, bool includeMilliseconds)
    {
        var hours = (long)value.TotalHours;
        var text = string.Create(CultureInfo.InvariantCulture, $"{hours:00}:{value.Minutes:00}:{value.Seconds:00}");
        return includeMilliseconds ? string.Create(CultureInfo.InvariantCulture, $"{text}.{value.Milliseconds:000}") : text;
    }
}
