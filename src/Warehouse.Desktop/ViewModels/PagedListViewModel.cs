using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Common;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Services;

namespace Warehouse.Desktop.ViewModels;

/// <summary>Списък с търсене и странициране. Наследниците задават заявката и командите за редакция.</summary>
public abstract partial class PagedListViewModel<TItem> : WorkspaceViewModel, ILoadable
    where TItem : class
{
    public const int DefaultPageSize = 100;

    private string _searchText = string.Empty;
    private int _pageIndex = 1;
    private int _totalCount;
    private TItem? _selectedItem;

    protected PagedListViewModel(ViewModelServices services)
        : base(services)
    {
    }

    public ObservableCollection<TItem> Items { get; } = new();

    public string SearchText
    {
        get => _searchText;
        set => SetProperty(ref _searchText, value);
    }

    public TItem? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (SetProperty(ref _selectedItem, value))
            {
                OnSelectedItemChanged();
            }
        }
    }

    public int PageIndex
    {
        get => _pageIndex;
        private set
        {
            if (SetProperty(ref _pageIndex, value))
            {
                OnPropertyChanged(nameof(PageInfo));
            }
        }
    }

    public int TotalCount
    {
        get => _totalCount;
        private set
        {
            if (SetProperty(ref _totalCount, value))
            {
                OnPropertyChanged(nameof(PageInfo));
                OnPropertyChanged(nameof(PageCount));
            }
        }
    }

    public int PageCount => Math.Max(1, (int)Math.Ceiling(TotalCount / (double)DefaultPageSize));

    public string PageInfo => string.Format(CultureInfo.CurrentCulture, "Страница {0} от {1} · {2} записа", PageIndex, PageCount, TotalCount);

    public virtual async Task LoadAsync(CancellationToken cancellationToken)
    {
        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        await OnFirstLoadAsync(cancellationToken).ConfigureAwait(true);
        await FetchPageAsync(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>Зарежда справочните данни за филтрите (категории, складове и др.).</summary>
    protected virtual Task OnFirstLoadAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    protected abstract Task<PagedResult<TItem>> QueryAsync(PageRequest page, CancellationToken cancellationToken);

    protected virtual void OnSelectedItemChanged()
    {
    }

    /// <summary>Презарежда текущата страница, например след запис в диалог.</summary>
    protected Task<bool> ReloadAsync() => RunAsync(FetchPageAsync, Title);

    [RelayCommand]
    private async Task SearchAsync()
    {
        PageIndex = 1;
        await RunAsync(FetchPageAsync, Title).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RefreshAsync() => await RunAsync(FetchPageAsync, Title).ConfigureAwait(true);

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private async Task PreviousPageAsync()
    {
        PageIndex--;
        await RunAsync(FetchPageAsync, Title).ConfigureAwait(true);
    }

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private async Task NextPageAsync()
    {
        PageIndex++;
        await RunAsync(FetchPageAsync, Title).ConfigureAwait(true);
    }

    private bool CanGoPrevious() => PageIndex > 1;

    private bool CanGoNext() => PageIndex < PageCount;

    private async Task FetchPageAsync(CancellationToken cancellationToken)
    {
        long? selectedKey = SelectedItem is null ? null : KeyOf(SelectedItem);
        PagedResult<TItem> result = await QueryAsync(new PageRequest(PageIndex - 1, DefaultPageSize), cancellationToken).ConfigureAwait(true);
        Items.Clear();
        foreach (TItem item in result.Items)
        {
            Items.Add(item);
        }

        TotalCount = result.TotalCount;
        if (PageIndex > PageCount)
        {
            PageIndex = PageCount;
        }

        SelectedItem = selectedKey is null ? null : FindByKey(result.Items, selectedKey.Value);
        PreviousPageCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Идентификатор на реда – за запазване на избора след презареждане.</summary>
    protected abstract long KeyOf(TItem item);

    private TItem? FindByKey(IReadOnlyList<TItem> items, long key)
    {
        foreach (TItem item in items)
        {
            if (KeyOf(item) == key)
            {
                return item;
            }
        }

        return null;
    }
}
