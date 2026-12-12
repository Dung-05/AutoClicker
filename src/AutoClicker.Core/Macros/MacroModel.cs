using AutoClicker.Core.Automation;
using AutoClicker.Core.Hotkeys;

namespace AutoClicker.Core.Macros;

public enum MacroActionType
{
    MouseMove,
    MouseDown,
    MouseUp,
    MouseClick,
    KeyDown,
    KeyUp,
    Delay
}

/// <summary>
/// One recorded step. <see cref="DelayBefore"/> is the time between the previous action and this one
/// (relative timing), so actions can be reordered or edited without recomputing absolute timestamps.
/// Keyboard actions store a virtual-key identifier, never translated text.
/// </summary>
public sealed record MacroAction
{
    public MacroActionType Type { get; init; }

    public TimeSpan DelayBefore { get; init; }

    public ScreenPoint? Position { get; init; }

    public MouseButton? Button { get; init; }

    public int? VirtualKey { get; init; }

    public bool IsExtendedKey { get; init; }

    public HotkeyModifiers Modifiers { get; init; }

    /// <summary>For <see cref="MacroActionType.MouseClick"/>: how long the button stays down.</summary>
    public TimeSpan? Duration { get; init; }
}

public sealed record MacroValidationIssue(int Index, string Code);

public sealed class MacroDocument
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;

    public string Name { get; init; } = string.Empty;

    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;

    public IReadOnlyList<MacroAction> Actions { get; init; } = [];

    public TimeSpan TotalDuration
    {
        get
        {
            var total = TimeSpan.Zero;
            foreach (var action in Actions)
            {
                total += action.DelayBefore;
                if (action.Type == MacroActionType.MouseClick && action.Duration is { } hold)
                {
                    total += hold;
                }
            }

            return total;
        }
    }

    public IReadOnlyList<MacroValidationIssue> Validate()
    {
        var issues = new List<MacroValidationIssue>();
        if (Version != CurrentVersion)
        {
            issues.Add(new MacroValidationIssue(-1, "UnsupportedVersion"));
        }

        if (Actions.Count == 0)
        {
            issues.Add(new MacroValidationIssue(-1, "Empty"));
        }

        for (var i = 0; i < Actions.Count; i++)
        {
            var action = Actions[i];
            if (action.DelayBefore < TimeSpan.Zero)
            {
                issues.Add(new MacroValidationIssue(i, "NegativeDelay"));
            }

            switch (action.Type)
            {
                case MacroActionType.MouseMove:
                    if (action.Position is null)
                    {
                        issues.Add(new MacroValidationIssue(i, "MissingPosition"));
                    }

                    break;
                case MacroActionType.MouseDown:
                case MacroActionType.MouseUp:
                case MacroActionType.MouseClick:
                    if (action.Button is null)
                    {
                        issues.Add(new MacroValidationIssue(i, "MissingButton"));
                    }

                    if (action.Type == MacroActionType.MouseClick && action.Duration is { } d && d < TimeSpan.Zero)
                    {
                        issues.Add(new MacroValidationIssue(i, "NegativeDuration"));
                    }

                    break;
                case MacroActionType.KeyDown:
                case MacroActionType.KeyUp:
                    if (action.VirtualKey is not (>= 1 and <= 254))
                    {
                        issues.Add(new MacroValidationIssue(i, "InvalidKey"));
                    }

                    break;
            }
        }

        return issues;
    }
}
