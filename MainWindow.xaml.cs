using System.Windows;
using SysDiagnostics.ViewModels;
using Wpf.Ui.Controls;

namespace SysDiagnostics;

public partial class MainWindow : FluentWindow
{
    private readonly MainViewModel _viewModel = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;
        Loaded += OnLoaded;
        Closed += (_, _) => _viewModel.Dispose();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await _viewModel.StartLiveMonitoringAsync();
    }
}
