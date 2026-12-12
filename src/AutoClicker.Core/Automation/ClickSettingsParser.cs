using System.Globalization;

namespace AutoClicker.Core.Automation;

public enum ValidationSeverity
{
    Error,
    Warning
}

/// <param name="Code">Stable identifier; the UI maps it to the localization key <c>Validation.{Code}</c>.</param>
public sealed record ValidationIssue(string Code, ValidationSeverity Severity);

public sealed record ClickSettingsInput(
    string Hours,
    string Minutes,
    string Seconds,
    string Milliseconds,
    bool IsInfinite,
    string ClickCount,
    MouseButton Button,
    ClickType ClickType,
    ClickPositionMode PositionMode,
    string X,
    string Y,
    bool FollowCursor);

public sealed class ClickSettingsParseResult(ClickSettings? settings, IReadOnlyList<ValidationIssue> issues, TimeSpan? interval)
{
    public ClickSettings? Settings { get; } = settings;

    public IReadOnlyList<ValidationIssue> Issues { get; } = issues;

    /// <summary>The interval described by the input when all interval fields are valid, even if other fields are not.</summary>
    public TimeSpan? Interval { get; } = interval;

    public bool IsValid => Settings is not null;

    public IEnumerable<ValidationIssue> Errors => Issues.Where(issue => issue.Severity == ValidationSeverity.Error);

    public IEnumerable<ValidationIssue> Warnings => Issues.Where(issue => issue.Severity == ValidationSeverity.Warning);
}

public static class ClickSettingsParser
{
    public static ClickSettingsParseResult Parse(ClickSettingsInput input, ScreenBounds? virtualScreen = null)
    {
        ArgumentNullException.ThrowIfNull(input);

        var issues = new List<ValidationIssue>();
        var interval = ParseInterval(input, issues);
        var clickCount = ParseClickCount(input, issues);
        var position = ParsePosition(input, virtualScreen, issues);

        var hasErrors = issues.Any(issue => issue.Severity == ValidationSeverity.Error);
        ClickSettings? settings = null;
        if (!hasErrors && interval is { } validInterval && position is { } validPosition)
        {
            settings = new ClickSettings(
                input.Button,
                input.ClickType,
                validInterval,
                input.IsInfinite ? null : clickCount,
                input.PositionMode,
                validPosition,
                input.FollowCursor);
        }

        return new ClickSettingsParseResult(settings, issues, interval);
    }

    private static TimeSpan? ParseInterval(ClickSettingsInput input, List<ValidationIssue> issues)
    {
        var parts = new[] { input.Hours, input.Minutes, input.Seconds, input.Milliseconds };
        var values = new long[parts.Length];
        var valid = true;

        for (var index = 0; index < parts.Length; index++)
        {
            var text = parts[index];
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            if (!long.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
            {
                AddOnce(issues, "IntervalInvalid", ValidationSeverity.Error);
                valid = false;
            }
            else if (value < 0)
            {
                AddOnce(issues, "IntervalNegative", ValidationSeverity.Error);
                valid = false;
            }
            else
            {
                values[index] = value;
            }
        }

        if (!valid)
        {
            return null;
        }

        var maximumMilliseconds = (long)ClickSettings.MaximumInterval.TotalMilliseconds;
        // Each field is bounded first so that the multiplication below cannot overflow.
        if (values[0] > 24 || values[1] > maximumMilliseconds / 60_000 || values[2] > maximumMilliseconds / 1_000 || values[3] > maximumMilliseconds)
        {
            issues.Add(new ValidationIssue("IntervalTooLarge", ValidationSeverity.Error));
            return null;
        }

        var totalMilliseconds = (values[0] * 3_600_000) + (values[1] * 60_000) + (values[2] * 1_000) + values[3];
        if (totalMilliseconds < 1)
        {
            issues.Add(new ValidationIssue("IntervalTooSmall", ValidationSeverity.Error));
            return null;
        }

        if (totalMilliseconds > maximumMilliseconds)
        {
            issues.Add(new ValidationIssue("IntervalTooLarge", ValidationSeverity.Error));
            return null;
        }

        var interval = TimeSpan.FromMilliseconds(totalMilliseconds);
        if (interval < ClickSettings.ReliableIntervalThreshold)
        {
            issues.Add(new ValidationIssue("IntervalShort", ValidationSeverity.Warning));
        }

        return interval;
    }

    private static int? ParseClickCount(ClickSettingsInput input, List<ValidationIssue> issues)
    {
        if (input.IsInfinite)
        {
            return null;
        }

        if (!long.TryParse(input.ClickCount?.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var count))
        {
            issues.Add(new ValidationIssue("CountInvalid", ValidationSeverity.Error));
            return null;
        }

        if (count < 1 || count > ClickSettings.MaximumClickCount)
        {
            issues.Add(new ValidationIssue("CountRange", ValidationSeverity.Error));
            return null;
        }

        return (int)count;
    }

    private static ScreenPoint? ParsePosition(ClickSettingsInput input, ScreenBounds? virtualScreen, List<ValidationIssue> issues)
    {
        if (input.PositionMode != ClickPositionMode.Fixed)
        {
            return new ScreenPoint(0, 0);
        }

        if (!int.TryParse(input.X?.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var x)
            || !int.TryParse(input.Y?.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var y))
        {
            issues.Add(new ValidationIssue("CoordinateInvalid", ValidationSeverity.Error));
            return null;
        }

        var point = new ScreenPoint(x, y);
        if (virtualScreen is { } bounds && !bounds.Contains(point))
        {
            issues.Add(new ValidationIssue("CoordinateOffScreen", ValidationSeverity.Error));
            return null;
        }

        return point;
    }

    private static void AddOnce(List<ValidationIssue> issues, string code, ValidationSeverity severity)
    {
        if (!issues.Any(issue => issue.Code == code))
        {
            issues.Add(new ValidationIssue(code, severity));
        }
    }
}
