using System.Globalization;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Automation;

namespace AutoClicker.App.ViewModels;

/// <summary>Read-only, localized description of one sequence action for lists and the preview.</summary>
public sealed class StepRowViewModel : ObservableObject
{
    private const string NotApplicable = "—";

    private int _index;
    private string _typeText = string.Empty;
    private string _coordinates = string.Empty;
    private string _button = string.Empty;
    private string _clickType = string.Empty;
    private string _count = string.Empty;
    private string _hold = string.Empty;
    private string _delay = string.Empty;
    private string _summary = string.Empty;

    public StepRowViewModel(int index, SequenceAction action, ILocalizationService localization)
    {
        _index = index;
        Update(action, localization);
    }

    public int Index
    {
        get => _index;
        set
        {
            if (SetProperty(ref _index, value))
            {
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    public string TypeText => _typeText;

    public string Coordinates => _coordinates;

    public string Button => _button;

    public string ClickTypeText => _clickType;

    public string CountText => _count;

    public string HoldText => _hold;

    public string DelayText => _delay;

    public string Summary => $"{_index}. {_summary}";

    public void Update(SequenceAction action, ILocalizationService localization)
    {
        var usesButton = action.Type is SequenceActionType.Click or SequenceActionType.Hold or SequenceActionType.Release;
        _typeText = localization.GetString($"Action.{action.Type}");
        _coordinates = action.Position is { } point
            ? string.Create(CultureInfo.InvariantCulture, $"{point.X}, {point.Y}")
            : action.Type is SequenceActionType.Click or SequenceActionType.Hold
                ? localization.GetString("Row.CurrentCursor")
                : NotApplicable;
        _button = usesButton ? localization.GetString($"Mouse.{action.Button}") : NotApplicable;
        _clickType = action.Type == SequenceActionType.Click ? localization.GetString($"ClickType.{action.ClickType}") : NotApplicable;
        _count = action.Type == SequenceActionType.Click ? action.ClickCount.ToString(CultureInfo.InvariantCulture) : NotApplicable;
        _hold = action.Type switch
        {
            SequenceActionType.Click => FormatDuration(action.HoldDuration, NotApplicable),
            SequenceActionType.Hold => action.HoldDuration > TimeSpan.Zero
                ? FormatDuration(action.HoldDuration, NotApplicable)
                : localization.GetString("Row.UntilReleased"),
            _ => NotApplicable
        };
        _delay = FormatDuration(action.DelayAfter, NotApplicable);

        var parts = new List<string> { _typeText };
        parts.AddRange(new[] { _coordinates, _button, _clickType }.Where(part => part != NotApplicable));
        if (action.Type == SequenceActionType.Click)
        {
            parts.Add($"×{_count}");
        }

        if (_hold != NotApplicable)
        {
            parts.Add($"{localization.GetString("Col.Hold")} {_hold}");
        }

        if (_delay != NotApplicable)
        {
            parts.Add($"{localization.GetString("Col.Delay")} {_delay}");
        }

        _summary = string.Join(" · ", parts);
        OnPropertyChanged(string.Empty);
    }

    public static string FormatDuration(TimeSpan value, string zeroText)
    {
        if (value <= TimeSpan.Zero)
        {
            return zeroText;
        }

        return value < TimeSpan.FromSeconds(1)
            ? string.Create(CultureInfo.InvariantCulture, $"{value.TotalMilliseconds:0.###} ms")
            : string.Create(CultureInfo.InvariantCulture, $"{value.TotalSeconds:0.###} s");
    }
}
