using AutoClicker.Core.Automation;
using AutoClicker.Core.Macros;

namespace AutoClicker.Application.Macros;

/// <summary>Sends keyboard input using virtual-key codes (never translated text).</summary>
public interface IKeyboardInput
{
    void KeyDown(int virtualKey, bool extended);

    void KeyUp(int virtualKey, bool extended);
}

public enum RawInputKind
{
    MouseMove,
    MouseDown,
    MouseUp,
    KeyDown,
    KeyUp
}

/// <param name="Timestamp">Same timebase as <see cref="Automation.IAutomationClock.Elapsed"/>.</param>
/// <param name="Injected">True for events produced by SendInput (including this application's own playback).</param>
public readonly record struct RawInputEvent(
    RawInputKind Kind,
    TimeSpan Timestamp,
    ScreenPoint Position = default,
    MouseButton? Button = null,
    int VirtualKey = 0,
    bool IsExtended = false,
    bool Injected = false);

/// <summary>
/// Source of low-level input events. Callbacks run on the hook thread and must only enqueue.
/// Implementations install native hooks only inside <see cref="Install"/> and remove them in <see cref="Uninstall"/>.
/// </summary>
public interface IInputHook : IDisposable
{
    bool IsInstalled { get; }

    event EventHandler<RawInputEvent>? InputReceived;

    /// <exception cref="InvalidOperationException">A hook is already installed.</exception>
    void Install(bool mouse, bool keyboard);

    void Uninstall();
}

/// <summary>Excludes events that must never be recorded (for example this application's own UI or hotkeys).</summary>
public interface IRecordingFilter
{
    bool ShouldIgnore(RawInputEvent input);

    void Filter(RawInputEvent input, List<RawInputEvent> output)
    {
        if (!ShouldIgnore(input))
        {
            output.Add(input);
        }
    }

    void Flush(List<RawInputEvent> output) { }
}

public enum RecordingState
{
    Idle,
    Recording,
    Paused
}

public sealed record RecordingOptions
{
    public bool RecordMouse { get; init; } = true;

    public bool RecordMovement { get; init; } = true;

    public bool RecordKeyboard { get; init; }

    /// <summary>The user explicitly confirmed the keyboard-recording privacy warning.</summary>
    public bool KeyboardAcknowledged { get; init; }

    /// <summary>Minimum time between two recorded movement samples.</summary>
    public TimeSpan MoveInterval { get; init; } = TimeSpan.FromMilliseconds(20);

    /// <summary>Movements shorter than this many pixels from the last sample are dropped.</summary>
    public int MinMoveDistance { get; init; } = 2;
}

public interface IMacroRecorder
{
    RecordingState State { get; }

    TimeSpan Elapsed { get; }

    int ActionCount { get; }

    string? LastError { get; }

    /// <summary>The macro produced by the most recent finished recording.</summary>
    MacroDocument? LastRecording { get; }

    event EventHandler? StateChanged;

    void Start(RecordingOptions options);

    bool Pause();

    bool Resume();

    /// <summary>Stops recording, uninstalls hooks and returns the recorded macro.</summary>
    MacroDocument? Stop();

    /// <summary>Stops recording and discards everything.</summary>
    void Cancel();
}

public enum MacroPlaybackMode
{
    Once,
    Repeat,
    Infinite
}

public sealed record MacroPlaybackSettings
{
    public const double MinSpeed = 0.1;
    public const double MaxSpeed = 10;

    public MacroPlaybackMode Mode { get; init; } = MacroPlaybackMode.Once;

    public int Count { get; init; } = 1;

    /// <summary>Time scale: 2.0 plays twice as fast, 0.5 half as fast.</summary>
    public double Speed { get; init; } = 1;

    /// <summary>Start paused and execute one action per <see cref="IMacroPlayer.Step"/>.</summary>
    public bool StepMode { get; init; }

    public string? Validate()
    {
        if (double.IsNaN(Speed) || Speed < MinSpeed || Speed > MaxSpeed)
        {
            return "Speed";
        }

        if (Mode == MacroPlaybackMode.Repeat && Count < 1)
        {
            return "Count";
        }

        return null;
    }
}

/// <param name="TotalIterations">Null for infinite playback.</param>
public sealed record MacroPlaybackProgress(
    int Iteration,
    int? TotalIterations,
    int ActionIndex,
    int ActionCount,
    MacroAction? Current);

public interface IMacroPlayer
{
    AutomationState State { get; }

    bool IsStepMode { get; }

    string? LastError { get; }

    MacroPlaybackProgress Progress { get; }

    event EventHandler<Automation.AutomationStateChangedEventArgs>? StateChanged;

    /// <summary>Never faults for runtime errors; they are reported through <see cref="State"/> and <see cref="LastError"/>.</summary>
    Task StartAsync(MacroDocument macro, MacroPlaybackSettings settings, CancellationToken cancellationToken = default);

    bool Pause();

    bool Resume();

    bool Stop();

