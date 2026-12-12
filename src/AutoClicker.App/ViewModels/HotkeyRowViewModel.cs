using System.Windows.Input;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Hotkeys;

namespace AutoClicker.App.ViewModels;

/// <summary>One row of the Hotkeys page: an action, its shortcut, status and editing state.</summary>
public sealed class HotkeyRowViewModel : ObservableObject
{
    private readonly ILocalizationService _localization;
    private readonly HotkeysViewModel _owner;
    private HotkeyEntry _entry;
    private bool _isCapturing;
    private string _capturePreview = string.Empty;
    private string _operationMessage = string.Empty;
    private bool _operationIsWarning;

    internal HotkeyRowViewModel(HotkeyAction action, HotkeyEntry entry, HotkeysViewModel owner, ILocalizationService localization)
    {
        Action = action;
        _entry = entry;
        _owner = owner;
        _localization = localization;

        EditCommand = new RelayCommand(() => _owner.BeginCapture(this), () => !_isCapturing);
        CancelCommand = new RelayCommand(() => _owner.CancelCapture());
        ClearCommand = new RelayCommand(() => _owner.Clear(this), () => CanClear);
        RetryCommand = new RelayCommand(() => _owner.Retry(this));
        CaptureCommand = new RelayCommand<HotkeyCaptureResult>(result => _owner.Capture(this, result));
    }

    public HotkeyAction Action { get; }

    public ICommand EditCommand { get; }

    public ICommand CancelCommand { get; }

    public ICommand ClearCommand { get; }

    public ICommand RetryCommand { get; }

    public ICommand CaptureCommand { get; }

    public string Name => _localization.GetString($"Hotkeys.Action.{Action}");

    public string Hint => _localization.GetString($"Hotkeys.Hint.{Action}");

    public string BindingText => _entry.Binding is { } binding ? binding.ToString() : _localization.GetString("Hotkeys.Unassigned");

    public bool HasBinding => _entry.Binding is not null;

    public string StatusText => _localization.GetString($"Hotkeys.Status.{_entry.Status}");

    public bool IsFailed => _entry.Status == HotkeyStatus.Failed;

    public bool IsActive => _entry.Status == HotkeyStatus.Registered;

    public bool CanToggleEnabled => HotkeyDefaults.CanBeDisabled(Action);

    public bool CanClear => CanToggleEnabled && _entry.Binding is not null;

    public bool IsEnabled
    {
        get => _entry.IsEnabled;
        set
        {
            if (value != _entry.IsEnabled)
            {
                _owner.SetEnabled(this, value);
            }
        }
    }

    public bool IsCapturing => _isCapturing;

    public string CapturePrompt => string.IsNullOrEmpty(_capturePreview) ? _localization.GetString("Hotkeys.CapturePrompt") : _capturePreview;

    public string Message => !string.IsNullOrEmpty(_operationMessage)
        ? _operationMessage
        : IsFailed ? HotkeyText.Failure(_localization, _entry.Failure, _entry.NativeError) : string.Empty;

    public bool HasMessage => Message.Length > 0;

    /// <summary>True for informational warnings (such as a plain typing key); false for errors.</summary>
    public bool IsWarning => !string.IsNullOrEmpty(_operationMessage) && _operationIsWarning;

    internal HotkeyEntry Entry => _entry;

    internal void Update(HotkeyEntry entry)
    {
        _entry = entry;
        RefreshAll();
    }

    internal void SetCapturing(bool value)
    {
        _isCapturing = value;
        _capturePreview = string.Empty;
        OnPropertyChanged(nameof(IsCapturing));
        OnPropertyChanged(nameof(CapturePrompt));
        ((RelayCommand)EditCommand).RaiseCanExecuteChanged();
    }

    internal void SetPreview(string text)
    {
        _capturePreview = text;
        OnPropertyChanged(nameof(CapturePrompt));
    }

    internal void SetMessage(string text, bool isWarning)
    {
        _operationMessage = text;
        _operationIsWarning = isWarning;
        OnPropertyChanged(nameof(Message));
        OnPropertyChanged(nameof(HasMessage));
        OnPropertyChanged(nameof(IsWarning));
    }

    internal void RefreshAll()
    {
        foreach (var name in new[]
        {
            nameof(Name), nameof(Hint), nameof(BindingText), nameof(HasBinding), nameof(StatusText), nameof(IsFailed), nameof(IsActive),
            nameof(CanClear), nameof(IsEnabled), nameof(CapturePrompt), nameof(Message), nameof(HasMessage), nameof(IsWarning)
        })
        {
            OnPropertyChanged(name);
        }

        ((RelayCommand)ClearCommand).RaiseCanExecuteChanged();
        ((RelayCommand)EditCommand).RaiseCanExecuteChanged();
    }
}
