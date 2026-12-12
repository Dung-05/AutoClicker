using AutoClicker.Core.Automation;
using AutoClicker.Core.Profiles;

namespace AutoClicker.Core.Tests.Profiles;

public sealed class AutomationProfileTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 11, 7, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateDefault_AssignsVerifiedDashboardAndAdvancedDefaults()
    {
        var profile = AutomationProfile.CreateDefault(nowUtc: FixedNow);

        Assert.Equal(AutomationProfile.CurrentVersion, profile.Version);
        Assert.NotEqual(Guid.Empty, profile.Id);
        Assert.Equal("Default", profile.Name);
        Assert.Equal(FixedNow, profile.CreatedUtc);
        Assert.Equal(FixedNow, profile.UpdatedUtc);

        Assert.Equal(MouseButton.Left, profile.Basic.Button);
        Assert.Equal(ClickType.Single, profile.Basic.ClickType);
        Assert.Equal(TimeSpan.FromMilliseconds(100), profile.Basic.Interval);
        Assert.Equal(10, profile.Basic.ClickCount);
        Assert.False(profile.Basic.IsInfinite);
        Assert.Equal(ClickPositionMode.CurrentCursor, profile.Basic.PositionMode);
        Assert.Equal(new ScreenPoint(0, 0), profile.Basic.FixedPosition);
        Assert.True(profile.Basic.FollowCursor);

        Assert.Equal(AutomationSource.Sequence, profile.Advanced.Source);
        Assert.Equal(RepeatMode.Once, profile.Advanced.RepeatMode);
        Assert.Equal(5, profile.Advanced.RepeatCount);
        Assert.Equal(TimeSpan.Zero, profile.Advanced.StartDelay);
        Assert.False(profile.Advanced.StopByDuration);
        Assert.Equal(TimeSpan.FromMinutes(1), profile.Advanced.StopAfterDuration);
        Assert.False(profile.Advanced.StopBySequences);
        Assert.Equal(10, profile.Advanced.StopAfterSequences);
        Assert.Empty(profile.Advanced.SequenceActions);
        Assert.Empty(profile.Advanced.PositionActions);
    }

    [Fact]
    public void SerializeAndDeserialize_RoundTripsBasicAdvancedAndActions()
    {
        var seqAction = new SequenceAction(
            SequenceActionType.Hold,
            new ScreenPoint(320, 480),
            MouseButton.Right,
            ClickType.Single,
            1,
            TimeSpan.FromMilliseconds(250),
            TimeSpan.FromMilliseconds(50));
        var posAction = new SequenceAction(
            SequenceActionType.Click,
            new ScreenPoint(100, 200),
            MouseButton.Left,
            ClickType.Double,
            2,
            TimeSpan.FromMilliseconds(15),
            TimeSpan.FromMilliseconds(120));

        var profile = new AutomationProfile
        {
            Id = Guid.Parse("11111111-2222-3333-4444-555555555555"),
            Name = "  Gaming Preset  ",
            CreatedUtc = FixedNow,
            UpdatedUtc = FixedNow.AddMinutes(5),
            Basic = new BasicClickProfileSettings
            {
                Button = MouseButton.Middle,
                ClickType = ClickType.Double,
                Interval = TimeSpan.FromMilliseconds(45),
                ClickCount = 250,
                IsInfinite = true,
                PositionMode = ClickPositionMode.Fixed,
                FixedPosition = new ScreenPoint(800, 600),
                FollowCursor = false
            },
            Advanced = new AdvancedProfileSettings
            {
                Source = AutomationSource.Positions,
                RepeatMode = RepeatMode.Count,
                RepeatCount = 12,
                StartDelay = TimeSpan.FromSeconds(3),
                StopByDuration = true,
                StopAfterDuration = TimeSpan.FromMinutes(15),
                StopBySequences = true,
                StopAfterSequences = 40,
                SequenceActions = [seqAction],
                PositionActions = [posAction]
            }
        };

        var json = ProfileSerializer.Serialize(profile);
        var restored = ProfileSerializer.Deserialize(json);

        Assert.Contains("\"Button\": \"Middle\"", json);
        Assert.Contains("\"Source\": \"Positions\"", json);
        Assert.Equal(profile.Id, restored.Id);
        Assert.Equal("Gaming Preset", restored.Name);
        Assert.Equal(profile.Basic, restored.Basic);
        Assert.Equal(profile.Advanced.Source, restored.Advanced.Source);
        Assert.Equal(profile.Advanced.RepeatMode, restored.Advanced.RepeatMode);
        Assert.Equal(profile.Advanced.RepeatCount, restored.Advanced.RepeatCount);
        Assert.Equal(profile.Advanced.StartDelay, restored.Advanced.StartDelay);
        Assert.Equal(profile.Advanced.StopByDuration, restored.Advanced.StopByDuration);
        Assert.Equal(profile.Advanced.StopAfterDuration, restored.Advanced.StopAfterDuration);
        Assert.Equal(profile.Advanced.StopBySequences, restored.Advanced.StopBySequences);
        Assert.Equal(profile.Advanced.StopAfterSequences, restored.Advanced.StopAfterSequences);
        Assert.Equal([seqAction], restored.Advanced.SequenceActions);
        Assert.Equal([posAction], restored.Advanced.PositionActions);
    }

    [Fact]
    public void ActionLists_UseDefensiveCopies()
    {
        var sourceSeq = new List<SequenceAction>
        {
            new(SequenceActionType.Click, new ScreenPoint(10, 20))
        };
        var sourcePos = new List<SequenceAction>
        {
            new(SequenceActionType.Click, new ScreenPoint(30, 40))
        };

        var profile = AutomationProfile.CreateDefault(nowUtc: FixedNow) with
        {
            Advanced = new AdvancedProfileSettings
            {
                SequenceActions = sourceSeq,
                PositionActions = sourcePos
            }
        };

        sourceSeq.Clear();
        sourcePos.Add(new(SequenceActionType.Delay, DelayAfter: TimeSpan.FromSeconds(1)));

        Assert.Single(profile.Advanced.SequenceActions);
        Assert.Single(profile.Advanced.PositionActions);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void NormalizeAndValidate_RejectsEmptyOrWhitespaceName(string name)
    {
        var invalid = AutomationProfile.CreateDefault(nowUtc: FixedNow) with { Name = name };
        Assert.Throws<ProfileFormatException>(() => invalid.NormalizeAndValidate());
    }

    [Fact]
    public void NormalizeAndValidate_RejectsNameOverMaxLength()
    {
        var invalid = AutomationProfile.CreateDefault(nowUtc: FixedNow) with
        {
            Name = new string('a', AutomationProfile.MaxNameLength + 1)
        };
        Assert.Throws<ProfileFormatException>(() => invalid.NormalizeAndValidate());
    }

    [Fact]
    public void NormalizeAndValidate_RejectsEmptyGuidAndInvalidTimestamps()
    {
        var baseProfile = AutomationProfile.CreateDefault(nowUtc: FixedNow);
        Assert.Throws<ProfileFormatException>(() => (baseProfile with { Id = Guid.Empty }).NormalizeAndValidate());
        Assert.Throws<ProfileFormatException>(() => (baseProfile with { CreatedUtc = default }).NormalizeAndValidate());
        Assert.Throws<ProfileFormatException>(() => (baseProfile with { UpdatedUtc = FixedNow.AddSeconds(-1) }).NormalizeAndValidate());
    }

    [Fact]
    public void NormalizeAndValidate_RejectsInvalidEnumsAndNumericBounds()
    {
        var baseProfile = AutomationProfile.CreateDefault(nowUtc: FixedNow);

        Assert.Throws<ProfileFormatException>(() =>
            (baseProfile with { Version = 2 }).NormalizeAndValidate());
        Assert.Throws<ProfileFormatException>(() =>
            (baseProfile with { Basic = baseProfile.Basic with { Button = (MouseButton)99 } }).NormalizeAndValidate());
        Assert.Throws<ProfileFormatException>(() =>
            (baseProfile with { Basic = baseProfile.Basic with { Interval = TimeSpan.Zero } }).NormalizeAndValidate());
        Assert.Throws<ProfileFormatException>(() =>
            (baseProfile with { Basic = baseProfile.Basic with { ClickCount = 0 } }).NormalizeAndValidate());
        Assert.Throws<ProfileFormatException>(() =>
            (baseProfile with { Advanced = baseProfile.Advanced with { Source = (AutomationSource)99 } }).NormalizeAndValidate());
        Assert.Throws<ProfileFormatException>(() =>
            (baseProfile with { Advanced = baseProfile.Advanced with { RepeatMode = (RepeatMode)99 } }).NormalizeAndValidate());
        Assert.Throws<ProfileFormatException>(() =>
            (baseProfile with { Advanced = baseProfile.Advanced with { RepeatCount = 0 } }).NormalizeAndValidate());
        Assert.Throws<ProfileFormatException>(() =>
            (baseProfile with { Advanced = baseProfile.Advanced with { StartDelay = TimeSpan.FromSeconds(-1) } }).NormalizeAndValidate());
        Assert.Throws<ProfileFormatException>(() =>
            (baseProfile with { Advanced = baseProfile.Advanced with { StopAfterDuration = TimeSpan.Zero } }).NormalizeAndValidate());
        Assert.Throws<ProfileFormatException>(() =>
            (baseProfile with { Advanced = baseProfile.Advanced with { StopAfterSequences = 0 } }).NormalizeAndValidate());
    }

    [Fact]
    public void NormalizeAndValidate_RejectsTooManyActions()
    {
        var baseProfile = AutomationProfile.CreateDefault(nowUtc: FixedNow);
        var tooMany = Enumerable.Repeat(new SequenceAction(SequenceActionType.Delay, DelayAfter: TimeSpan.FromMilliseconds(1)), ClickSequence.MaximumActions + 1).ToArray();

        var invalid = baseProfile with
        {
            Advanced = baseProfile.Advanced with { SequenceActions = tooMany }
        };

        Assert.Throws<ProfileFormatException>(() => invalid.NormalizeAndValidate());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"Version": 99, "Id": "11111111-2222-3333-4444-555555555555", "Name": "A", "CreatedUtc": "2026-12-11T00:00:00Z", "UpdatedUtc": "2026-12-11T00:00:00Z"}""")]
    public void Deserialize_InvalidOrUnsupportedProfileJson_ThrowsProfileFormatException(string json)
    {
        Assert.Throws<ProfileFormatException>(() => ProfileSerializer.Deserialize(json));
    }

    [Fact]
    public void ProfileIndex_RoundTripsAndRejectsInvalidValues()
    {
        var index = new ProfileIndex
        {
            ActiveProfileId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            DefaultProfileId = Guid.Parse("22222222-2222-2222-2222-222222222222")
        };

        var json = ProfileSerializer.SerializeIndex(index);
        var restored = ProfileSerializer.DeserializeIndex(json);

        Assert.Equal(index, restored);
        Assert.Throws<ProfileFormatException>(() => (index with { Version = 2 }).NormalizeAndValidate());
        Assert.Throws<ProfileFormatException>(() => (index with { ActiveProfileId = Guid.Empty }).NormalizeAndValidate());
        Assert.Throws<ProfileFormatException>(() => (index with { DefaultProfileId = Guid.Empty }).NormalizeAndValidate());
        Assert.Throws<ProfileFormatException>(() => ProfileSerializer.DeserializeIndex("{}"));
    }
}
