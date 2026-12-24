using System.Text.Json.Serialization;
using AutoClicker.Core.Automation;

namespace AutoClicker.Core.Profiles;

public enum AutomationSource
{
    Sequence,
    Positions
}

/// <summary>
/// Persisted Basic Auto Click configuration for an <see cref="AutomationProfile"/>.
/// </summary>
public sealed record BasicClickProfileSettings
{
    public MouseButton Button { get; init; } = MouseButton.Left;

    public ClickType ClickType { get; init; } = ClickType.Single;

    public TimeSpan Interval { get; init; } = TimeSpan.FromMilliseconds(100);

    public int ClickCount { get; init; } = 10;

    public bool IsInfinite { get; init; } = true;

    public ClickPositionMode PositionMode { get; init; } = ClickPositionMode.CurrentCursor;

    public ScreenPoint FixedPosition { get; init; }

    public bool FollowCursor { get; init; } = true;

    public ClickSettings ToClickSettings() =>
        new(
            Button,
            ClickType,
            Interval,
            IsInfinite ? null : ClickCount,
            PositionMode,
            FixedPosition,
            FollowCursor);

    public BasicClickProfileSettings NormalizeAndValidate()
    {
        if (ClickCount is < 1 or > ClickSettings.MaximumClickCount)
        {
            throw new ProfileFormatException($"Basic click count must be between 1 and {ClickSettings.MaximumClickCount}.");
        }

        try
        {
            ToClickSettings().EnsureValid();
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new ProfileFormatException(ex.Message, ex);
        }

        return this;
    }
}

/// <summary>
/// Persisted Advanced Automation configuration for an <see cref="AutomationProfile"/>.
/// </summary>
public sealed record AdvancedProfileSettings
{
    private readonly IReadOnlyList<SequenceAction> _sequenceActions = Array.Empty<SequenceAction>();
    private readonly IReadOnlyList<SequenceAction> _positionActions = Array.Empty<SequenceAction>();

    public AutomationSource Source { get; init; } = AutomationSource.Sequence;

    public RepeatMode RepeatMode { get; init; } = RepeatMode.Once;

    public int RepeatCount { get; init; } = 5;

    public TimeSpan StartDelay { get; init; } = TimeSpan.Zero;

    public bool StopByDuration { get; init; }

    public TimeSpan StopAfterDuration { get; init; } = TimeSpan.FromMinutes(1);

    public bool StopBySequences { get; init; }

    public int StopAfterSequences { get; init; } = 10;

    public IReadOnlyList<SequenceAction> SequenceActions
    {
        get => _sequenceActions;
        init => _sequenceActions = value is null
            ? null!
            : Array.AsReadOnly(value.ToArray());
    }

    public IReadOnlyList<SequenceAction> PositionActions
    {
        get => _positionActions;
        init => _positionActions = value is null
            ? null!
            : Array.AsReadOnly(value.ToArray());
    }

    public AdvancedProfileSettings NormalizeAndValidate()
    {
        if (!Enum.IsDefined(Source))
        {
            throw new ProfileFormatException($"Unsupported automation source '{Source}'.");
        }

        if (!Enum.IsDefined(RepeatMode))
        {
            throw new ProfileFormatException($"Unsupported repeat mode '{RepeatMode}'.");
        }

        if (RepeatCount is < 1 or > SequenceRunSettings.MaximumRepeatCount)
        {
            throw new ProfileFormatException($"Repeat count must be between 1 and {SequenceRunSettings.MaximumRepeatCount}.");
        }

        if (StartDelay < TimeSpan.Zero || StartDelay > SequenceRunSettings.MaximumStartDelay)
        {
            throw new ProfileFormatException($"Start delay must be between 0 and {SequenceRunSettings.MaximumStartDelay}.");
        }

        if (StopAfterDuration <= TimeSpan.Zero || StopAfterDuration > SequenceRunSettings.MaximumStopDuration)
        {
            throw new ProfileFormatException($"Stop-after duration must be greater than 0 and at most {SequenceRunSettings.MaximumStopDuration}.");
        }

        if (StopAfterSequences is < 1 or > SequenceRunSettings.MaximumRepeatCount)
        {
            throw new ProfileFormatException($"Stop-after sequences must be between 1 and {SequenceRunSettings.MaximumRepeatCount}.");
        }

        if (SequenceActions is null || PositionActions is null)
        {
            throw new ProfileFormatException("Profile action lists cannot be null.");
        }

        var normalizedSequence = ValidateActions(SequenceActions, "SequenceActions");
        var normalizedPositions = ValidateActions(PositionActions, "PositionActions");

        return this with
        {
            SequenceActions = normalizedSequence,
            PositionActions = normalizedPositions
        };
    }

