using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Localization;
using AutoClicker.Application.Macros;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Macros;
using MouseButton = AutoClicker.Core.Automation.MouseButton;

namespace AutoClicker.App.ViewModels;

public sealed class MacroActionRowViewModel(
    int index,
    MacroAction action,
    TimeSpan startOffset,
    string description)
{
    public int Index { get; } = index;

    public int DisplayNumber => Index + 1;

    public MacroAction Action { get; } = action;

    public TimeSpan StartOffset { get; } = startOffset;

    public string DelayText => $"{(int)Math.Round(Action.DelayBefore.TotalMilliseconds)} ms";

    public string OffsetText => $"+{(int)Math.Round(StartOffset.TotalMilliseconds)} ms";

    public string Description { get; } = description;
}

public sealed class MacroTimelineViewModel : ObservableObject
{
    private readonly MacroTimelineEditor _editor = new();
    private readonly ILocalizationService _localization;
    private readonly IPositionPicker? _picker;
    private readonly Action _changed;

    private readonly RelayCommand _addAction;
    private readonly RelayCommand _applyAction;
    private readonly RelayCommand _deleteAction;
    private readonly RelayCommand _duplicateAction;
    private readonly RelayCommand _moveUp;
    private readonly RelayCommand _moveDown;
    private readonly RelayCommand _undo;
    private readonly RelayCommand _redo;
    private readonly RelayCommand _pickPosition;

    private int _selectedIndex = -1;
    private bool _isLocked;
    private bool _isPicking;

    private MacroActionType _actionType = MacroActionType.MouseClick;
    private string _delayBeforeMsText = "0";
    private bool _useCursorPosition;
    private string _xText = "0";
    private string _yText = "0";
    private MouseButton _button = MouseButton.Left;
    private string _durationMsText = "20";
    private string _virtualKeyText = "65";
    private bool _isExtendedKey;
    private bool _modControl;
    private bool _modShift;
    private bool _modAlt;
    private bool _modWin;
    private string _formError = string.Empty;

    public MacroTimelineViewModel(
        ILocalizationService localization,
        IPositionPicker? picker,
        Action changed)
    {
        _localization = localization;
        _picker = picker;
        _changed = changed;

        ActionTypeOptions = Enum.GetValues<MacroActionType>()
            .Select(t => new SelectableOptionViewModel<MacroActionType>(t, t.ToString()))
            .ToArray();
        ButtonOptions =
        [
            new(MouseButton.Left, localization.GetString("Mouse.Left")),
            new(MouseButton.Right, localization.GetString("Mouse.Right")),
            new(MouseButton.Middle, localization.GetString("Mouse.Middle"))
        ];

        _addAction = new RelayCommand(AddAction, () => !_isLocked && TryBuildAction(out _));
        _applyAction = new RelayCommand(ApplyAction, () => !_isLocked && _selectedIndex >= 0 && TryBuildAction(out _));
        _deleteAction = new RelayCommand(DeleteAction, () => !_isLocked && _selectedIndex >= 0);
        _duplicateAction = new RelayCommand(DuplicateAction, () => !_isLocked && _selectedIndex >= 0);
        _moveUp = new RelayCommand(() => MoveSelected(-1), () => !_isLocked && _selectedIndex > 0);
        _moveDown = new RelayCommand(() => MoveSelected(1), () => !_isLocked && _selectedIndex >= 0 && _selectedIndex < _editor.Actions.Count - 1);
        _undo = new RelayCommand(Undo, () => !_isLocked && _editor.CanUndo);
        _redo = new RelayCommand(Redo, () => !_isLocked && _editor.CanRedo);
        _pickPosition = new RelayCommand(() => _ = PickPositionAsync(), () => !_isLocked && !_isPicking && _picker is not null && SupportsPosition);
    }

    public ObservableCollection<MacroActionRowViewModel> Rows { get; } = [];

    public IReadOnlyList<SelectableOptionViewModel<MacroActionType>> ActionTypeOptions { get; }

    public IReadOnlyList<SelectableOptionViewModel<MouseButton>> ButtonOptions { get; }

    public ICommand AddActionCommand => _addAction;

    public ICommand ApplyActionCommand => _applyAction;

    public ICommand DeleteActionCommand => _deleteAction;

    public ICommand DuplicateActionCommand => _duplicateAction;

    public ICommand MoveUpCommand => _moveUp;

    public ICommand MoveDownCommand => _moveDown;

    public ICommand UndoCommand => _undo;

    public ICommand RedoCommand => _redo;

    public ICommand PickPositionCommand => _pickPosition;

    public Guid? MacroId => _editor.MacroId;

    public string Name => _editor.Name;

