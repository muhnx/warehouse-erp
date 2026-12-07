using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Warehouse.Desktop.Services;
using Warehouse.Desktop.ViewModels;

namespace Warehouse.Desktop.Navigation;

public sealed class NavigationService : ObservableObject, INavigationService, IDisposable
{
    private readonly IServiceProvider _services;
    private readonly IErrorHandler _errorHandler;
    private CancellationTokenSource? _loadCancellation;
    private ViewModelBase? _currentViewModel;

    public NavigationService(IServiceProvider services, IErrorHandler errorHandler)
    {
        _services = services;
        _errorHandler = errorHandler;
    }

    public ViewModelBase? CurrentViewModel
    {
        get => _currentViewModel;
        private set => SetProperty(ref _currentViewModel, value);
    }

    public Task NavigateToAsync<TViewModel>()
        where TViewModel : ViewModelBase => NavigateToAsync(typeof(TViewModel));

    public async Task NavigateToAsync(Type viewModelType)
    {
        ArgumentNullException.ThrowIfNull(viewModelType);
        if (!typeof(ViewModelBase).IsAssignableFrom(viewModelType))
        {
            throw new ArgumentException($"{viewModelType.Name} не е ViewModel на екран.", nameof(viewModelType));
        }

        // Прекратява зареждането на предишния екран, ако още не е завършило.
        if (_loadCancellation is not null)
        {
            await _loadCancellation.CancelAsync().ConfigureAwait(true);
            _loadCancellation.Dispose();
        }

        _loadCancellation = new CancellationTokenSource();
        CancellationToken token = _loadCancellation.Token;

        var viewModel = (ViewModelBase)_services.GetRequiredService(viewModelType);
        CurrentViewModel = viewModel;

        if (viewModel is ILoadable loadable)
        {
            viewModel.IsBusy = true;
            try
            {
                await loadable.LoadAsync(token).ConfigureAwait(true);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Потребителят е избрал друг екран; резултатът вече не е нужен.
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
    }

    public void Dispose()
    {
        _loadCancellation?.Dispose();
    }
}
