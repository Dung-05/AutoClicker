using AutoClicker.Core.Macros;

namespace AutoClicker.Application.Macros;

/// <summary>
/// Editable macro timeline with full-state Undo/Redo history.
/// Every edit produces a fresh snapshot on the undo stack and clears the redo stack.
/// </summary>
public sealed class MacroTimelineEditor
{
    private sealed record TimelineSnapshot(string Name, MacroAction[] Actions);

    private readonly Stack<TimelineSnapshot> _undo = new();
    private readonly Stack<TimelineSnapshot> _redo = new();
    private readonly List<MacroAction> _actions = [];

    private Guid? _macroId;
    private string _name = string.Empty;
    private DateTimeOffset _createdUtc = DateTimeOffset.UtcNow;
    private bool _isDirty;

    public Guid? MacroId => _macroId;

    public string Name => _name;

    public DateTimeOffset CreatedUtc => _createdUtc;

    public IReadOnlyList<MacroAction> Actions => _actions.AsReadOnly();

    public bool IsDirty => _isDirty;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public TimeSpan TotalDuration => ToDocument().TotalDuration;

    public void Load(StoredMacro macro)
    {
        ArgumentNullException.ThrowIfNull(macro);
        _macroId = macro.Id;
        _name = macro.Document.Name;
        _createdUtc = macro.Document.CreatedUtc;
        _actions.Clear();
        _actions.AddRange(macro.Document.Actions);
        _undo.Clear();
        _redo.Clear();
        _isDirty = false;
    }

    public void LoadNew(MacroDocument document, bool dirty = true)
    {
        ArgumentNullException.ThrowIfNull(document);
        _macroId = null;
        _name = document.Name;
        _createdUtc = document.CreatedUtc;
        _actions.Clear();
        _actions.AddRange(document.Actions);
        _undo.Clear();
        _redo.Clear();
        _isDirty = dirty;
    }

    public void MarkSaved(StoredMacro macro)
    {
        ArgumentNullException.ThrowIfNull(macro);
        _macroId = macro.Id;
        _name = macro.Document.Name;
        _createdUtc = macro.Document.CreatedUtc;
        _isDirty = false;
    }

    public void SetName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var trimmed = name.Trim();
        if (string.Equals(_name, trimmed, StringComparison.Ordinal))
        {
            return;
        }

        PushUndo();
        _name = trimmed;
        _isDirty = true;
    }

    public int AddAction(MacroAction action, int? insertIndex = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        ValidateActionOrThrow(action);

        var index = insertIndex ?? _actions.Count;
        if (index < 0 || index > _actions.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(insertIndex));
        }

        PushUndo();
        _actions.Insert(index, action);
        _isDirty = true;
        return index;
    }

    public void UpdateAction(int index, MacroAction updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        EnsureValidIndex(index);
        ValidateActionOrThrow(updated);

        if (_actions[index] == updated)
        {
            return;
        }

        PushUndo();
        _actions[index] = updated;
        _isDirty = true;
    }

    public void DeleteAction(int index)
    {
        EnsureValidIndex(index);
        PushUndo();
        _actions.RemoveAt(index);
        _isDirty = true;
    }

    public int DuplicateAction(int index)
    {
        EnsureValidIndex(index);
        PushUndo();
        var copy = _actions[index] with { };
        var insertAt = index + 1;
        _actions.Insert(insertAt, copy);
        _isDirty = true;
        return insertAt;
    }

    public void MoveAction(int fromIndex, int toIndex)
    {
        EnsureValidIndex(fromIndex);
        EnsureValidIndex(toIndex);
        if (fromIndex == toIndex)
        {
            return;
        }

        PushUndo();
        var item = _actions[fromIndex];
        _actions.RemoveAt(fromIndex);
        _actions.Insert(toIndex, item);
        _isDirty = true;
    }

    public bool Undo()
    {
        if (_undo.Count == 0)
        {
            return false;
        }

        _redo.Push(CaptureSnapshot());
        RestoreSnapshot(_undo.Pop());
        _isDirty = true;
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0)
        {
            return false;
        }

        _undo.Push(CaptureSnapshot());
        RestoreSnapshot(_redo.Pop());
        _isDirty = true;
        return true;
    }

    /// <summary>Returns an immutable snapshot suitable for playback or persistence.</summary>
    public MacroDocument ToDocument() => new()
    {
        Version = MacroDocument.CurrentVersion,
        Name = _name,
        CreatedUtc = _createdUtc,
        Actions = _actions.ToArray()
    };

    private TimelineSnapshot CaptureSnapshot() => new(_name, _actions.ToArray());

    private void RestoreSnapshot(TimelineSnapshot snapshot)
    {
        _name = snapshot.Name;
        _actions.Clear();
        _actions.AddRange(snapshot.Actions);
    }

    private void PushUndo()
    {
        _undo.Push(CaptureSnapshot());
        _redo.Clear();
    }

    private void EnsureValidIndex(int index)
    {
        if (index < 0 || index >= _actions.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
    }

    private static void ValidateActionOrThrow(MacroAction action)
    {
        var errors = MacroTiming.ValidateAction(action);
        if (errors.Count > 0)
        {
            throw new ArgumentException($"Invalid macro action: {string.Join(", ", errors)}.", nameof(action));
        }
    }
}
