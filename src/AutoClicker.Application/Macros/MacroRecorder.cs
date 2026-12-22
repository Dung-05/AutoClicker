using System.Threading.Channels;
using AutoClicker.Application.Automation;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Macros;
using Microsoft.Extensions.Logging;

namespace AutoClicker.Application.Macros;

/// <summary>
/// Records mouse and (optionally) keyboard input from an <see cref="IInputHook"/>. The hook callback only filters
/// and enqueues into a channel; a separate consumer task builds the actions, so no hook callback does real work.
/// Hooks exist only between <see cref="Start"/> and <see cref="Stop"/>/<see cref="Cancel"/>, and are removed while paused.
/// </summary>
public sealed class MacroRecorder : IMacroRecorder, IDisposable
{
    private readonly IInputHook _hook;
    private readonly IAutomationClock _clock;
    private readonly IReadOnlyList<IRecordingFilter> _filters;
    private readonly ILogger<MacroRecorder> _logger;
    private readonly IAutomationSessionGate? _sessionGate;
    private readonly object _sync = new();

    private RecordingState _state;
    private IDisposable? _recordingLease;
    private RecordingOptions _options = new();
    private Channel<QueuedInput>? _channel;
    private Task? _consumer;
    private List<MacroAction> _actions = [];
    private TimeSpan _startedAt;
    private TimeSpan _pausedTotal;
    private TimeSpan _pausedAt;
    private int _actionCount;
    private string? _lastError;
    private MacroDocument? _lastRecording;
    private int _stopping;

    public MacroRecorder(
        IInputHook hook,
        IAutomationClock clock,
        IEnumerable<IRecordingFilter> filters,
        ILogger<MacroRecorder> logger,
        IAutomationSessionGate? sessionGate = null)
    {
        _hook = hook;
        _clock = clock;
        _filters = filters.ToArray();
        _logger = logger;
        _sessionGate = sessionGate;
    }

    public event EventHandler? StateChanged;

    public RecordingState State
    {
        get { lock (_sync) { return _state; } }
    }

    public int ActionCount => Volatile.Read(ref _actionCount);

    public string? LastError
    {
        get { lock (_sync) { return _lastError; } }
    }

    public MacroDocument? LastRecording
    {
        get { lock (_sync) { return _lastRecording; } }
    }

    public TimeSpan Elapsed
    {
        get
        {
            lock (_sync)
            {
                if (_state == RecordingState.Idle)
                {
                    return TimeSpan.Zero;
                }

                var paused = _pausedTotal + (_state == RecordingState.Paused ? _clock.Elapsed - _pausedAt : TimeSpan.Zero);
                var value = _clock.Elapsed - _startedAt - paused;
                return value < TimeSpan.Zero ? TimeSpan.Zero : value;
            }
        }
    }

    public void Start(RecordingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.RecordMouse && !options.RecordKeyboard)
        {
            throw new ArgumentException("Select at least mouse or keyboard recording.", nameof(options));
        }

        if (options.RecordKeyboard && !options.KeyboardAcknowledged)
        {
            throw new InvalidOperationException("Keyboard recording requires explicit acknowledgement of the privacy warning.");
        }

        lock (_sync)
        {
            if (_state != RecordingState.Idle)
            {
                throw new InvalidOperationException("A recording is already in progress.");
            }

            var lease = _sessionGate?.TryBeginRecording();
            if (_sessionGate is not null && lease is null)
            {
                throw new InvalidOperationException("Recording cannot start while a profile transition or emergency stop is active.");
            }

            _options = options;
            _channel = Channel.CreateUnbounded<QueuedInput>(new UnboundedChannelOptions { SingleReader = true });
            _actions = [];
            _actionCount = 0;
            _lastError = null;
            _lastRecording = null;
            _pausedTotal = TimeSpan.Zero;
            _stopping = 0;
            _startedAt = _clock.Elapsed;
            _hook.InputReceived += OnInput;
            try
            {
                _hook.Install(options.RecordMouse, options.RecordKeyboard);
            }
            catch
            {
                _hook.InputReceived -= OnInput;
                _channel = null;
                lease?.Dispose();
                throw;
            }

            _recordingLease = lease;
            _state = RecordingState.Recording;
            var channel = _channel;
            _consumer = Task.Run(() => ConsumeAsync(channel, options));
        }