    public bool IsDirty => _editor.IsDirty;

    public bool HasActions => _editor.Actions.Count > 0;

    public bool CanUndo => _editor.CanUndo;

    public bool CanRedo => _editor.CanRedo;

    public bool IsLocked
    {
        get => _isLocked;
        set
        {
            if (SetProperty(ref _isLocked, value))
            {
                OnPropertyChanged(nameof(IsEditingEnabled));
                RefreshCommands();
            }
        }
    }

    public bool IsEditingEnabled => !_isLocked;

    public string SummaryText => string.Format(
        CultureInfo.CurrentCulture,
        _localization.GetString("Macro.Timeline.Summary"),
        _editor.Actions.Count,
        (long)Math.Round(_editor.TotalDuration.TotalMilliseconds));

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (SetProperty(ref _selectedIndex, value))
            {
                OnPropertyChanged(nameof(SelectedRow));
                if (value >= 0 && value < _editor.Actions.Count)
                {
                    LoadIntoProperties(_editor.Actions[value]);
                }

                RefreshCommands();
            }
        }
    }

    public MacroActionRowViewModel? SelectedRow
    {
        get => _selectedIndex >= 0 && _selectedIndex < Rows.Count ? Rows[_selectedIndex] : null;
        set => SelectedIndex = value?.Index ?? -1;
    }

    public MacroActionType ActionType
    {
        get => _actionType;
        set
        {
            if (SetProperty(ref _actionType, value))
            {
                OnPropertyChanged(nameof(SupportsPosition));
                OnPropertyChanged(nameof(SupportsButton));
                OnPropertyChanged(nameof(SupportsDuration));
                OnPropertyChanged(nameof(SupportsKey));
                OnPropertyChanged(nameof(RequiresPosition));
                ValidateForm();
            }
        }
    }

    public bool SupportsPosition => _actionType is MacroActionType.MouseMove or MacroActionType.MouseDown or MacroActionType.MouseUp or MacroActionType.MouseClick;

    public bool RequiresPosition => _actionType == MacroActionType.MouseMove;

    public bool SupportsButton => _actionType is MacroActionType.MouseDown or MacroActionType.MouseUp or MacroActionType.MouseClick;

    public bool SupportsDuration => _actionType == MacroActionType.MouseClick;

    public bool SupportsKey => _actionType is MacroActionType.KeyDown or MacroActionType.KeyUp;

    public string DelayBeforeMsText
    {
        get => _delayBeforeMsText;
        set { if (SetProperty(ref _delayBeforeMsText, value)) ValidateForm(); }
    }

    public bool UseCursorPosition
    {
        get => _useCursorPosition;
        set { if (SetProperty(ref _useCursorPosition, value)) ValidateForm(); }
    }

    public string XText
    {
        get => _xText;
        set { if (SetProperty(ref _xText, value)) ValidateForm(); }
    }

    public string YText
    {
        get => _yText;
        set { if (SetProperty(ref _yText, value)) ValidateForm(); }
    }

    public MouseButton Button
    {
        get => _button;
        set { if (SetProperty(ref _button, value)) ValidateForm(); }
    }

    public string DurationMsText
    {
        get => _durationMsText;
        set { if (SetProperty(ref _durationMsText, value)) ValidateForm(); }
    }

    public string VirtualKeyText
    {
        get => _virtualKeyText;
        set { if (SetProperty(ref _virtualKeyText, value)) ValidateForm(); }
    }

    public bool IsExtendedKey
    {
        get => _isExtendedKey;
        set { if (SetProperty(ref _isExtendedKey, value)) ValidateForm(); }
    }

    public bool ModControl
    {
        get => _modControl;
        set { if (SetProperty(ref _modControl, value)) ValidateForm(); }
    }

    public bool ModShift
    {
        get => _modShift;
        set { if (SetProperty(ref _modShift, value)) ValidateForm(); }
    }

    public bool ModAlt
    {
        get => _modAlt;
        set { if (SetProperty(ref _modAlt, value)) ValidateForm(); }
    }

    public bool ModWin
    {
        get => _modWin;
        set { if (SetProperty(ref _modWin, value)) ValidateForm(); }
    }

    public string FormError
    {
        get => _formError;
        private set
        {
            if (SetProperty(ref _formError, value))
            {
                OnPropertyChanged(nameof(HasFormError));
            }
        }
    }

    public bool HasFormError => !string.IsNullOrEmpty(_formError);

    public void LoadStored(StoredMacro macro)
    {
        _editor.Load(macro);
        RebuildRows(_editor.Actions.Count > 0 ? 0 : -1);
    }

    public void LoadNew(MacroDocument document, bool dirty = true)
    {
        _editor.LoadNew(document, dirty);
        RebuildRows(_editor.Actions.Count > 0 ? 0 : -1);
    }

    public void MarkSaved(StoredMacro macro)
    {
        _editor.MarkSaved(macro);
        OnPropertyChanged(nameof(MacroId));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(IsDirty));
        RefreshCommands();
    }

    public void SyncRenamed(string name)
    {
        if (_editor.MacroId is { } id)
        {
            var doc = new MacroDocument
            {
                Version = MacroDocument.CurrentVersion,
                Name = name,
                CreatedUtc = _editor.CreatedUtc,
                Actions = _editor.Actions.ToArray()
            };
            _editor.MarkSaved(new StoredMacro(id, doc, DateTimeOffset.UtcNow));
            OnPropertyChanged(nameof(Name));
        }
    }

    public MacroDocument ToDocument() => _editor.ToDocument();

    public void RefreshLocalization()
    {
        foreach (var option in ButtonOptions)
        {
            option.DisplayName = _localization.GetString($"Mouse.{option.Value}");
        }

        RebuildRows(_selectedIndex);
    }

    private void AddAction()
    {
        if (!TryBuildAction(out var action))
        {
            return;
        }

        var insertAt = _selectedIndex >= 0 ? _selectedIndex + 1 : _editor.Actions.Count;
        var index = _editor.AddAction(action, insertAt);
        RebuildRows(index);
        _changed();
    }

    private void ApplyAction()
    {
        if (_selectedIndex < 0 || !TryBuildAction(out var action))
        {
            return;
        }

        _editor.UpdateAction(_selectedIndex, action);
        RebuildRows(_selectedIndex);
        _changed();
    }

    private void DeleteAction()
    {
        if (_selectedIndex < 0)
        {
            return;
        }

        var next = _selectedIndex;
        _editor.DeleteAction(_selectedIndex);
        if (next >= _editor.Actions.Count)
        {
            next = _editor.Actions.Count - 1;
        }

        RebuildRows(next);
        _changed();
    }

    private void DuplicateAction()
    {
        if (_selectedIndex < 0)
        {
            return;
        }

        var index = _editor.DuplicateAction(_selectedIndex);
        RebuildRows(index);
        _changed();
    }

    private void MoveSelected(int delta)
    {
        var target = _selectedIndex + delta;
        if (_selectedIndex < 0 || target < 0 || target >= _editor.Actions.Count)
        {
            return;
        }

        _editor.MoveAction(_selectedIndex, target);
        RebuildRows(target);
        _changed();
    }

    private void Undo()
    {
        if (!_editor.Undo())
        {
            return;
        }

        var next = Math.Min(_selectedIndex, _editor.Actions.Count - 1);
        RebuildRows(next);
        _changed();
    }

    private void Redo()
    {
        if (!_editor.Redo())
        {
            return;
        }

        var next = Math.Min(_selectedIndex, _editor.Actions.Count - 1);
        RebuildRows(next);
        _changed();
    }

    private async Task PickPositionAsync()
    {
        if (_picker is null || _isPicking)
        {
            return;
        }

        _isPicking = true;
        RefreshCommands();
        try
        {
            var picked = await _picker.PickAsync();
            if (picked is { } point)
            {
                UseCursorPosition = false;
                XText = point.X.ToString(CultureInfo.InvariantCulture);
                YText = point.Y.ToString(CultureInfo.InvariantCulture);
            }
        }
        finally
        {
            _isPicking = false;
            RefreshCommands();
        }
    }

    private void LoadIntoProperties(MacroAction action)
    {
        _actionType = action.Type;
        _delayBeforeMsText = ((long)Math.Round(action.DelayBefore.TotalMilliseconds)).ToString(CultureInfo.InvariantCulture);
        _useCursorPosition = action.Position is null;
        _xText = (action.Position?.X ?? 0).ToString(CultureInfo.InvariantCulture);
        _yText = (action.Position?.Y ?? 0).ToString(CultureInfo.InvariantCulture);
        _button = action.Button ?? MouseButton.Left;
        _durationMsText = ((long)Math.Round((action.Duration ?? TimeSpan.Zero).TotalMilliseconds)).ToString(CultureInfo.InvariantCulture);
        _virtualKeyText = (action.VirtualKey ?? 65).ToString(CultureInfo.InvariantCulture);
        _isExtendedKey = action.IsExtendedKey;
        _modControl = action.Modifiers.HasFlag(HotkeyModifiers.Control);
        _modShift = action.Modifiers.HasFlag(HotkeyModifiers.Shift);
        _modAlt = action.Modifiers.HasFlag(HotkeyModifiers.Alt);
        _modWin = action.Modifiers.HasFlag(HotkeyModifiers.Windows);

        OnPropertyChanged(nameof(ActionType));
        OnPropertyChanged(nameof(SupportsPosition));
        OnPropertyChanged(nameof(RequiresPosition));
        OnPropertyChanged(nameof(SupportsButton));
        OnPropertyChanged(nameof(SupportsDuration));
        OnPropertyChanged(nameof(SupportsKey));
        OnPropertyChanged(nameof(DelayBeforeMsText));
        OnPropertyChanged(nameof(UseCursorPosition));
        OnPropertyChanged(nameof(XText));
        OnPropertyChanged(nameof(YText));
        OnPropertyChanged(nameof(Button));
        OnPropertyChanged(nameof(DurationMsText));
        OnPropertyChanged(nameof(VirtualKeyText));
        OnPropertyChanged(nameof(IsExtendedKey));
        OnPropertyChanged(nameof(ModControl));
        OnPropertyChanged(nameof(ModShift));
        OnPropertyChanged(nameof(ModAlt));
        OnPropertyChanged(nameof(ModWin));
        ValidateForm();
    }

    private bool TryBuildAction(out MacroAction action)
    {
        action = default!;
        if (!long.TryParse(_delayBeforeMsText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var delayMs) || delayMs < 0)
        {
            return false;
        }

        ScreenPoint? position = null;
        if (SupportsPosition && (!_useCursorPosition || RequiresPosition))
        {
            if (!int.TryParse(_xText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var x)
                || !int.TryParse(_yText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var y))
            {
                return false;
            }

            position = new ScreenPoint(x, y);
        }

        TimeSpan? duration = null;
        if (SupportsDuration)
        {
            if (!long.TryParse(_durationMsText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var durMs) || durMs < 0)
            {
                return false;
            }

            duration = TimeSpan.FromMilliseconds(durMs);
        }

        int? vk = null;
        if (SupportsKey)
        {
            if (!int.TryParse(_virtualKeyText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedVk)
                || parsedVk < 1 || parsedVk > 254)
            {
                return false;
            }

            vk = parsedVk;
        }

        var mods = HotkeyModifiers.None;
        if (_modControl) mods |= HotkeyModifiers.Control;
        if (_modShift) mods |= HotkeyModifiers.Shift;
        if (_modAlt) mods |= HotkeyModifiers.Alt;
        if (_modWin) mods |= HotkeyModifiers.Windows;

        action = new MacroAction
        {
            Type = _actionType,
            DelayBefore = TimeSpan.FromMilliseconds(delayMs),
            Position = position,
            Button = SupportsButton ? _button : null,
            VirtualKey = vk,
            IsExtendedKey = SupportsKey && _isExtendedKey,
            Modifiers = SupportsKey ? mods : HotkeyModifiers.None,
            Duration = duration
        };

        return MacroTiming.ValidateAction(action).Count == 0;
    }

    private void ValidateForm()
    {
        FormError = TryBuildAction(out _) ? string.Empty : _localization.GetString("Macro.Timeline.Error.InvalidAction");
        RefreshCommands();
    }

    private void RebuildRows(int selectIndex)
    {
        Rows.Clear();
        var offsets = MacroTiming.ComputeStartOffsets(_editor.Actions);
        var currentCursorText = _localization.GetString("Position.CurrentCursor");
        for (var i = 0; i < _editor.Actions.Count; i++)
        {
            var a = _editor.Actions[i];
            Rows.Add(new MacroActionRowViewModel(i, a, offsets[i], MacroActionFormatter.Describe(a, _localization, currentCursorText)));
        }

        _selectedIndex = selectIndex >= 0 && selectIndex < Rows.Count ? selectIndex : -1;
        OnPropertyChanged(nameof(SelectedIndex));
        OnPropertyChanged(nameof(SelectedRow));
        if (_selectedIndex >= 0)
        {
            LoadIntoProperties(_editor.Actions[_selectedIndex]);
        }

        OnPropertyChanged(nameof(MacroId));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(HasActions));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(SummaryText));
        RefreshCommands();
    }

    private void RefreshCommands()
    {
        _addAction.RaiseCanExecuteChanged();
        _applyAction.RaiseCanExecuteChanged();
        _deleteAction.RaiseCanExecuteChanged();
        _duplicateAction.RaiseCanExecuteChanged();
        _moveUp.RaiseCanExecuteChanged();
        _moveDown.RaiseCanExecuteChanged();
        _undo.RaiseCanExecuteChanged();
        _redo.RaiseCanExecuteChanged();
        _pickPosition.RaiseCanExecuteChanged();
    }
}
