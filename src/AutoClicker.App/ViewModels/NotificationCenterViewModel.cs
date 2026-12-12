using System.Globalization;
using System.Windows.Input;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Hotkeys;

namespace AutoClicker.App.ViewModels;

/// <summary>
/// Shows short notices for hotkey-driven automation changes and the prominent warning (with recovery actions)
/// when the Emergency Stop hotkey is not registered.
/// </summary>
public sealed class NotificationCenterViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan NoticeLifetime = TimeSpan.FromSeconds(6);

    private readonly IAutomationController _controller;
    private readonly IHotkeyManager _manager;
    private readonly ILocalizationService _localization;
    private readonly Action _openHotkeys;
    private readonly Action? _alert;
    private readonly SynchronizationContext? _context;
    private readonly Timer _timer;
    private AutomationNotice? _notice;
    private bool _disposed;

    public NotificationCenterViewModel(
        IAutomationController controller,
        IHotkeyManager manager,
        ILocalizationService localization,
        Action openHotkeys,
        SynchronizationContext? context = null,
        Action? alert = null)
    {
        _controller = controller;
        _manager = manager;
        _localization = localization;
        _openHotkeys = openHotkeys;
        _context = context;
        _alert = alert;
        _timer = new Timer(_ => Post(DismissNotice), null, Timeout.Infinite, Timeout.Infinite);

        RetryEmergencyCommand = new RelayCommand(() => _manager.Retry(HotkeyAction.EmergencyStop));
        ChooseKeyCommand = new RelayCommand(_openHotkeys);
        DismissCommand = new RelayCommand(DismissNotice);

        _controller.NoticePublished += OnNotice;
        _manager.Changed += OnManagerChanged;
        _localization.LanguageChanged += OnLanguageChanged;
    }

    public ICommand RetryEmergencyCommand { get; }

    public ICommand ChooseKeyCommand { get; }

    public ICommand DismissCommand { get; }

    public string this[string key] => _localization.GetString(key);

    public bool HasNotice => _notice is not null;

    public bool IsEmergencyNotice => _notice?.Outcome is ControlOutcome.EmergencyStopped or ControlOutcome.EmergencyStopIncomplete;

    public string NoticeText => _notice is { } notice
        ? string.Format(CultureInfo.CurrentCulture, _localization.GetString($"Notice.{notice.Outcome}"), notice.SessionsStopped, notice.InputsReleased)
        : string.Empty;

    /// <summary>True when the Emergency Stop hotkey is not registered. The warning stays until it is fixed.</summary>
    public bool HasEmergencyWarning => _manager.Get(HotkeyAction.EmergencyStop).Status == HotkeyStatus.Failed;

    public string EmergencyWarningText
    {
        get
        {
            var entry = _manager.Get(HotkeyAction.EmergencyStop);
            return string.Format(
                CultureInfo.CurrentCulture,
                _localization.GetString("Banner.EmergencyUnavailable"),
                entry.Binding?.ToString() ?? string.Empty,
                HotkeyText.Failure(_localization, entry.Failure, entry.NativeError));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _controller.NoticePublished -= OnNotice;
        _manager.Changed -= OnManagerChanged;
        _localization.LanguageChanged -= OnLanguageChanged;
        _timer.Dispose();
    }

    private void OnNotice(object? sender, AutomationNotice notice)
    {
        if (notice.Outcome is ControlOutcome.EmergencyStopped or ControlOutcome.EmergencyStopIncomplete)
        {
            // Audible even if the window is minimized.
            _alert?.Invoke();
        }

        Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _notice = notice;
            RaiseNoticeChanged();
            _timer.Change(NoticeLifetime, Timeout.InfiniteTimeSpan);
        });
    }

    private void DismissNotice()
    {
        _notice = null;
        RaiseNoticeChanged();
    }

    private void OnManagerChanged(object? sender, EventArgs e) => Post(() =>
    {
        OnPropertyChanged(nameof(HasEmergencyWarning));
        OnPropertyChanged(nameof(EmergencyWarningText));
    });

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged("Item[]");
        OnPropertyChanged(nameof(NoticeText));
        OnPropertyChanged(nameof(EmergencyWarningText));
    }

    private void RaiseNoticeChanged()
    {
        OnPropertyChanged(nameof(HasNotice));
        OnPropertyChanged(nameof(IsEmergencyNotice));
        OnPropertyChanged(nameof(NoticeText));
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
}
