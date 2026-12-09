using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Common;
using Warehouse.Application.Preferences;
using Warehouse.Application.Reports;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels;

/// <summary>
/// Списък с търсене в реално време (резултатите се обновяват 300 ms след последния натиснат клавиш), странициране, избор на видими колони, групиране, запазени филтри, експорт и печат на целия резултат.
/// Наследниците задават заявката, колоните, филтрите и командите за редакция.
/// </summary>
public abstract partial class PagedListViewModel<TItem> : WorkspaceViewModel, ILoadable
    where TItem : class
{
    public const int DefaultPageSize = 100;

    /// <summary>Горна граница на редовете при експорт и печат, за да не се зареди неограничено количество данни в паметта.</summary>
    public const int MaxExportRows = 100_000;

    private const string SearchKey = "search";

    private string _searchText = string.Empty;
    private int _pageIndex = 1;
    private int _totalCount;
    private TItem? _selectedItem;
    private ChoiceItem<string?>? _selectedGroup;
    private SavedFilter? _selectedSavedFilter;
    private bool _restoringPreferences;
    private bool _isLoaded;
    private bool _isSearching;
    private readonly Debouncer _liveSearch = new(Debouncer.SearchDelay);

    protected PagedListViewModel(ViewModelServices services)
        : base(services)
    {
        foreach (ListColumn column in CreateColumns())
        {
            column.PropertyChanged += OnColumnChanged;
            Columns.Add(column);
        }

        GroupOptions = new[] { new ChoiceItem<string?>(null, "(без групиране)") }
            .Concat(Columns.Where(c => c.GroupPath is not null).Select(c => new ChoiceItem<string?>(c.GroupPath, c.Header)))
            .ToList();
        _selectedGroup = GroupOptions[0];
    }

    /// <summary>Колоните на списъка; ключовете съвпадат с <c>GridColumn.Key</c> в изгледа.</summary>
    public ObservableCollection<ListColumn> Columns { get; } = new();

    public IReadOnlyList<ChoiceItem<string?>> GroupOptions { get; }

    public ChoiceItem<string?>? SelectedGroup
    {
        get => _selectedGroup;
        set
        {
            if (SetProperty(ref _selectedGroup, value))
            {
                OnPropertyChanged(nameof(GroupByPath));
            }
        }
    }

    /// <summary>Свойството, по което се групират редовете на текущата страница.</summary>
    public string? GroupByPath => SelectedGroup?.Value;

    public ObservableCollection<SavedFilter> SavedFilters { get; } = new();

    /// <summary>Избор на запазен филтър: прилага стойностите и търси.</summary>
    public SavedFilter? SelectedSavedFilter
    {
        get => _selectedSavedFilter;
        set
        {
            if (SetProperty(ref _selectedSavedFilter, value))
            {
                DeleteSavedFilterCommand.NotifyCanExecuteChanged();
                if (value is not null && !_restoringPreferences)
                {
                    _ = ApplySavedFilterAsync(value);
                }
            }
        }
    }

    public bool CanExport => Can(Code(Resources.Reports, Operations.Export));

    /// <summary>Ключ за запазване на настройките на изгледа.</summary>
    protected virtual string ViewKey => "list:" + GetType().Name;

    public ObservableCollection<TItem> Items { get; } = new();

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                ScheduleLiveSearch();
            }
        }
    }

    /// <summary>Тече търсене в реално време. Показва се малък индикатор, без да се блокира полето за търсене.</summary>
    public bool IsSearching
    {
        get => _isSearching;
        private set => SetProperty(ref _isSearching, value);
    }

    /// <summary>Последното планирано търсене в реално време; завършва след изпълнението или отмяната му.</summary>
    public Task PendingSearch { get; private set; } = Task.CompletedTask;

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
        OnPropertyChanged(nameof(CanExport));
        await OnFirstLoadAsync(cancellationToken).ConfigureAwait(true);
        await LoadPreferencesAsync(cancellationToken).ConfigureAwait(true);
        await FetchPageAsync(cancellationToken).ConfigureAwait(true);
        _isLoaded = true;
    }

    /// <summary>Задава стойност на филтър и при промяна обновява списъка в реално време.</summary>
    protected bool SetFilter<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (!SetProperty(ref field, value, propertyName))
        {
            return false;
        }

        ScheduleLiveSearch();
        return true;
    }

    /// <summary>
    /// Планира търсене в реално време. Извиква се при промяна на текста за търсене, а наследниците –
    /// и при промяна на своите филтри (категория, статус, период и др.). Преди първото зареждане не прави нищо.
    /// </summary>
    protected void ScheduleLiveSearch()
    {
        if (!_isLoaded || _restoringPreferences)
        {
            return;
        }

        PendingSearch = _liveSearch.RunAsync(LiveSearchAsync);
    }

    /// <summary>Колоните за избор, експорт и печат. По подразбиране списъкът няма такива.</summary>
    protected virtual IEnumerable<ListColumn> CreateColumns() => Array.Empty<ListColumn>();

    /// <summary>Записва стойностите на филтрите на наследника (търсенето се записва от базовия клас).</summary>
    protected virtual void CaptureFilter(IDictionary<string, string?> values)
    {
    }

    /// <summary>Възстановява филтрите на наследника от запазен филтър.</summary>
    protected virtual void RestoreFilter(IReadOnlyDictionary<string, string?> values)
    {
    }

    /// <summary>Описание на активните филтри за заглавието при печат и експорт.</summary>
    protected virtual string DescribeFilter() => string.IsNullOrWhiteSpace(SearchText) ? string.Empty : $"Търсене: {SearchText.Trim()}";

    /// <summary>Зарежда справочните данни за филтрите (категории, складове и др.).</summary>
    protected virtual Task OnFirstLoadAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    protected abstract Task<PagedResult<TItem>> QueryAsync(PageRequest page, CancellationToken cancellationToken);

    protected virtual void OnSelectedItemChanged()
    {
    }

    /// <summary>Презарежда текущата страница, например след запис в диалог.</summary>
    protected Task<bool> ReloadAsync() => RunAsync(FetchPageAsync, Title);

    private async Task LiveSearchAsync(CancellationToken cancellationToken)
    {
        PageIndex = 1;
        IsSearching = true;
        try
        {
            await FetchPageAsync(cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Services.Errors.Handle(ex, Title);
        }
        finally
        {
            IsSearching = false;
        }
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        _liveSearch.Cancel();
        PageIndex = 1;
        await RunAsync(FetchPageAsync, Title).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        _liveSearch.Cancel();
        await RunAsync(FetchPageAsync, Title).ConfigureAwait(true);
    }

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private async Task PreviousPageAsync()
    {
        _liveSearch.Cancel();
        PageIndex--;
        await RunAsync(FetchPageAsync, Title).ConfigureAwait(true);
    }

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private async Task NextPageAsync()
    {
        _liveSearch.Cancel();
        PageIndex++;
        await RunAsync(FetchPageAsync, Title).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task SaveFilterAsync()
    {
        string? name = Services.AskText("Запазване на филтър", "Име на филтъра (съществуващ филтър със същото име се заменя):");
        if (name is null)
        {
            return;
        }

        var values = new Dictionary<string, string?>(StringComparer.Ordinal) { [SearchKey] = SearchText };
        CaptureFilter(values);
        var filter = new SavedFilter(name, values);
        if (await RunAsync(ct => Services.Preferences.SaveFilterAsync(ViewKey, filter, ct), "Запазване на филтър").ConfigureAwait(true))
        {
            await RunAsync(LoadPreferencesAsync, "Запазени филтри").ConfigureAwait(true);
            _restoringPreferences = true;
            SelectedSavedFilter = SavedFilters.FirstOrDefault(f => string.Equals(f.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
            _restoringPreferences = false;
        }
    }

    private bool CanDeleteSavedFilter() => SelectedSavedFilter is not null;

    [RelayCommand(CanExecute = nameof(CanDeleteSavedFilter))]
    private async Task DeleteSavedFilterAsync()
    {
        if (SelectedSavedFilter is not { } filter || !Services.Dialogs.Confirm($"Да изтрия ли запазения филтър „{filter.Name}“?"))
        {
            return;
        }

        if (await RunAsync(ct => Services.Preferences.DeleteFilterAsync(ViewKey, filter.Name, ct), "Изтриване на филтър").ConfigureAwait(true))
        {
            await RunAsync(LoadPreferencesAsync, "Запазени филтри").ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task ResetColumnsAsync()
    {
        _restoringPreferences = true;
        foreach (ListColumn column in Columns)
        {
            column.IsVisible = column.DefaultVisible;
        }

        _restoringPreferences = false;
        await RunAsync(ct => Services.Preferences.SaveVisibleColumnsAsync(ViewKey, null, ct), "Колони").ConfigureAwait(true);
    }

    /// <summary>Експорт на целия резултат по активните филтри (всички страници) с видимите колони и избраното групиране.</summary>
    [RelayCommand]
    private async Task ExportAsync(ExportFormat format)
    {
        ReportView? view = await BuildViewAsync().ConfigureAwait(true);
        if (view is not null)
        {
            await ExportViewAsync(view, format).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task PrintAsync()
    {
        ReportView? view = await BuildViewAsync().ConfigureAwait(true);
        if (view is not null)
        {
            PrintView(view);
        }
    }

    private async Task<ReportView?> BuildViewAsync()
    {
        List<ListColumn> visible = Columns.Where(c => c.IsVisible).ToList();
        if (visible.Count == 0)
        {
            Services.Dialogs.ShowWarning("Изберете поне една видима колона.");
            return null;
        }

        var items = new List<TItem>();
        if (!await RunAsync(async ct =>
            {
                int pageIndex = 0;
                while (items.Count < MaxExportRows)
                {
                    PagedResult<TItem> page = await QueryAsync(new PageRequest(pageIndex, 500), ct).ConfigureAwait(true);
                    items.AddRange(page.Items);
                    if (page.Items.Count == 0 || items.Count >= page.TotalCount)
                    {
                        break;
                    }

                    pageIndex++;
                }
            }, "Подготовка на данните").ConfigureAwait(true))
        {
            return null;
        }

        var table = new ReportTable(
            Title,
            visible.Select(c => new ReportColumn(c.Key, c.Header, c.Kind)).ToList(),
            items.Select(item => visible.Select(c => c.ValueOf(item)).ToArray()).ToList(),
            DescribeFilter());
        string? groupKey = visible.FirstOrDefault(c => c.GroupPath is not null && c.GroupPath == GroupByPath)?.Key;
        return ReportLayout.Build(table, new ReportLayoutOptions(groupKey, ShowTotals: groupKey is not null));
    }

    private async Task ApplySavedFilterAsync(SavedFilter filter)
    {
        _restoringPreferences = true;
        try
        {
            SearchText = filter.Values.TryGetValue(SearchKey, out string? search) ? search ?? string.Empty : string.Empty;
            RestoreFilter(filter.Values);
        }
        finally
        {
            _restoringPreferences = false;
        }

        _liveSearch.Cancel();
        PageIndex = 1;
        await RunAsync(FetchPageAsync, Title).ConfigureAwait(true);
    }

    private async Task LoadPreferencesAsync(CancellationToken cancellationToken)
    {
        ViewPreferences preferences = await Services.Preferences.GetAsync(ViewKey, cancellationToken).ConfigureAwait(true);
        _restoringPreferences = true;
        try
        {
            string? selected = SelectedSavedFilter?.Name;
            SavedFilters.Clear();
            foreach (SavedFilter filter in preferences.Filters)
            {
                SavedFilters.Add(filter);
            }

            _selectedSavedFilter = SavedFilters.FirstOrDefault(f => f.Name == selected);
            OnPropertyChanged(nameof(SelectedSavedFilter));
            DeleteSavedFilterCommand.NotifyCanExecuteChanged();
            if (preferences.VisibleColumns is { } visible)
            {
                foreach (ListColumn column in Columns)
                {
                    column.IsVisible = visible.Contains(column.Key);
                }
            }
        }
        finally
        {
            _restoringPreferences = false;
        }
    }

    private void OnColumnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_restoringPreferences || e.PropertyName != nameof(ListColumn.IsVisible))
        {
            return;
        }

        List<string> visible = Columns.Where(c => c.IsVisible).Select(c => c.Key).ToList();
        _ = SaveColumnsAsync(visible);
    }

    private async Task SaveColumnsAsync(IReadOnlyList<string> visible)
    {
        try
        {
            await Services.Preferences.SaveVisibleColumnsAsync(ViewKey, visible).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Services.Errors.Handle(ex, "Запазване на колоните");
        }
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
