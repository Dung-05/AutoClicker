namespace AutoClicker.App.ViewModels;

public sealed class SelectableOptionViewModel<T>(T value, string displayName) : ObservableObject
{
    private string _displayName = displayName;

    public T Value { get; } = value;

    public override string ToString() => _displayName;

    public string DisplayName
    {
        get => _displayName;
        set => SetProperty(ref _displayName, value);
    }
}
