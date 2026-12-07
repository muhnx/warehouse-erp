using System;
using System.Windows;
using Warehouse.Desktop.ViewModels;

namespace Warehouse.Desktop.Views;

/// <summary>Основен прозорец. Code-behind съдържа само свързване с ViewModel.</summary>
public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        DataContext = viewModel;
    }
}
