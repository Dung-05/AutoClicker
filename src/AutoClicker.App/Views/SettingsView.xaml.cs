using System.Windows;
using System.Windows.Controls;
using AutoClicker.App.ViewModels;

namespace AutoClicker.App.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => (DataContext as SettingsViewModel)?.Hotkeys.CancelCapture();
}
