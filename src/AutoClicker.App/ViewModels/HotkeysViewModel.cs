using System.Collections.ObjectModel;
using System.Windows.Input;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Hotkeys;

namespace AutoClicker.App.ViewModels;

public sealed class HotkeysViewModel : ObservableObject, IDisposable
{
    private readonly IHotkeyManager _manager;
    private readonly ILocalizationService _localization;
    private readonly SynchronizationContext? _context;
    private HotkeyRowViewModel? _capturingRow;
    private bool _disposed;

    public HotkeysViewModel(IHotkeyManager manager, ILocalizationService localization, SynchronizationContext? context = null)
    {
        _manager = manager;
        _localization = localization;
        _context = context;

        Rows = new ObservableCollection<HotkeyRowViewModel>(
            manager.Entries.Select(entry => new HotkeyRowViewModel(entry.Action, entry, this, localization)));
        ResetDefaultsCommand = new RelayCommand(ResetDefaults);

        _manager.Changed += OnManagerChanged;
        _localization.LanguageChanged += OnLanguageChanged;
    }

    public ObservableCollection<HotkeyRowViewModel> Rows { get; }

    public ICommand ResetDefaultsCommand { get; }

    /// <summary>Localized text by resource key, so the view can bind with <c>{Binding [Hotkeys.Intro]}</c>.</summary>
    public string this[string key] => _localization.GetString(key);

    public bool IsCapturing => _capturingRow is not null;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _manager.Changed -= OnManagerChanged;
        _localization.LanguageChanged -= OnLanguageChanged;
        CancelCapture();
    }

    /// <summary>Stops recording and re-registers every shortcut. Safe to call when nothing is being recorded.</summary>
    public void CancelCapture()
    {
        if (_capturingRow is not { } row)
        {
            return;
        }

        _capturingRow = null;
        row.SetCapturing(false);
        _manager.EndCapture();
        OnPropertyChanged(nameof(IsCapturing));
    }

    internal void BeginCapture(HotkeyRowViewModel row)
    {
        CancelCapture();
        row.SetMessage(string.Empty, false);
        _capturingRow = row;
        row.SetCapturing(true);
        _manager.BeginCapture(row.Action);
        OnPropertyChanged(nameof(IsCapturing));
    }

    internal void Capture(HotkeyRowViewModel row, HotkeyCaptureResult result)
    {
        if (_capturingRow != row)
        {
            return;
        }

        switch (result.Kind)
        {
            case HotkeyCaptureKind.Preview:
                row.SetPreview(result.PreviewText);
                break;

            case HotkeyCaptureKind.Cancelled:
                CancelCapture();
                break;

            case HotkeyCaptureKind.Rejected:
                row.SetPreview(result.PreviewText);
                row.SetMessage(_localization.GetString($"Hotkeys.Error.{result.Issue}"), isWarning: false);
                break;

            case HotkeyCaptureKind.Captured when result.Binding is { } binding:
                // Re-register the other shortcuts first so the replacement is validated against the live state.
                CancelCapture();
                Apply(row, _manager.Assign(row.Action, binding));
                break;
        }
    }

    internal void Clear(HotkeyRowViewModel row) => Apply(row, _manager.Clear(row.Action));

    internal void SetEnabled(HotkeyRowViewModel row, bool enabled) => Apply(row, _manager.SetEnabled(row.Action, enabled));

    internal void Retry(HotkeyRowViewModel row) => Apply(row, _manager.Retry(row.Action));

    private void ResetDefaults()
    {
        CancelCapture();
        _manager.ResetDefaults();
        foreach (var row in Rows)
        {
            row.SetMessage(string.Empty, false);
        }
    }

    private void Apply(HotkeyRowViewModel row, HotkeyOperationResult result)
    {
        row.SetMessage(HotkeyText.Describe(_localization, result), isWarning: result.Success);
        row.Update(_manager.Get(row.Action));
    }

    private void OnManagerChanged(object? sender, EventArgs e) => Post(() =>
    {
        if (_disposed)
        {
            return;
        }

        foreach (var row in Rows)
        {
            row.Update(_manager.Get(row.Action));
        }
    });

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged("Item[]");
        foreach (var row in Rows)
        {
            row.RefreshAll();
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
}
