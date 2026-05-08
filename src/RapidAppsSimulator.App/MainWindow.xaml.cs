using System.Windows;
using RapidAppsSimulator.App.ViewModels;

namespace RapidAppsSimulator.App;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