        Raise();
    }

    public bool Pause()
    {
        lock (_sync)
        {
            if (_state != RecordingState.Recording)
            {
                return false;
            }

            // Events that arrive after this point are dropped by OnInput, and the hook is removed entirely.
            _state = RecordingState.Paused;
            _pausedAt = _clock.Elapsed;
        }

        // Outside the lock: removing the hook waits for the hook thread, whose callback takes the lock.
        SafeUninstall();
        FlushFilters(writeToChannel: true);
        Raise();
        return true;
    }

    public bool Resume()
    {
        RecordingOptions options;
        lock (_sync)
        {
            if (_state != RecordingState.Paused)
            {
                return false;
            }

            options = _options;
        }

        try
        {
            _hook.Install(options.RecordMouse, options.RecordKeyboard);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "The input hook could not be reinstalled on resume.");
            lock (_sync)
            {
                _lastError = exception.Message;
            }

            return false;
        }

        var stale = false;
        lock (_sync)
        {
            if (_state != RecordingState.Paused)
            {
                stale = true;
            }
            else
            {
                _pausedTotal += _clock.Elapsed - _pausedAt;
                _state = RecordingState.Recording;
            }
        }

        if (stale)
        {
            SafeUninstall();
            return false;
        }

        Raise();
        return true;
    }

    public MacroDocument? Stop() => Finish(keep: true);

    public void Cancel() => Finish(keep: false);

    public void Dispose()
    {
        Finish(keep: false);
    }

    private MacroDocument? Finish(bool keep)
    {
        Channel<QueuedInput>? channel;
        Task? consumer;
        lock (_sync)
        {
            if (_state == RecordingState.Idle || Interlocked.Exchange(ref _stopping, 1) == 1)
            {
                return null;
            }

            channel = _channel;
            consumer = _consumer;
            _state = RecordingState.Idle;
        }

        SafeUninstall();
        _hook.InputReceived -= OnInput;
        FlushFilters(writeToChannel: keep);
        channel?.Writer.TryComplete();
        try
        {
            consumer?.GetAwaiter().GetResult();
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "The recording consumer failed.");
        }

        MacroDocument? document = null;
        IDisposable? lease;
        lock (_sync)
        {
            if (keep)
            {
                document = new MacroDocument
                {
                    Name = string.Empty,
                    CreatedUtc = DateTimeOffset.UtcNow,
                    Actions = _actions.ToArray()
                };
                _lastRecording = document;
            }

            _channel = null;
            _consumer = null;
            lease = _recordingLease;
            _recordingLease = null;
        }

        lease?.Dispose();

        Raise();
        return document;
    }

    private void SafeUninstall()
    {
        try
        {
            _hook.Uninstall();
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "The input hook could not be removed.");
            _lastError = exception.Message;
        }
    }

    // Runs on the hook thread: only filtering and a channel write, nothing else.
    private void OnInput(object? sender, RawInputEvent input)
    {
        if (input.Injected)
        {
            return;
        }

        var batch = new List<RawInputEvent>(2) { input };
        var next = new List<RawInputEvent>(2);
        foreach (var filter in _filters)
        {
            next.Clear();
            foreach (var item in batch)
            {
                filter.Filter(item, next);
            }

            if (next.Count == 0)
            {
                return;
            }

            (batch, next) = (next, batch);
        }

        lock (_sync)
        {
            if (_state != RecordingState.Recording || _channel is not { } channel)
            {
                return;
            }

            foreach (var item in batch)
            {
                channel.Writer.TryWrite(new QueuedInput(item, item.Timestamp - _pausedTotal - _startedAt));
            }
        }
    }

    private void FlushFilters(bool writeToChannel)
    {
        if (_filters.Count == 0)
        {
            return;
        }

        var batch = new List<RawInputEvent>();
        var next = new List<RawInputEvent>();
        for (var i = 0; i < _filters.Count; i++)
        {
            var flushed = new List<RawInputEvent>();
            _filters[i].Flush(flushed);
            if (flushed.Count == 0)
            {
                continue;
            }

            for (var j = i + 1; j < _filters.Count; j++)
            {
                next.Clear();
                foreach (var item in flushed)
                {
                    _filters[j].Filter(item, next);
                }

                (flushed, next) = (next, flushed);
            }

            batch.AddRange(flushed);
        }

        if (!writeToChannel || batch.Count == 0)
        {
            return;
        }

        lock (_sync)
        {
            if (_channel is not { } channel)
            {
                return;
            }

            foreach (var item in batch)
            {
                channel.Writer.TryWrite(new QueuedInput(item, item.Timestamp - _pausedTotal - _startedAt));
            }
        }
    }

    private async Task ConsumeAsync(Channel<QueuedInput> channel, RecordingOptions options)
    {
        var state = new BuildState();
        try
        {
            await foreach (var item in channel.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                Process(item, options, state);
            }

            // Anything still pressed gets a matching release so playback never leaves inputs held.
            foreach (var button in state.HeldButtons.ToArray())
            {
                Add(state, new MacroAction { Type = MacroActionType.MouseUp, Button = button, Position = state.LastPosition }, state.LastEffective);
            }

            foreach (var key in state.HeldKeys.ToArray())
            {
                Add(state, new MacroAction { Type = MacroActionType.KeyUp, VirtualKey = key.Key, IsExtendedKey = key.Value }, state.LastEffective);
            }

            if (_actions.Count > 0)
            {
                _actions[0] = _actions[0] with { DelayBefore = TimeSpan.Zero };
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Recording processing failed.");
            lock (_sync)
            {
                _lastError = exception.Message;
            }
        }
    }

    private void Process(QueuedInput item, RecordingOptions options, BuildState state)
    {
        var input = item.Input;
        var effective = item.Effective;
        switch (input.Kind)
        {
            case RawInputKind.MouseMove:
                if (!options.RecordMouse || !options.RecordMovement)
                {
                    return;
                }

                if (state.LastMove is { } last)
                {
                    var dx = input.Position.X - last.Position.X;
                    var dy = input.Position.Y - last.Position.Y;
                    if (effective - last.At < options.MoveInterval
                        || (long)dx * dx + (long)dy * dy < (long)options.MinMoveDistance * options.MinMoveDistance)
                    {
                        state.LastPosition = input.Position;
                        return;
                    }
                }

                state.LastMove = (input.Position, effective);
                state.LastPosition = input.Position;
                Add(state, new MacroAction { Type = MacroActionType.MouseMove, Position = input.Position }, effective);
                break;

            case RawInputKind.MouseDown when options.RecordMouse && input.Button is { } downButton:
                if (!state.HeldButtons.Add(downButton))
                {
                    return;
                }

                state.LastPosition = input.Position;
                state.LastMove = (input.Position, effective);
                state.PendingDown = (downButton, effective);
                Add(state, new MacroAction { Type = MacroActionType.MouseDown, Button = downButton, Position = input.Position }, effective);
                break;

            case RawInputKind.MouseUp when options.RecordMouse && input.Button is { } upButton:
                if (!state.HeldButtons.Remove(upButton))
                {
                    return;
                }

                state.LastPosition = input.Position;
                if (state.PendingDown is { } pending && pending.Button == upButton
                    && _actions.Count > 0 && _actions[^1].Type == MacroActionType.MouseDown)
                {
                    // A Down immediately followed by its Up is one click with a hold duration.
                    var down = _actions[^1];
                    _actions[^1] = down with { Type = MacroActionType.MouseClick, Duration = effective - pending.At };
                    state.LastEffective = effective;
                }
                else
                {
                    Add(state, new MacroAction { Type = MacroActionType.MouseUp, Button = upButton, Position = input.Position }, effective);
                }

                state.PendingDown = null;
                break;

            case RawInputKind.KeyDown when options.RecordKeyboard:
                if (state.HeldKeys.ContainsKey(input.VirtualKey))
                {
                    return;
                }

                state.HeldKeys[input.VirtualKey] = input.IsExtended;
                state.PendingDown = null;
                Add(state, new MacroAction
                {
                    Type = MacroActionType.KeyDown,
                    VirtualKey = input.VirtualKey,
                    IsExtendedKey = input.IsExtended,
                    Modifiers = CurrentModifiers(state, input.VirtualKey)
                }, effective);
                break;

            case RawInputKind.KeyUp when options.RecordKeyboard:
                if (!state.HeldKeys.Remove(input.VirtualKey))
                {
                    return;
                }

                state.PendingDown = null;
                Add(state, new MacroAction
                {
                    Type = MacroActionType.KeyUp,
                    VirtualKey = input.VirtualKey,
                    IsExtendedKey = input.IsExtended,
                    Modifiers = CurrentModifiers(state, input.VirtualKey)
                }, effective);
                break;
        }
    }

    private void Add(BuildState state, MacroAction action, TimeSpan effective)
    {
        var delay = state.HasAction ? effective - state.LastEffective : TimeSpan.Zero;
        if (delay < TimeSpan.Zero)
        {
            delay = TimeSpan.Zero;
        }

        state.HasAction = true;
        state.LastEffective = effective;
        _actions.Add(action with { DelayBefore = delay });
        Volatile.Write(ref _actionCount, _actions.Count);
    }

    private static HotkeyModifiers CurrentModifiers(BuildState state, int justChanged)
    {
        var modifiers = HotkeyModifiers.None;
        foreach (var key in state.HeldKeys.Keys)
        {
            modifiers |= ToModifier(key);
        }

        return modifiers | ToModifier(justChanged);
    }

    internal static HotkeyModifiers ToModifier(int virtualKey) => virtualKey switch
    {
        0x10 or 0xA0 or 0xA1 => HotkeyModifiers.Shift,
        0x11 or 0xA2 or 0xA3 => HotkeyModifiers.Control,
        0x12 or 0xA4 or 0xA5 => HotkeyModifiers.Alt,
        0x5B or 0x5C => HotkeyModifiers.Windows,
        _ => HotkeyModifiers.None
    };

    private void Raise()
    {
        try
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "A recorder state subscriber failed.");
        }
    }

    private readonly record struct QueuedInput(RawInputEvent Input, TimeSpan Effective);

    private sealed class BuildState
    {
        public HashSet<MouseButton> HeldButtons { get; } = [];

        public Dictionary<int, bool> HeldKeys { get; } = [];

        public (MouseButton Button, TimeSpan At)? PendingDown { get; set; }

        public (ScreenPoint Position, TimeSpan At)? LastMove { get; set; }

        public ScreenPoint LastPosition { get; set; }

        public TimeSpan LastEffective { get; set; }

        public bool HasAction { get; set; }
    }
}
