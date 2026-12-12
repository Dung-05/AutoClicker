using AutoClicker.Core.Automation;

namespace AutoClicker.Core.Tests.Automation;

public sealed class ClickSettingsParserTests
{
    private static readonly ScreenBounds Screen = new(-1920, 0, 3840, 1080);

    private static ClickSettingsInput Input(
        string hours = "0",
        string minutes = "0",
        string seconds = "0",
        string milliseconds = "100",
        bool infinite = false,
        string count = "10",
        ClickPositionMode mode = ClickPositionMode.CurrentCursor,
        string x = "0",
        string y = "0") =>
        new(hours, minutes, seconds, milliseconds, infinite, count, MouseButton.Left, ClickType.Single, mode, x, y, true);

    [Fact]
    public void Parse_ValidInput_ProducesSettings()
    {
        var result = ClickSettingsParser.Parse(Input("1", "2", "3", "4", count: "25"), Screen);

        Assert.True(result.IsValid);
        Assert.Equal(new TimeSpan(0, 1, 2, 3, 4), result.Settings!.Interval);
        Assert.Equal(25, result.Settings.ClickCount);
        Assert.Empty(result.Issues);
    }

    [Fact]
    public void Parse_BlankIntervalFieldsCountAsZero()
    {
        var result = ClickSettingsParser.Parse(Input(hours: "", minutes: " ", seconds: "", milliseconds: "5"));

        Assert.Equal(TimeSpan.FromMilliseconds(5), result.Interval);
    }

    [Fact]
    public void Parse_Infinite_IgnoresTheCountText()
    {
        var result = ClickSettingsParser.Parse(Input(infinite: true, count: "not a number"));

        Assert.True(result.IsValid);
        Assert.Null(result.Settings!.ClickCount);
        Assert.True(result.Settings.IsInfinite);
    }

    [Theory]
    [InlineData("-1", "IntervalNegative")]
    [InlineData("abc", "IntervalInvalid")]
    [InlineData("1.5", "IntervalInvalid")]
    [InlineData("99999999999999999999", "IntervalInvalid")]
    public void Parse_BadIntervalField_IsRejected(string milliseconds, string code)
    {
        var result = ClickSettingsParser.Parse(Input(milliseconds: milliseconds));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, issue => issue.Code == code);
        Assert.Null(result.Interval);
    }

    [Fact]
    public void Parse_ZeroInterval_IsRejected()
    {
        var result = ClickSettingsParser.Parse(Input(milliseconds: "0"));

        Assert.Contains(result.Errors, issue => issue.Code == "IntervalTooSmall");
    }

    [Theory]
    [InlineData("25", "0", "0", "0")]
    [InlineData("0", "0", "0", "86400001")]
    [InlineData("24", "0", "0", "1")]
    public void Parse_IntervalAboveTwentyFourHours_IsRejected(string hours, string minutes, string seconds, string milliseconds)
    {
        var result = ClickSettingsParser.Parse(Input(hours, minutes, seconds, milliseconds));

        Assert.Contains(result.Errors, issue => issue.Code == "IntervalTooLarge");
    }

    [Fact]
    public void Parse_LargeFieldsThatSumToAValidInterval_AreAccepted()
    {
        var result = ClickSettingsParser.Parse(Input(minutes: "90", seconds: "30", milliseconds: "0"));

        Assert.Equal(new TimeSpan(1, 30, 30), result.Settings!.Interval);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("19")]
    public void Parse_VeryShortInterval_IsAcceptedWithAWarning(string milliseconds)
    {
        var result = ClickSettingsParser.Parse(Input(milliseconds: milliseconds));

        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, issue => issue.Code == "IntervalShort");
    }

    [Fact]
    public void Parse_IntervalAtTheReliableThreshold_HasNoWarning()
    {
        var result = ClickSettingsParser.Parse(Input(milliseconds: "20"));

        Assert.Empty(result.Warnings);
    }

    [Theory]
    [InlineData("0", "CountRange")]
    [InlineData("-3", "CountRange")]
    [InlineData("1000000001", "CountRange")]
    [InlineData("x", "CountInvalid")]
    [InlineData("", "CountInvalid")]
    public void Parse_BadFiniteCount_IsRejected(string count, string code)
    {
        var result = ClickSettingsParser.Parse(Input(count: count));

        Assert.Contains(result.Errors, issue => issue.Code == code);
    }

    [Fact]
    public void Parse_FixedPosition_IsValidatedAgainstTheVirtualScreen()
    {
        var onSecondMonitor = ClickSettingsParser.Parse(Input(mode: ClickPositionMode.Fixed, x: "-1000", y: "500"), Screen);
        var offScreen = ClickSettingsParser.Parse(Input(mode: ClickPositionMode.Fixed, x: "1920", y: "500"), Screen);
        var invalid = ClickSettingsParser.Parse(Input(mode: ClickPositionMode.Fixed, x: "a", y: "1"), Screen);

        Assert.Equal(new ScreenPoint(-1000, 500), onSecondMonitor.Settings!.FixedPosition);
        Assert.Contains(offScreen.Errors, issue => issue.Code == "CoordinateOffScreen");
        Assert.Contains(invalid.Errors, issue => issue.Code == "CoordinateInvalid");
    }

    [Fact]
    public void Parse_CurrentCursorMode_IgnoresCoordinateText()
    {
        var result = ClickSettingsParser.Parse(Input(x: "garbage", y: "garbage"), Screen);

        Assert.True(result.IsValid);
    }
}