    /// <summary>In step mode, executes the next action.</summary>
    bool Step();
}

/// <summary>Persistent macro library store with stable <see cref="Guid"/> identities.</summary>
public interface IMacroStore
{
    event EventHandler? Changed;

    IReadOnlyList<MacroSummary> ListSummaries(string? search = null);

    IReadOnlyList<MacroDocument> List();

    StoredMacro? Load(Guid id);

    StoredMacro Create(MacroDocument document);

    StoredMacro Save(StoredMacro macro);

    StoredMacro SaveAs(Guid sourceId, string newName);

    StoredMacro Rename(Guid id, string newName);

    StoredMacro Duplicate(Guid id, string? newName = null);

    bool Delete(Guid id);

    bool ExistsByName(string name, Guid? excludeId = null);
}

public sealed class InMemoryMacroStore : IMacroStore
{
    private readonly object _sync = new();
    private readonly List<StoredMacro> _items = [];

    public event EventHandler? Changed;

    public IReadOnlyList<MacroSummary> ListSummaries(string? search = null)
    {
        lock (_sync)
        {
            IEnumerable<StoredMacro> query = _items;
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(m => m.Document.Name.Contains(term, StringComparison.OrdinalIgnoreCase));
            }

            return query
                .OrderByDescending(m => m.UpdatedUtc)
                .Select(m => m.ToSummary())
                .ToArray();
        }
    }

    public IReadOnlyList<MacroDocument> List()
    {
        lock (_sync)
        {
            return _items.Select(m => m.Document).ToArray();
        }
    }

    public StoredMacro? Load(Guid id)
    {
        lock (_sync)
        {
            return _items.FirstOrDefault(m => m.Id == id);
        }
    }

    public StoredMacro Create(MacroDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var now = DateTimeOffset.UtcNow;
        var stored = new StoredMacro(Guid.NewGuid(), CloneDocument(document), now);
        lock (_sync)
        {
            _items.Add(stored);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return stored;
    }

    public StoredMacro Save(StoredMacro macro)
    {
        ArgumentNullException.ThrowIfNull(macro);
        var updated = new StoredMacro(macro.Id, CloneDocument(macro.Document), DateTimeOffset.UtcNow);
        lock (_sync)
        {
            var index = _items.FindIndex(m => m.Id == macro.Id);
            if (index < 0)
            {
                throw new KeyNotFoundException($"Macro '{macro.Id}' was not found.");
            }

            _items[index] = updated;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return updated;
    }

    public StoredMacro SaveAs(Guid sourceId, string newName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);
        StoredMacro? source;
        lock (_sync)
        {
            source = _items.FirstOrDefault(m => m.Id == sourceId);
        }

        if (source is null)
        {
            throw new KeyNotFoundException($"Macro '{sourceId}' was not found.");
        }

        var copy = new MacroDocument
        {
            Version = source.Document.Version,
            Name = newName.Trim(),
            CreatedUtc = DateTimeOffset.UtcNow,
            Actions = source.Document.Actions.ToArray()
        };
        return Create(copy);
    }

    public StoredMacro Rename(Guid id, string newName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);
        StoredMacro updated;
        lock (_sync)
        {
            var index = _items.FindIndex(m => m.Id == id);
            if (index < 0)
            {
                throw new KeyNotFoundException($"Macro '{id}' was not found.");
            }

            var existing = _items[index];
            var renamedDoc = new MacroDocument
            {
                Version = existing.Document.Version,
                Name = newName.Trim(),
                CreatedUtc = existing.Document.CreatedUtc,
                Actions = existing.Document.Actions.ToArray()
            };
            updated = new StoredMacro(existing.Id, renamedDoc, DateTimeOffset.UtcNow);
            _items[index] = updated;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return updated;
    }

    public StoredMacro Duplicate(Guid id, string? newName = null)
    {
        StoredMacro? existing;
        lock (_sync)
        {
            existing = _items.FirstOrDefault(m => m.Id == id);
        }

        if (existing is null)
        {
            throw new KeyNotFoundException($"Macro '{id}' was not found.");
        }

        var name = string.IsNullOrWhiteSpace(newName)
            ? $"{existing.Document.Name} (Copy)"
            : newName.Trim();

        return SaveAs(id, name);
    }

    public bool Delete(Guid id)
    {
        bool removed;
        lock (_sync)
        {
            var index = _items.FindIndex(m => m.Id == id);
            if (index < 0)
            {
                return false;
            }

            _items.RemoveAt(index);
            removed = true;
        }

        if (removed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    }

    public bool ExistsByName(string name, Guid? excludeId = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var trimmed = name.Trim();
        lock (_sync)
        {
            return _items.Any(m =>
                m.Id != excludeId &&
                string.Equals(m.Document.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        }
    }

    private static MacroDocument CloneDocument(MacroDocument document) => new()
    {
        Version = document.Version,
        Name = document.Name,
        CreatedUtc = document.CreatedUtc,
        Actions = document.Actions.ToArray()
    };
}
