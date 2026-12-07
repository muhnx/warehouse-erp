using System.ComponentModel;
using System.Threading.Tasks;
using Warehouse.Desktop.ViewModels;

namespace Warehouse.Desktop.Navigation;

/// <summary>
/// Навигация от тип ViewModel-first: ViewModel се създава от DI контейнера,
/// а съответният изглед се избира чрез DataTemplate в MainWindow.
/// </summary>
public interface INavigationService : INotifyPropertyChanged
{
    ViewModelBase? CurrentViewModel { get; }

    Task NavigateToAsync<TViewModel>()
        where TViewModel : ViewModelBase;

    /// <summary>Навигация по тип, когато типът е известен едва по време на изпълнение (например от менюто).</summary>
    Task NavigateToAsync(System.Type viewModelType);
}