    private static IReadOnlyList<SequenceAction> ValidateActions(IReadOnlyList<SequenceAction> actions, string fieldName)
    {
        if (actions.Count > ClickSequence.MaximumActions)
        {
            throw new ProfileFormatException($"{fieldName} cannot contain more than {ClickSequence.MaximumActions} actions.");
        }

        var copy = actions.ToArray();
        for (var index = 0; index < copy.Length; index++)
        {
            var action = copy[index];
            if (action is null)
            {
                throw new ProfileFormatException($"{fieldName}[{index}] cannot be null.");
            }

            if (!Enum.IsDefined(action.Type))
            {
                throw new ProfileFormatException($"{fieldName}[{index}] has unsupported type '{action.Type}'.");
            }

            if (!Enum.IsDefined(action.Button))
            {
                throw new ProfileFormatException($"{fieldName}[{index}] has unsupported mouse button '{action.Button}'.");
            }

            if (!Enum.IsDefined(action.ClickType))
            {
                throw new ProfileFormatException($"{fieldName}[{index}] has unsupported click type '{action.ClickType}'.");
            }

            if (action.ClickCount is < 1 or > ClickSequence.MaximumClickCount)
            {
                throw new ProfileFormatException($"{fieldName}[{index}] click count must be between 1 and {ClickSequence.MaximumClickCount}.");
            }

            if (action.HoldDuration < TimeSpan.Zero || action.HoldDuration > ClickSequence.MaximumDuration)
            {
                throw new ProfileFormatException($"{fieldName}[{index}] hold duration is out of range.");
            }

            if (action.DelayAfter < TimeSpan.Zero || action.DelayAfter > ClickSequence.MaximumDuration)
            {
                throw new ProfileFormatException($"{fieldName}[{index}] delay is out of range.");
            }
        }

        return Array.AsReadOnly(copy);
    }
}

/// <summary>
/// Versioned automation profile containing Basic and Advanced execution presets.
/// </summary>
public sealed record AutomationProfile
{
    public const int CurrentVersion = 1;

    public const int MaxNameLength = 80;

    public int Version { get; init; } = CurrentVersion;

    public Guid Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public DateTimeOffset CreatedUtc { get; init; }

    public DateTimeOffset UpdatedUtc { get; init; }

    public BasicClickProfileSettings Basic { get; init; } = new();

    public AdvancedProfileSettings Advanced { get; init; } = new();

    public static AutomationProfile CreateDefault(string name = "Default", DateTimeOffset? nowUtc = null)
    {
        var timestamp = nowUtc ?? DateTimeOffset.UtcNow;
        return new AutomationProfile
        {
            Version = CurrentVersion,
            Id = Guid.NewGuid(),
            Name = name,
            CreatedUtc = timestamp,
            UpdatedUtc = timestamp,
            Basic = new BasicClickProfileSettings(),
            Advanced = new AdvancedProfileSettings()
        }.NormalizeAndValidate();
    }

    public AutomationProfile NormalizeAndValidate()
    {
        if (Version != CurrentVersion)
        {
            throw new ProfileFormatException($"Unsupported profile version {Version}.");
        }

        if (Id == Guid.Empty)
        {
            throw new ProfileFormatException("Profile Id cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new ProfileFormatException("Profile name cannot be empty.");
        }

        var trimmedName = Name.Trim();
        if (trimmedName.Length > MaxNameLength)
        {
            throw new ProfileFormatException($"Profile name cannot exceed {MaxNameLength} characters.");
        }

        if (CreatedUtc == default || UpdatedUtc == default)
        {
            throw new ProfileFormatException("Profile timestamps must be specified.");
        }

        if (UpdatedUtc < CreatedUtc)
        {
            throw new ProfileFormatException("Profile UpdatedUtc cannot precede CreatedUtc.");
        }

        if (Basic is null)
        {
            throw new ProfileFormatException("Profile Basic settings cannot be null.");
        }

        if (Advanced is null)
        {
            throw new ProfileFormatException("Profile Advanced settings cannot be null.");
        }

        return this with
        {
            Name = trimmedName,
            Basic = Basic.NormalizeAndValidate(),
            Advanced = Advanced.NormalizeAndValidate()
        };
    }
}
