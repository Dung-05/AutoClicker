using AutoClicker.Core.Automation;

namespace AutoClicker.Core.Tests.Automation;

public sealed class ClickSequenceValidationTests
{
    private static readonly ScreenBounds Screen = new(0, 0, 1920, 1080);

    private static SequenceAction Click(int x = 5, int y = 5, int count = 1, int holdMs = 0, int delayMs = 0, MouseButton button = MouseButton.Left) =>
        new(SequenceActionType.Click, new ScreenPoint(x, y), button, ClickType.Single, count, TimeSpan.FromMilliseconds(holdMs), TimeSpan.FromMilliseconds(delayMs));

    private static string[] Errors(IEnumerable<SequenceAction> actions, bool repeats = false, ScreenBounds? screen = null) =>
        new ClickSequence(actions).Validate(screen, repeats)
            .Where(i => i.Severity == ValidationSeverity.Error).Select(i => i.Code).ToArray();

    [Fact]
    public void ValidSequence_HasNoIssues()
    {
        var actions = new[]
        {
            new SequenceAction(SequenceActionType.Move, new ScreenPoint(1, 1)),
            new SequenceAction(SequenceActionType.Hold, null, MouseButton.Right),
            Click(delayMs: 10),
            new SequenceAction(SequenceActionType.Release, null, MouseButton.Right),
            new SequenceAction(SequenceActionType.Delay, DelayAfter: TimeSpan.FromMilliseconds(5))
        };

        Assert.Empty(new ClickSequence(actions).Validate(Screen, repeats: true));
    }

    [Fact]
    public void EmptySequence_IsInvalid() => Assert.Equal(["Empty"], Errors([]));

    [Fact]
    public void Move_RequiresPosition() =>
        Assert.Contains("MissingPosition", Errors([new SequenceAction(SequenceActionType.Move)]));

    [Fact]
    public void Position_MustBeOnTheVirtualScreen() =>
        Assert.Contains("PositionOutOfRange", Errors([Click(5000, 5)], screen: Screen));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(ClickSequence.MaximumClickCount + 1)]
    public void ClickCount_MustBeInRange(int count) => Assert.Contains("ClickCountRange", Errors([Click(count: count)]));

    [Fact]
    public void Durations_MustBeInRange()
    {
        Assert.Contains("HoldDurationRange", Errors([Click(holdMs: -1)]));
        Assert.Contains("DelayRange", Errors([Click(delayMs: -5)]));
        Assert.Contains("HoldDurationRange", Errors([Click() with { HoldDuration = TimeSpan.FromHours(25) }]));
    }

    [Fact]
    public void DelayAction_RequiresADuration() =>
        Assert.Contains("DelayRequired", Errors([new SequenceAction(SequenceActionType.Delay)]));

    [Fact]
    public void Release_RequiresAHeldButton() =>
        Assert.Contains("ReleaseNotHeld", Errors([new SequenceAction(SequenceActionType.Release)]));

    [Fact]
    public void Hold_CannotBeRepeatedWhileHeld()
    {
        var hold = new SequenceAction(SequenceActionType.Hold);
        Assert.Contains("HoldAlreadyHeld", Errors([hold, hold]));
    }

    [Fact]
    public void Hold_WithoutRelease_IsInvalid() =>
        Assert.Contains("UnreleasedHold", Errors([new SequenceAction(SequenceActionType.Hold)]));

    [Fact]
    public void Hold_WithDuration_NeedsNoRelease() =>
        Assert.Empty(Errors([new SequenceAction(SequenceActionType.Hold, HoldDuration: TimeSpan.FromMilliseconds(50))]));

    [Fact]
    public void Click_WithTheHeldButton_IsInvalidButOtherButtonsAreFine()
    {
        var hold = new SequenceAction(SequenceActionType.Hold);
        var release = new SequenceAction(SequenceActionType.Release);
        Assert.Contains("ClickWhileHeld", Errors([hold, Click(), release]));
        Assert.Empty(Errors([hold, Click(button: MouseButton.Right), release]));
    }

    [Fact]
    public void RepeatingSequence_MustTakeSomeTimePerPass()
    {
        var move = new[] { new SequenceAction(SequenceActionType.Move, new ScreenPoint(1, 1)) };
        Assert.Empty(Errors(move, repeats: false));
        Assert.Contains("PassTooShort", Errors(move, repeats: true));
    }

    [Fact]
    public void EstimatedPassDuration_IncludesClicksGapsHoldsAndDelays()
    {
        var sequence = new ClickSequence([
            new SequenceAction(SequenceActionType.Click, null, MouseButton.Left, ClickType.Double, 1, TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(100)),
            new SequenceAction(SequenceActionType.Hold, HoldDuration: TimeSpan.FromMilliseconds(200))]);

        Assert.Equal(TimeSpan.FromMilliseconds(50 + 50 + 10 + 100 + 200), sequence.EstimatedPassDuration);
    }
}

public sealed class SequenceRunSettingsValidationTests
{
    private static readonly ClickSequence Valid = new([new SequenceAction(SequenceActionType.Click, DelayAfter: TimeSpan.FromMilliseconds(10))]);

    private static string[] Codes(SequenceRunSettings settings, ValidationSeverity severity = ValidationSeverity.Error) =>
        settings.Validate().Where(i => i.Severity == severity).Select(i => i.Code).ToArray();

    [Fact]
    public void Defaults_AreValid() => Assert.Empty(new SequenceRunSettings(Valid).Validate());

    [Fact]
    public void RepeatCount_MustBePositive() =>
        Assert.Contains("RepeatCountRange", Codes(new SequenceRunSettings(Valid, RepeatMode.Count, 0)));

    [Fact]
    public void StartDelay_MustBeWithinOneDay()
    {
        Assert.Contains("StartDelayRange", Codes(new SequenceRunSettings(Valid, StartDelay: TimeSpan.FromHours(25))));
        Assert.Contains("StartDelayRange", Codes(new SequenceRunSettings(Valid, StartDelay: TimeSpan.FromSeconds(-1))));
    }

    [Fact]
    public void StopConditions_MustBePositive()
    {
        Assert.Contains("StopDurationRange", Codes(new SequenceRunSettings(Valid, StopAfterDuration: TimeSpan.Zero)));
        Assert.Contains("StopSequencesRange", Codes(new SequenceRunSettings(Valid, StopAfterSequences: 0)));
    }

    [Fact]
    public void StopAfterSequences_BeyondFiniteRepeat_IsAWarningNotAnError()
    {
        var settings = new SequenceRunSettings(Valid, RepeatMode.Count, 3, StopAfterSequences: 5);

        Assert.Empty(Codes(settings));
        Assert.Contains("StopSequencesUnreachable", Codes(settings, ValidationSeverity.Warning));
        Assert.Empty(Codes(new SequenceRunSettings(Valid, RepeatMode.Infinite, StopAfterSequences: 5), ValidationSeverity.Warning));
    }

    [Fact]
    public void EnsureValid_ThrowsWithTheOffendingCodes()
    {
        var settings = new SequenceRunSettings(new ClickSequence([new SequenceAction(SequenceActionType.Release)]));

        var exception = Assert.Throws<ArgumentException>(() => settings.EnsureValid());
        Assert.Contains("ReleaseNotHeld@1", exception.Message);
    }
}
