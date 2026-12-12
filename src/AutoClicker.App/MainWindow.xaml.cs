using AutoClicker.App.ViewModels;
using System.Windows;

namespace AutoClicker.App;

public partial class MainWindow : Window
{
    public MainWindow(MainWindowViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
