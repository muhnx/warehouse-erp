using System;
using System.Linq;
using System.Threading;
using System.Windows;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.ViewModels;
using Warehouse.Desktop.Views;

namespace Warehouse.Desktop.Services;

public sealed class WindowService : IWindowService
{
    private readonly IErrorHandler _errorHandler;

    public WindowService(IErrorHandler errorHandler)
    {
        _errorHandler = errorHandler;
    }

    public void ShutdownApplication() => System.Windows.Application.Current.Shutdown(0);

    public void HideMainWindow() => System.Windows.Application.Current.MainWindow?.Hide();

    public void ShowMainWindow()
    {
        if (System.Windows.Application.Current.MainWindow is { } main)
        {
            main.Show();
            main.Activate();
        }
    }

    public bool ShowDialog(DialogViewModelBase viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        using var cancellation = new CancellationTokenSource();
        var window = new DialogWindow
        {
            DataContext = viewModel,
            Owner = ActiveWindow(),
            // При 1366×768 работната площ е по-малка от желания размер на големите диалози: ограничава се до нея.
            Width = Math.Min(viewModel.PreferredWidth, SystemParameters.WorkArea.Width - 24),
            Height = Math.Min(viewModel.PreferredHeight, SystemParameters.WorkArea.Height - 24),
        };

        if (window.Owner is null)
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        void OnCloseRequested(object? sender, bool accepted)
        {
            window.DialogResult = accepted;
        }

        async void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (viewModel is not ILoadable loadable)
            {
                return;
            }

            viewModel.IsBusy = true;
            try
            {
                await loadable.LoadAsync(cancellation.Token).ConfigureAwait(true);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                // Прозорецът е затворен преди края на зареждането.
            }
            catch (Exception ex)
            {
                _errorHandler.Handle(ex, viewModel.Title);
            }
            finally
            {
                viewModel.IsBusy = false;
            }
        }

        viewModel.CloseRequested += OnCloseRequested;
        window.Loaded += OnLoaded;
        try
        {
            return window.ShowDialog() == true;
        }
        finally
        {
            cancellation.Cancel();
            viewModel.CloseRequested -= OnCloseRequested;
            window.Loaded -= OnLoaded;
        }
    }

    private static Window? ActiveWindow()
    {
        System.Windows.Application? application = System.Windows.Application.Current;
        if (application is null)
        {
            return null;
        }

        return application.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible)
            ?? (application.MainWindow is { IsVisible: true } main ? main : null);
    }
}
