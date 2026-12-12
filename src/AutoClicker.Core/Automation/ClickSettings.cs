namespace AutoClicker.Core.Automation;

/// <param name="ClickCount">Number of click cycles, or <see langword="null"/> to click until stopped.
/// A double click is one cycle containing two physical clicks.</param>
/// <param name="FollowCursor">With <see cref="ClickPositionMode.CurrentCursor"/>, click wherever the cursor is
/// at each cycle; otherwise the cursor position captured at start is used for every cycle.</param>
public sealed record ClickSettings(
    MouseButton Button,
    ClickType ClickType,
    TimeSpan Interval,
    int? ClickCount,
    ClickPositionMode PositionMode,
    ScreenPoint FixedPosition,
    bool FollowCursor)
{
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromMilliseconds(1);

    public static readonly TimeSpan MaximumInterval = TimeSpan.FromHours(24);

    /// <summary>Intervals below this value are accepted but may not be honored reliably by Windows scheduling.</summary>
    public static readonly TimeSpan ReliableIntervalThreshold = TimeSpan.FromMilliseconds(20);

    public const int MaximumClickCount = 1_000_000_000;

    public bool IsInfinite => ClickCount is null;

    public int PhysicalClicksPerCycle => ClickType == ClickType.Double ? 2 : 1;

    public void EnsureValid()
    {
        if (!Enum.IsDefined(Button))
        {
            throw new ArgumentOutOfRangeException(nameof(Button), Button, "Unsupported mouse button.");
        }

        if (!Enum.IsDefined(ClickType))
        {
            throw new ArgumentOutOfRangeException(nameof(ClickType), ClickType, "Unsupported click type.");
        }

        if (!Enum.IsDefined(PositionMode))
        {
            throw new ArgumentOutOfRangeException(nameof(PositionMode), PositionMode, "Unsupported position mode.");
        }

        if (Interval < MinimumInterval || Interval > MaximumInterval)
        {
            throw new ArgumentOutOfRangeException(nameof(Interval), Interval, "The interval must be between 1 millisecond and 24 hours.");
        }

        if (ClickCount is < 1 or > MaximumClickCount)
        {
            throw new ArgumentOutOfRangeException(nameof(ClickCount), ClickCount, "The click count must be between 1 and 1,000,000,000.");
        }
    }
}

public sealed record ClickStatistics(long CompletedCycles, long PhysicalClicks, TimeSpan Elapsed)
{
    public static readonly ClickStatistics Empty = new(0, 0, TimeSpan.Zero);

    public double ClicksPerSecond => Elapsed > TimeSpan.Zero ? PhysicalClicks / Elapsed.TotalSeconds : 0;
}
