using AutoClicker.Application.Hotkeys;
using AutoClicker.Core.Hotkeys;

namespace AutoClicker.Application.Macros;

/// <summary>
/// Keeps this application's own global hotkey chords out of recordings, so playing a macro can never
/// re-trigger them and partial modifier keys from a hotkey chord do not leak into the recorded macro.
/// A factory is used to avoid a dependency cycle through the controller.
/// </summary>
public sealed class HotkeyRecordingFilter(Func<IHotkeyManager> manager) : IRecordingFilter
{
    private readonly object _sync = new();
    private readonly Dictionary<int, HotkeyModifiers> _heldModifierKeys = [];
    private readonly List<PendingModifier> _pendingModifiers = [];
    private readonly HashSet<int> _suppressedKeys = [];
    private readonly HashSet<int> _suppressedModifierKeys = [];

    public bool ShouldIgnore(RawInputEvent input)
    {
        var output = new List<RawInputEvent>(2);
        Filter(input, output);
        return output.Count == 0;
    }

    public void Filter(RawInputEvent input, List<RawInputEvent> output)
    {
        ArgumentNullException.ThrowIfNull(output);

        lock (_sync)
        {
            if (input.Kind == RawInputKind.MouseMove)
            {
                output.Add(input);
                return;
            }

            if (input.Kind is RawInputKind.MouseDown or RawInputKind.MouseUp)
            {
                FlushPendingModifiers(output);
                output.Add(input);
                return;
            }

            if (input.Kind is not (RawInputKind.KeyDown or RawInputKind.KeyUp))
            {
                output.Add(input);
                return;
            }

            var modifier = ToModifier(input.VirtualKey);
            if (modifier != HotkeyModifiers.None)
            {
                HandleModifier(input, modifier, output);
                return;
            }

            HandleNonModifier(input, output);
        }
    }

    public void Flush(List<RawInputEvent> output)
    {
        ArgumentNullException.ThrowIfNull(output);

        lock (_sync)
        {
            FlushPendingModifiers(output);
            _heldModifierKeys.Clear();
            _suppressedKeys.Clear();
            _suppressedModifierKeys.Clear();
        }
    }

    private void HandleModifier(RawInputEvent input, HotkeyModifiers modifier, List<RawInputEvent> output)
    {
        if (input.Kind == RawInputKind.KeyDown)
        {
            if (_heldModifierKeys.ContainsKey(input.VirtualKey))
            {
                if (_suppressedModifierKeys.Contains(input.VirtualKey) || IsPending(input.VirtualKey))
                {
                    return;
                }

                output.Add(input);
                return;
            }

            _heldModifierKeys[input.VirtualKey] = modifier;
            var current = CurrentModifiers();
            if (CouldStartHotkeyChord(current))
            {
                _pendingModifiers.Add(new PendingModifier(input, modifier));
                return;
            }

            FlushPendingModifiers(output);
            output.Add(input);
            return;
        }

        // KeyUp
        _heldModifierKeys.Remove(input.VirtualKey);
        if (_suppressedModifierKeys.Remove(input.VirtualKey))
        {
            return;
        }

        if (IsPending(input.VirtualKey))
        {
            FlushPendingModifiers(output);
        }

        output.Add(input);
    }

    private void HandleNonModifier(RawInputEvent input, List<RawInputEvent> output)
    {
        if (input.Kind == RawInputKind.KeyDown)
        {
            var current = CurrentModifiers();
            if (TryMatchHotkey(input.VirtualKey, current, out var matched))
            {
                SuppressChordModifiers(matched.Modifiers, output);
                _suppressedKeys.Add(input.VirtualKey);
                return;
            }

            FlushPendingModifiers(output);
            output.Add(input);
            return;
        }

        // KeyUp
        if (_suppressedKeys.Remove(input.VirtualKey))
        {
            return;
        }

        // If Windows RegisterHotKey swallowed KeyDown, KeyUp may still arrive while modifiers are held.
        var active = CurrentModifiers();
        if (active != HotkeyModifiers.None && TryMatchHotkey(input.VirtualKey, active, out var matchedOnUp))
        {
            SuppressChordModifiers(matchedOnUp.Modifiers, output);
            return;
        }

        FlushPendingModifiers(output);
        output.Add(input);
    }

    private void SuppressChordModifiers(HotkeyModifiers chordModifiers, List<RawInputEvent> output)
    {
        for (var i = 0; i < _pendingModifiers.Count; i++)
        {
            var pending = _pendingModifiers[i];
            if ((chordModifiers & pending.Flag) != 0)
            {
                _suppressedModifierKeys.Add(pending.Event.VirtualKey);
            }
            else
            {
                output.Add(pending.Event);
            }
        }

        _pendingModifiers.Clear();
    }

    private void FlushPendingModifiers(List<RawInputEvent> output)
    {
        if (_pendingModifiers.Count == 0)
        {
            return;
        }

        foreach (var pending in _pendingModifiers)
        {
            output.Add(pending.Event);
        }

        _pendingModifiers.Clear();
    }

    private bool IsPending(int virtualKey)
    {
        foreach (var pending in _pendingModifiers)
        {
            if (pending.Event.VirtualKey == virtualKey)
            {
                return true;
            }
        }

        return false;
    }

    private HotkeyModifiers CurrentModifiers()
    {
        var modifiers = HotkeyModifiers.None;
        foreach (var flag in _heldModifierKeys.Values)
        {
            modifiers |= flag;
        }

        return modifiers;
    }

    private bool CouldStartHotkeyChord(HotkeyModifiers current)
    {
        if (current == HotkeyModifiers.None)
        {
            return false;
        }

        foreach (var entry in manager().Entries)
        {
            if (!IsEntryActive(entry) || entry.Binding is not { } binding)
            {
                continue;
            }

            if (binding.Modifiers != HotkeyModifiers.None && (binding.Modifiers & current) == current)
            {
                return true;
            }
        }

        return false;
    }

    private bool TryMatchHotkey(int virtualKey, HotkeyModifiers modifiers, out HotkeyBinding matched)
    {
        foreach (var entry in manager().Entries)
        {
            if (!IsEntryActive(entry) || entry.Binding is not { } binding)
            {
                continue;
            }

            if (binding.VirtualKey == virtualKey && binding.Modifiers == modifiers)
            {
                matched = binding;
                return true;
            }
        }

        matched = default;
        return false;
    }

    private static bool IsEntryActive(HotkeyEntry entry) =>
        entry.IsEnabled && entry.Status != HotkeyStatus.Disabled;

    private static HotkeyModifiers ToModifier(int virtualKey) => virtualKey switch
    {
        0x10 or 0xA0 or 0xA1 => HotkeyModifiers.Shift,
        0x11 or 0xA2 or 0xA3 => HotkeyModifiers.Control,
        0x12 or 0xA4 or 0xA5 => HotkeyModifiers.Alt,
        0x5B or 0x5C => HotkeyModifiers.Windows,
        _ => HotkeyModifiers.None
    };

    private readonly record struct PendingModifier(RawInputEvent Event, HotkeyModifiers Flag);
}
