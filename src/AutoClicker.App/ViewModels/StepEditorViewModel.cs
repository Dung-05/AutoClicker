using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Automation;
using MouseButton = AutoClicker.Core.Automation.MouseButton;

namespace AutoClicker.App.ViewModels;

/// <summary>
/// Editable ordered list of <see cref="SequenceAction"/>s with an add/edit form. Used twice: as the general sequence
/// editor, and (in positions mode) as the multiple-positions editor where every step is a click at a position.
/// </summary>
public sealed class StepEditorViewModel : ObservableObject
{
    private readonly ILocalizationService _localization;
    private readonly IPositionPicker _picker;
    private readonly IPositionPreview _preview;
    private readonly Action _changed;
    private readonly List<SequenceAction> _steps = [];
    private readonly RelayCommand _add;
    private readonly RelayCommand _apply;
    private readonly RelayCommand _delete;
    private readonly RelayCommand _duplicate;
    private readonly RelayCommand _moveUp;
    private readonly RelayCommand _moveDown;
    private readonly RelayCommand _clear;
    private readonly RelayCommand _pick;
    private readonly RelayCommand _previewPosition;

    private SequenceActionType _type = SequenceActionType.Click;
    private string _x = "0";
    private string _y = "0";
    private bool _useCursor;
    private MouseButton _button = MouseButton.Left;
    private ClickType _clickType = ClickType.Single;
    private string _clickCount = "1";
    private int _selectedIndex = -1;
    private bool _isLocked;
    private bool _isPicking;
    private bool _busy;
    private string _formError = string.Empty;

    public StepEditorViewModel(
        ILocalizationService localization,
        IPositionPicker picker,
        IPositionPreview preview,
        bool positionsMode,
        Action changed)
    {
        _localization = localization;
        _picker = picker;
        _preview = preview;
        _changed = changed;
        IsPositionsMode = positionsMode;
        _useCursor = !positionsMode;

        Hold = new DurationInputViewModel(localization, OnFormChanged);
        Delay = new DurationInputViewModel(localization, OnFormChanged);
        TypeOptions = Enum.GetValues<SequenceActionType>().Select(t => new SelectableOptionViewModel<SequenceActionType>(t, string.Empty)).ToArray();
        ButtonOptions = [new(MouseButton.Left, string.Empty), new(MouseButton.Right, string.Empty), new(MouseButton.Middle, string.Empty)];
        ClickTypeOptions = [new(ClickType.Single, string.Empty), new(ClickType.Double, string.Empty)];
        RefreshLocalization();

        _add = new RelayCommand(Add, () => !_isLocked && TryBuild(out _, out _));
        _apply = new RelayCommand(Apply, () => !_isLocked && _selectedIndex >= 0 && TryBuild(out _, out _));
        _delete = new RelayCommand(Delete, () => !_isLocked && _selectedIndex >= 0);
        _duplicate = new RelayCommand(Duplicate, () => !_isLocked && _selectedIndex >= 0);
        _moveUp = new RelayCommand(() => Move(-1), () => !_isLocked && _selectedIndex > 0);
        _moveDown = new RelayCommand(() => Move(1), () => !_isLocked && _selectedIndex >= 0 && _selectedIndex < _steps.Count - 1);
        _clear = new RelayCommand(Clear, () => !_isLocked && _steps.Count > 0);
        _pick = new RelayCommand(() => _ = PickAsync(), () => !_isLocked && !_isPicking);
        _previewPosition = new RelayCommand(() => _ = PreviewAsync(), () => TryParsePoint(out _));
        UpdateFormError();
    }

    public bool IsPositionsMode { get; }

    public DurationInputViewModel Hold { get; }

    public DurationInputViewModel Delay { get; }

    public IReadOnlyList<SelectableOptionViewModel<SequenceActionType>> TypeOptions { get; }

    public IReadOnlyList<SelectableOptionViewModel<MouseButton>> ButtonOptions { get; }

    public IReadOnlyList<SelectableOptionViewModel<ClickType>> ClickTypeOptions { get; }

    public ObservableCollection<StepRowViewModel> Rows { get; } = [];

    /// <summary>The steps as a snapshot; later edits do not change the returned list.</summary>
    public IReadOnlyList<SequenceAction> Steps => _steps.ToArray();

    public ICommand AddCommand => _add;

