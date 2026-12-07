using CommunityToolkit.Mvvm.ComponentModel;

namespace Warehouse.Desktop.ViewModels;

/// <summary>Базов клас за екраните, показвани в основната област на прозореца.</summary>
public abstract class ViewModelBase : ObservableObject
{
    private bool _isBusy;

    /// <summary>Заглавие на екрана на български.</summary>
    public abstract string Title { get; }

    /// <summary>Показва индикатор за продължителна операция.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        set => SetProperty(ref _isBusy, value);
    }
}
