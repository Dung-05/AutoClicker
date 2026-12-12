using System.Globalization;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Automation;

namespace AutoClicker.App.ViewModels;

public enum DurationUnit
{
    Milliseconds,
    Seconds
}

/// <summary>A number plus a millisecond/second unit that converts to a <see cref="TimeSpan"/>.</summary>
public sealed class DurationInputViewModel : ObservableObject
{
    private readonly ILocalizationService _localization;
    private readonly Action _changed;
    private string _text = "0";
    private DurationUnit _unit = DurationUnit.Milliseconds;

    public DurationInputViewModel(ILocalizationService localization, Action changed)
    {
        _localization = localization;
        _changed = changed;
        UnitOptions =
        [
            new(DurationUnit.Milliseconds, string.Empty),
            new(DurationUnit.Seconds, string.Empty)
        ];
        RefreshLocalization();
    }

    public IReadOnlyList<SelectableOptionViewModel<DurationUnit>> UnitOptions { get; }

    public string Text
    {
        get => _text;
        set
        {
            if (SetProperty(ref _text, value))
            {
                _changed();
            }
        }
    }

    public DurationUnit Unit
    {
        get => _unit;
        set
        {
            if (SetProperty(ref _unit, value))
            {
                _changed();
            }
        }
    }

    public bool IsValid => TryGetValue(out _);

    public bool TryGetValue(out TimeSpan value)
    {
        value = TimeSpan.Zero;
        var text = _text.Trim().Replace(',', '.');
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            || !double.IsFinite(number)
            || number < 0)
        {
            return false;
        }

        var milliseconds = _unit == DurationUnit.Seconds ? number * 1000 : number;
        if (milliseconds > ClickSequence.MaximumDuration.TotalMilliseconds)
        {
            return false;
        }

        value = TimeSpan.FromMilliseconds(milliseconds);
        return true;
    }

    public void SetValue(TimeSpan value)
    {
        var milliseconds = value.TotalMilliseconds;
        var wholeSeconds = milliseconds >= 1000 && milliseconds % 1000 == 0;
        _unit = wholeSeconds ? DurationUnit.Seconds : DurationUnit.Milliseconds;
        _text = (wholeSeconds ? milliseconds / 1000 : milliseconds).ToString("0.###", CultureInfo.InvariantCulture);
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(Unit));
    }

    public void RefreshLocalization()
    {
        foreach (var option in UnitOptions)
        {
            option.DisplayName = _localization.GetString($"Unit.{option.Value}");
        }
    }
}
