using System.Windows;
using System.Windows.Controls;
using AutoClicker.App.ViewModels;

namespace AutoClicker.App.Views;

public partial class HotkeysView : UserControl
{
    public HotkeysView()
    {
        InitializeComponent();
    }

    // Leaving the page (or the window losing focus) must end recording so every shortcut is registered again.
    private void OnUnloaded(object sender, RoutedEventArgs e) => (DataContext as HotkeysViewModel)?.CancelCapture();
}
