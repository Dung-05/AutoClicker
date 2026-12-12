namespace AutoClicker.Core.Macros;

/// <summary>
/// Timing and validation helpers for macro timelines.
/// Relative <see cref="MacroAction.DelayBefore"/> values mean each action owns its pre-delay,
/// so reordering never produces negative timestamps and preserves <see cref="MacroDocument.TotalDuration"/>.
/// </summary>
public static class MacroTiming
{
    /// <summary>
    /// Computes the cumulative start offset of each action in playback order (before its <see cref="MacroAction.DelayBefore"/>).
    /// </summary>
    public static IReadOnlyList<TimeSpan> ComputeStartOffsets(IReadOnlyList<MacroAction> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        var offsets = new TimeSpan[actions.Count];
        var cumulative = TimeSpan.Zero;
        for (var i = 0; i < actions.Count; i++)
        {
            offsets[i] = cumulative;
            var action = actions[i];
            if (action.DelayBefore > TimeSpan.Zero)
            {
                cumulative += action.DelayBefore;
            }

            if (action.Type == MacroActionType.MouseClick && action.Duration is { } hold && hold > TimeSpan.Zero)
            {
                cumulative += hold;
            }
        }

        return offsets;
    }

    /// <summary>
    /// Computes the cumulative execution timestamp of each action (after its <see cref="MacroAction.DelayBefore"/>).
    /// </summary>
    public static IReadOnlyList<TimeSpan> ComputeActionTimestamps(IReadOnlyList<MacroAction> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        var timestamps = new TimeSpan[actions.Count];
        var cumulative = TimeSpan.Zero;
        for (var i = 0; i < actions.Count; i++)
        {
            var action = actions[i];
            if (action.DelayBefore > TimeSpan.Zero)
            {
                cumulative += action.DelayBefore;
            }

            timestamps[i] = cumulative;

            if (action.Type == MacroActionType.MouseClick && action.Duration is { } hold && hold > TimeSpan.Zero)
            {
                cumulative += hold;
            }
        }

        return timestamps;
    }

    /// <summary>
    /// Validates a single action for timeline editing.
    /// </summary>
    public static IReadOnlyList<string> ValidateAction(MacroAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var errors = new List<string>();
        if (action.DelayBefore < TimeSpan.Zero)
        {
            errors.Add("NegativeDelay");
        }

        switch (action.Type)
        {
            case MacroActionType.MouseMove:
                if (action.Position is null)
                {
                    errors.Add("MissingPosition");
                }

                break;

            case MacroActionType.MouseDown:
            case MacroActionType.MouseUp:
            case MacroActionType.MouseClick:
                if (action.Button is null)
                {
                    errors.Add("MissingButton");
                }

                if (action.Type == MacroActionType.MouseClick && action.Duration is { } d && d < TimeSpan.Zero)
                {
                    errors.Add("NegativeDuration");
                }

                break;

            case MacroActionType.KeyDown:
            case MacroActionType.KeyUp:
                if (action.VirtualKey is not (>= 1 and <= 254))
                {
                    errors.Add("InvalidKey");
                }

                break;
        }

        return errors;
    }
}
