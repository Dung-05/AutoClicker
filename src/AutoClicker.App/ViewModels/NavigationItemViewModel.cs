using AutoClicker.Core.Navigation;
using System.Windows.Input;

namespace AutoClicker.App.ViewModels;

public sealed class NavigationItemViewModel : ObservableObject
{
    private string _title;
    private bool _isSelected;

    public NavigationItemViewModel(PageDefinition definition, string title, Action navigate)
    {
        Definition = definition;
        _title = title;
        NavigateCommand = new RelayCommand(navigate);
    }

    public PageDefinition Definition { get; }

    public ICommand NavigateCommand { get; }

    public string Title
    {
        get => _title;
        set => SetProperty(ref _title, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}
