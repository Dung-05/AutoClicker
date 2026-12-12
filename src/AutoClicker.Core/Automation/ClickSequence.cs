using System.Collections.ObjectModel;

namespace AutoClicker.Core.Automation;

public enum SequenceActionType
{
    Click,
    Hold,
    Release,
    Move,
    Delay
}

/// <summary>
/// One immutable step of a <see cref="ClickSequence"/>.
/// </summary>
/// <param name="Position">Where to move before the action. <see langword="null"/> uses the current cursor position
/// (Click/Hold only); required for <see cref="SequenceActionType.Move"/>.</param>
/// <param name="ClickCount">Number of clicks performed by a Click action. A double click counts as two physical
/// clicks per click, so a Double click with count 3 performs six physical clicks.</param>
/// <param name="HoldDuration">How long each physical click keeps the button down (Click), or how long a Hold keeps it
/// down. A Hold with a zero duration keeps the button down until a matching Release action.</param>
/// <param name="DelayAfter">Wait after the action finishes and before the next action starts. For a Delay action this
/// is the delay itself.</param>
public sealed record SequenceAction(
    SequenceActionType Type,
    ScreenPoint? Position = null,
    MouseButton Button = MouseButton.Left,
    ClickType ClickType = ClickType.Single,
    int ClickCount = 1,
    TimeSpan HoldDuration = default,
    TimeSpan DelayAfter = default)
{
    public int PhysicalClicks => Type == SequenceActionType.Click ? ClickCount * (ClickType == ClickType.Double ? 2 : 1) : 0;
}

/// <param name="Code">Stable identifier; the UI maps it to the localization key <c>Sequence.Issue.{Code}</c>.</param>
/// <param name="ActionIndex">Zero-based index of the offending action, if the issue belongs to one.</param>
public sealed record SequenceIssue(string Code, ValidationSeverity Severity, int? ActionIndex = null);

/// <summary>An ordered, immutable list of actions. A copy of the source actions is taken on construction.</summary>
public sealed class ClickSequence
{
    public const int MaximumActions = 10_000;

    public const int MaximumClickCount = 10_000;

    public static readonly TimeSpan MaximumDuration = TimeSpan.FromHours(24);

    /// <summary>Pause between consecutive physical clicks of one action (also between the two clicks of a double click).</summary>
    public static readonly TimeSpan PhysicalClickGap = TimeSpan.FromMilliseconds(10);

    /// <summary>A sequence that repeats must take at least this long per pass, otherwise it would spin without pause.</summary>
    public static readonly TimeSpan MinimumRepeatingPassDuration = TimeSpan.FromMilliseconds(1);

    public ClickSequence(IEnumerable<SequenceAction> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        Actions = new ReadOnlyCollection<SequenceAction>(actions.ToArray());
    }

    public IReadOnlyList<SequenceAction> Actions { get; }

    /// <summary>Time one pass takes if every wait is honored exactly (explicit-hold waiting is not included).</summary>
    public TimeSpan EstimatedPassDuration
    {
        get
        {
            var total = TimeSpan.Zero;
            foreach (var action in Actions)
            {
                var physical = action.PhysicalClicks;
                if (physical > 0)
                {
                    total += action.HoldDuration * physical + PhysicalClickGap * (physical - 1);
                }
                else if (action.Type == SequenceActionType.Hold)
                {
                    total += action.HoldDuration;
                }

                total += action.DelayAfter;
            }

            return total;
        }
    }

    public IReadOnlyList<SequenceIssue> Validate(ScreenBounds? virtualScreen = null, bool repeats = false)
    {
        var issues = new List<SequenceIssue>();
        if (Actions.Count == 0)
        {
            issues.Add(new("Empty", ValidationSeverity.Error));
            return issues;
        }

        if (Actions.Count > MaximumActions)
        {
            issues.Add(new("TooManyActions", ValidationSeverity.Error));
        }

        var held = new HashSet<MouseButton>();
        for (var index = 0; index < Actions.Count; index++)
        {
            var action = Actions[index];
            void Error(string code) => issues.Add(new(code, ValidationSeverity.Error, index));

            if (!Enum.IsDefined(action.Type))
            {
                Error("InvalidType");
                continue;
            }

            var usesButton = action.Type is SequenceActionType.Click or SequenceActionType.Hold or SequenceActionType.Release;
            if (usesButton && !Enum.IsDefined(action.Button))
            {
                Error("InvalidButton");
                continue;
            }

            if (action.Type == SequenceActionType.Move && action.Position is null)
            {
                Error("MissingPosition");
            }

            if (action.Position is { } position && virtualScreen is { } bounds && !bounds.Contains(position))
            {
                Error("PositionOutOfRange");
            }

            if (action.DelayAfter < TimeSpan.Zero || action.DelayAfter > MaximumDuration)
            {
                Error("DelayRange");
            }

            if (action.Type == SequenceActionType.Delay && action.DelayAfter <= TimeSpan.Zero)
            {
                Error("DelayRequired");
            }

            if (action.Type is SequenceActionType.Click or SequenceActionType.Hold
                && (action.HoldDuration < TimeSpan.Zero || action.HoldDuration > MaximumDuration))
            {
                Error("HoldDurationRange");
            }

            switch (action.Type)
            {
                case SequenceActionType.Click:
                    if (!Enum.IsDefined(action.ClickType))
                    {
                        Error("InvalidClickType");
                    }

                    if (action.ClickCount is < 1 or > MaximumClickCount)
                    {
                        Error("ClickCountRange");
                    }

                    if (held.Contains(action.Button))
                    {
                        Error("ClickWhileHeld");
                    }

                    break;

                case SequenceActionType.Hold:
                    if (held.Contains(action.Button))
                    {
                        Error("HoldAlreadyHeld");
                    }
                    else if (action.HoldDuration == TimeSpan.Zero)
                    {
                        held.Add(action.Button);
                    }

                    break;

                case SequenceActionType.Release:
                    if (!held.Remove(action.Button))
                    {
                        Error("ReleaseNotHeld");
                    }

                    break;
            }
        }

        foreach (var button in held)
        {
            var last = Actions.Count - 1;
            for (var index = last; index >= 0; index--)
            {
                if (Actions[index] is { Type: SequenceActionType.Hold, HoldDuration.Ticks: 0 } hold && hold.Button == button)
                {
                    issues.Add(new("UnreleasedHold", ValidationSeverity.Error, index));
                    break;
                }
            }
        }

        if (repeats
            && !issues.Any(issue => issue.Severity == ValidationSeverity.Error)
            && EstimatedPassDuration < MinimumRepeatingPassDuration)
        {
            issues.Add(new("PassTooShort", ValidationSeverity.Error));
        }

        return issues;
    }
}
