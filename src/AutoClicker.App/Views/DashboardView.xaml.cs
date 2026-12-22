using System.Windows;
using System.Windows.Controls;
using AutoClicker.App.ViewModels;

namespace AutoClicker.App.Views;

public partial class DashboardView : UserControl
{
    private DashboardViewModel? _subscribedViewModel;

    public DashboardView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Unloaded += OnUnloaded;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_subscribedViewModel is not null)
        {
            _subscribedViewModel.FocusInvalidFieldRequested -= OnFocusInvalidFieldRequested;
            _subscribedViewModel = null;
        }

        if (e.NewValue is DashboardViewModel vm)
        {
            _subscribedViewModel = vm;
            vm.FocusInvalidFieldRequested += OnFocusInvalidFieldRequested;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_subscribedViewModel is not null)
        {
            _subscribedViewModel.FocusInvalidFieldRequested -= OnFocusInvalidFieldRequested;
            _subscribedViewModel = null;
        }
    }

    private void OnFocusInvalidFieldRequested(object? sender, DashboardField field)
    {
        var target = field switch
        {
            DashboardField.Hours => HoursBox,
            DashboardField.Minutes => MinutesBox,
            DashboardField.Seconds => SecondsBox,
            DashboardField.Milliseconds => MillisecondsBox,
            DashboardField.ClickCount => ClickCountBox,
            DashboardField.PositionX => PositionXBox,
            DashboardField.PositionY => PositionYBox,
            _ => null
        };

        if (target is null)
        {
            return;
        }

        target.BringIntoView();
        target.Focus();
        target.SelectAll();
    }
}
