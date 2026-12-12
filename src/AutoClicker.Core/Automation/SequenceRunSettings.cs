namespace AutoClicker.Core.Automation;

public enum RepeatMode
{
    Once,
    Count,
    Infinite
}

public enum SequenceEndReason
{
    None,
    Finished,
    DurationLimit,
    SequenceLimit,
    UserStopped,
    Error
}

/// <summary>
/// Immutable execution snapshot of an advanced run.
/// <para>
/// A <b>pass</b> is one complete run through every action of the sequence. <see cref="RepeatCount"/> is the number of
/// passes in <see cref="RepeatMode.Count"/> mode. <see cref="StopAfterSequences"/> counts completed passes and
/// <see cref="StopAfterDuration"/> measures active running time (the start delay and paused time are excluded).
/// The run ends as soon as the first of repetition, pass limit or duration limit is reached.
/// </para>
/// </summary>
public sealed record SequenceRunSettings(
    ClickSequence Sequence,
    RepeatMode RepeatMode = RepeatMode.Once,
    int RepeatCount = 1,
    TimeSpan StartDelay = default,
    TimeSpan? StopAfterDuration = null,
    int? StopAfterSequences = null)
{
    public const int MaximumRepeatCount = 1_000_000_000;

    public static readonly TimeSpan MaximumStartDelay = TimeSpan.FromHours(24);

    public static readonly TimeSpan MaximumStopDuration = TimeSpan.FromHours(24 * 7);

    /// <summary>Number of passes, or <see langword="null"/> when repeating until stopped.</summary>
    public int? TotalPasses => RepeatMode switch
    {
        RepeatMode.Once => 1,
        RepeatMode.Count => RepeatCount,
        _ => null
    };

    public IReadOnlyList<SequenceIssue> Validate(ScreenBounds? virtualScreen = null)
    {
        var issues = new List<SequenceIssue>();
        if (!Enum.IsDefined(RepeatMode))
        {
            issues.Add(new("InvalidRepeatMode", ValidationSeverity.Error));
        }

        if (RepeatMode == RepeatMode.Count && RepeatCount is < 1 or > MaximumRepeatCount)
        {
            issues.Add(new("RepeatCountRange", ValidationSeverity.Error));
        }

        if (StartDelay < TimeSpan.Zero || StartDelay > MaximumStartDelay)
        {
            issues.Add(new("StartDelayRange", ValidationSeverity.Error));
        }

        if (StopAfterDuration is { } duration && (duration <= TimeSpan.Zero || duration > MaximumStopDuration))
        {
            issues.Add(new("StopDurationRange", ValidationSeverity.Error));
        }

        if (StopAfterSequences is < 1 or > MaximumRepeatCount)
        {
            issues.Add(new("StopSequencesRange", ValidationSeverity.Error));
        }
        else if (StopAfterSequences is { } limit && TotalPasses is { } passes && limit > passes)
        {
            issues.Add(new("StopSequencesUnreachable", ValidationSeverity.Warning));
        }

        var repeats = TotalPasses != 1;
        issues.AddRange(Sequence.Validate(virtualScreen, repeats));
        return issues;
    }

    public void EnsureValid(ScreenBounds? virtualScreen = null)
    {
        var errors = Validate(virtualScreen).Where(issue => issue.Severity == ValidationSeverity.Error).ToArray();
        if (errors.Length > 0)
        {
            throw new ArgumentException(
                "The sequence settings are invalid: " + string.Join(", ", errors.Select(issue => issue.ActionIndex is { } i ? $"{issue.Code}@{i + 1}" : issue.Code)),
                nameof(SequenceRunSettings));
        }
    }
}