    public ICommand ApplyCommand => _apply;

    public ICommand DeleteCommand => _delete;

    public ICommand DuplicateCommand => _duplicate;

    public ICommand MoveUpCommand => _moveUp;

    public ICommand MoveDownCommand => _moveDown;

    public ICommand ClearCommand => _clear;

    public ICommand PickCommand => _pick;

    public ICommand PreviewPositionCommand => _previewPosition;

    public string this[string key] => _localization.GetString(key);

    public bool IsEmpty => _steps.Count == 0;

    public bool IsLocked
    {
        get => _isLocked;
        set
        {
            if (SetProperty(ref _isLocked, value))
            {
                OnPropertyChanged(nameof(IsEditable));
                NotifyCommands();
            }
        }
    }

    public bool IsEditable => !_isLocked;

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (_busy || value == _selectedIndex)
            {
                return;
            }

            _selectedIndex = value;
            OnPropertyChanged();
            if (value >= 0 && value < _steps.Count)
            {
                LoadForm(_steps[value]);
            }

            NotifyCommands();
        }
    }

    public SequenceActionType SelectedType
    {
        get => _type;
        set
        {
            if (SetProperty(ref _type, value))
            {
                RaiseVisibility();
                OnFormChanged();
            }
        }
    }

    public string PositionX
    {
        get => _x;
        set => SetForm(ref _x, value);
    }

    public string PositionY
    {
        get => _y;
        set => SetForm(ref _y, value);
    }

    public bool UseCursor
    {
        get => _useCursor;
        set
        {
            if (SetProperty(ref _useCursor, value))
            {
                RaiseVisibility();
                OnFormChanged();
            }
        }
    }

    public MouseButton SelectedButton
    {
        get => _button;
        set => SetForm(ref _button, value);
    }

    public ClickType SelectedClickType
    {
        get => _clickType;
        set => SetForm(ref _clickType, value);
    }

    public string ClickCountText
    {
        get => _clickCount;
        set => SetForm(ref _clickCount, value);
    }

    public bool ShowType => !IsPositionsMode;

    public bool ShowUseCursor => !IsPositionsMode && _type is SequenceActionType.Click or SequenceActionType.Hold;

    public bool ShowPosition => IsPositionsMode || _type == SequenceActionType.Move || (_type is SequenceActionType.Click or SequenceActionType.Hold && !_useCursor);

    public bool ShowButton => IsPositionsMode || _type is SequenceActionType.Click or SequenceActionType.Hold or SequenceActionType.Release;

    public bool ShowClickType => IsPositionsMode || _type == SequenceActionType.Click;

    public bool ShowHold => IsPositionsMode || _type is SequenceActionType.Click or SequenceActionType.Hold;

    public string HoldLabel => _localization.GetString(IsPositionsMode || _type == SequenceActionType.Click ? "Field.ClickDuration" : "Field.HoldDuration");

    public string DelayLabel => _localization.GetString(IsPositionsMode ? "Field.PositionDelay" : "Field.Delay");

    public string ListTitle => _localization.GetString(IsPositionsMode ? "Editor.Positions" : "Editor.Sequence");

    public string AddText => _localization.GetString(IsPositionsMode ? "Editor.AddPosition" : "Editor.AddAction");

    public string ApplyText => _localization.GetString(IsPositionsMode ? "Editor.EditPosition" : "Editor.EditAction");

    public string EmptyText => _localization.GetString(IsPositionsMode ? "Editor.EmptyPositions" : "Editor.EmptyActions");

    public string FormError => _formError;

    public bool HasFormError => _formError.Length > 0;

    public void SetSteps(IEnumerable<SequenceAction> steps)
    {
        _steps.Clear();
        _steps.AddRange(steps);
        RebuildRows();
        SetSelection(-1);
        Changed();
    }

    public void RefreshLocalization()
    {
        foreach (var option in TypeOptions)
        {
            option.DisplayName = _localization.GetString($"Action.{option.Value}");
        }

        foreach (var option in ButtonOptions)
        {
            option.DisplayName = _localization.GetString($"Mouse.{option.Value}");
        }

        foreach (var option in ClickTypeOptions)
        {
            option.DisplayName = _localization.GetString($"ClickType.{option.Value}");
        }

        Hold.RefreshLocalization();
        Delay.RefreshLocalization();
        for (var i = 0; i < Rows.Count; i++)
        {
            Rows[i].Update(_steps[i], _localization);
        }

        UpdateFormError();
        OnPropertyChanged("Item[]");
        OnPropertyChanged(nameof(HoldLabel));
        OnPropertyChanged(nameof(DelayLabel));
        OnPropertyChanged(nameof(ListTitle));
        OnPropertyChanged(nameof(AddText));
        OnPropertyChanged(nameof(ApplyText));
        OnPropertyChanged(nameof(EmptyText));
    }

    private void Add()
    {
        if (!TryBuild(out var action, out _))
        {
            return;
        }

        _steps.Add(action!);
        Rows.Add(new StepRowViewModel(_steps.Count, action!, _localization));
        SetSelection(_steps.Count - 1);
        Changed();
    }

    private void Apply()
    {
        if (_selectedIndex < 0 || !TryBuild(out var action, out _))
        {
            return;
        }

        _steps[_selectedIndex] = action!;
        Rows[_selectedIndex].Update(action!, _localization);
        Changed();
    }

    private void Delete()
    {
        var index = _selectedIndex;
        if (index < 0)
        {
            return;
        }

        _steps.RemoveAt(index);
        RebuildRows(index);
        SetSelection(Math.Min(index, _steps.Count - 1));
        Changed();
    }

    private void Duplicate()
    {
        var index = _selectedIndex;
        if (index < 0)
        {
            return;
        }

        _steps.Insert(index + 1, _steps[index]);
        RebuildRows(index + 1);
        SetSelection(index + 1);
        Changed();
    }

    private void Move(int offset)
    {
        var from = _selectedIndex;
        var to = from + offset;
        if (from < 0 || to < 0 || to >= _steps.Count)
        {
            return;
        }

        (_steps[from], _steps[to]) = (_steps[to], _steps[from]);
        RebuildRows(Math.Min(from, to));
        SetSelection(to);
        Changed();
    }

    internal void LoadSteps(IReadOnlyList<SequenceAction> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        _steps.Clear();
        _steps.AddRange(steps);
        RebuildRows();
        SetSelection(-1);
        OnPropertyChanged(nameof(IsEmpty));
        NotifyCommands();
    }

    private void Clear()
    {
        _steps.Clear();
        RebuildRows();
        SetSelection(-1);
        Changed();
    }

    private async Task PickAsync()
    {
        _isPicking = true;
        NotifyCommands();
        try
        {
            if (await _picker.PickAsync() is { } point)
            {
                _useCursor = false;
                _x = point.X.ToString(CultureInfo.InvariantCulture);
                _y = point.Y.ToString(CultureInfo.InvariantCulture);
                OnPropertyChanged(nameof(UseCursor));
                OnPropertyChanged(nameof(PositionX));
                OnPropertyChanged(nameof(PositionY));
                RaiseVisibility();
                OnFormChanged();
            }
        }
        finally
        {
            _isPicking = false;
            NotifyCommands();
        }
    }

    private async Task PreviewAsync()
    {
        if (TryParsePoint(out var point))
        {
            await _preview.ShowAsync(point);
        }
    }

    // Rebuilds row numbers/objects from the given index so existing row instances before it keep their identity.
    private void RebuildRows(int from = 0)
    {
        _busy = true;
        try
        {
            while (Rows.Count > Math.Min(from, _steps.Count))
            {
                Rows.RemoveAt(Rows.Count - 1);
            }

            for (var i = Rows.Count; i < _steps.Count; i++)
            {
                Rows.Add(new StepRowViewModel(i + 1, _steps[i], _localization));
            }

            for (var i = 0; i < Rows.Count; i++)
            {
                Rows[i].Update(_steps[i], _localization);
                Rows[i].Index = i + 1;
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private void SetSelection(int index)
    {
        _busy = true;
        _selectedIndex = index;
        _busy = false;
        OnPropertyChanged(nameof(SelectedIndex));
        if (index >= 0 && index < _steps.Count)
        {
            LoadForm(_steps[index]);
        }

        NotifyCommands();
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(IsEmpty));
        NotifyCommands();
        _changed();
    }

    private void LoadForm(SequenceAction action)
    {
        _type = IsPositionsMode ? SequenceActionType.Click : action.Type;
        _useCursor = action.Position is null && !IsPositionsMode;
        if (action.Position is { } point)
        {
            _x = point.X.ToString(CultureInfo.InvariantCulture);
            _y = point.Y.ToString(CultureInfo.InvariantCulture);
        }

        _button = action.Button;
        _clickType = action.ClickType;
        _clickCount = action.ClickCount.ToString(CultureInfo.InvariantCulture);
        Hold.SetValue(action.HoldDuration);
        Delay.SetValue(action.DelayAfter);
        OnPropertyChanged(string.Empty);
        UpdateFormError();
    }

    private bool TryParsePoint(out ScreenPoint point)
    {
        point = default;
        if (int.TryParse(_x.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var x)
            && int.TryParse(_y.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var y))
        {
            point = new ScreenPoint(x, y);
            return true;
        }

        return false;
    }

    private bool TryBuild(out SequenceAction? action, out List<string> errors)
    {
        errors = [];
        action = null;
        var type = IsPositionsMode ? SequenceActionType.Click : _type;
        var usesPosition = IsPositionsMode || type == SequenceActionType.Move || (type is SequenceActionType.Click or SequenceActionType.Hold && !_useCursor);
        var usesHold = IsPositionsMode || type is SequenceActionType.Click or SequenceActionType.Hold;

        ScreenPoint? position = null;
        if (usesPosition)
        {
            if (!int.TryParse(_x.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var x))
            {
                errors.Add("Form.X");
            }

            if (!int.TryParse(_y.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var y))
            {
                errors.Add("Form.Y");
            }

            if (errors.Count == 0)
            {
                position = new ScreenPoint(int.Parse(_x.Trim(), CultureInfo.InvariantCulture), int.Parse(_y.Trim(), CultureInfo.InvariantCulture));
            }
        }

        var count = 1;
        if ((IsPositionsMode || type == SequenceActionType.Click)
            && (!int.TryParse(_clickCount.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out count)
                || count is < 1 or > ClickSequence.MaximumClickCount))
        {
            errors.Add("Form.Count");
        }

        var hold = TimeSpan.Zero;
        if (usesHold && !Hold.TryGetValue(out hold))
        {
            errors.Add("Form.Hold");
        }

        if (!Delay.TryGetValue(out var delay))
        {
            errors.Add("Form.Delay");
        }

        if (errors.Count > 0)
        {
            return false;
        }

        var usesButton = IsPositionsMode || type is SequenceActionType.Click or SequenceActionType.Hold or SequenceActionType.Release;
        action = new SequenceAction(
            type,
            position,
            usesButton ? _button : MouseButton.Left,
            type == SequenceActionType.Click ? _clickType : ClickType.Single,
            type == SequenceActionType.Click ? count : 1,
            usesHold ? hold : TimeSpan.Zero,
            delay);
        return true;
    }

    private bool SetForm<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (!SetProperty(ref field, value, name))
        {
            return false;
        }

        OnFormChanged();
        return true;
    }

    private void OnFormChanged()
    {
        OnPropertyChanged(nameof(HoldLabel));
        UpdateFormError();
        NotifyCommands();
    }

    private void UpdateFormError()
    {
        TryBuild(out _, out var errors);
        var text = string.Join(Environment.NewLine, errors.Select(code => _localization.GetString($"Sequence.{code}")));
        if (_formError != text)
        {
            _formError = text;
            OnPropertyChanged(nameof(FormError));
            OnPropertyChanged(nameof(HasFormError));
        }
    }

    private void RaiseVisibility()
    {
        OnPropertyChanged(nameof(ShowUseCursor));
        OnPropertyChanged(nameof(ShowPosition));
        OnPropertyChanged(nameof(ShowButton));
        OnPropertyChanged(nameof(ShowClickType));
        OnPropertyChanged(nameof(ShowHold));
        OnPropertyChanged(nameof(HoldLabel));
    }

    private void NotifyCommands()
    {
        _add.RaiseCanExecuteChanged();
        _apply.RaiseCanExecuteChanged();
        _delete.RaiseCanExecuteChanged();
        _duplicate.RaiseCanExecuteChanged();
        _moveUp.RaiseCanExecuteChanged();
        _moveDown.RaiseCanExecuteChanged();
        _clear.RaiseCanExecuteChanged();
        _pick.RaiseCanExecuteChanged();
        _previewPosition.RaiseCanExecuteChanged();
    }
}
