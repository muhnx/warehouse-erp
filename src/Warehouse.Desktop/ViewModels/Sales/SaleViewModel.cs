using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Common;
using Warehouse.Application.Partners;
using Warehouse.Application.Sales;
using Warehouse.Application.Settings;
using Warehouse.Application.Warehousing;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using Warehouse.Desktop.ViewModels.Documents;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Settings;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels.Sales;

/// <summary>
/// Бърза продажба на един екран: едно поле за баркод или наименование, списък с артикулите и бутон „Продай“.
/// Документът се създава, потвърждава и приключва наведнъж. Партидите и местата се избират автоматично (FEFO/FIFO).
/// </summary>
public sealed partial class SaleViewModel : WorkspaceViewModel, ILoadable, IDisposable
{
    private readonly ISaleService _sales;
    private readonly IPartnerService _partners;
    private readonly IWarehouseService _warehouses;
    private readonly ISettingsService _settings;
    private readonly ICurrentUserContext _currentUser;
    private readonly Func<DocumentEditorViewModel> _editorFactory;
    private readonly Debouncer _liveSearch = new(Debouncer.SearchDelay);
    private readonly SemaphoreSlim _addQueue = new(1, 1);
    private Guid? _sessionId;
    private string _searchText = string.Empty;
    private string? _suggestionsFor;
    private SaleItemDto? _selectedSuggestion;
    private ChoiceItem<long?>? _selectedWarehouse;
    private ChoiceItem<long?>? _selectedCustomer;
    private string? _message;
    private string? _lastSaleText;
    private long? _lastSaleId;
    private string _currency = string.Empty;

    public SaleViewModel(
        ViewModelServices services,
        ISaleService sales,
        IPartnerService partners,
        IWarehouseService warehouses,
        ISettingsService settings,
        ICurrentUserContext currentUser,
        Func<DocumentEditorViewModel> editorFactory)
        : base(services)
    {
        _sales = sales;
        _partners = partners;
        _warehouses = warehouses;
        _settings = settings;
        _currentUser = currentUser;
        _editorFactory = editorFactory;
        Lines.CollectionChanged += (_, _) => RaiseCartChanged();
    }

    public override string Title => "Продажба";

    public ObservableCollection<SaleLineViewModel> Lines { get; } = new();

    public ObservableCollection<SaleItemDto> Suggestions { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> Warehouses { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> Customers { get; } = new();

    /// <summary>Баркод, код или част от наименование. Докато се пише, отдолу излизат съвпаденията.</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                PendingSearch = _liveSearch.RunAsync(LiveSearchAsync);
            }
        }
    }

    /// <summary>Последното планирано търсене в реално време.</summary>
    public Task PendingSearch { get; private set; } = Task.CompletedTask;

    public SaleItemDto? SelectedSuggestion
    {
        get => _selectedSuggestion;
        set => SetProperty(ref _selectedSuggestion, value);
    }

    public bool HasSuggestions => Suggestions.Count > 0;

    public ChoiceItem<long?>? SelectedWarehouse
    {
        get => _selectedWarehouse;
        set
        {
            if (SetProperty(ref _selectedWarehouse, value))
            {
                ClearSearch();
            }
        }
    }

    /// <summary>Изборът на склад се вижда само при повече от един достъпен склад.</summary>
    public bool ShowWarehouse => Warehouses.Count > 1;

    /// <summary>Наличностите и серийните номера в продажбата са за избрания склад, затова той се сменя само преди първия артикул.</summary>
    public bool CanChangeWarehouse => IsEmpty;

    public ChoiceItem<long?>? SelectedCustomer
    {
        get => _selectedCustomer;
        set => SetProperty(ref _selectedCustomer, value);
    }

    public bool IsEmpty => Lines.Count == 0;

    public bool CanPost => Can(Code(Resources.Issues, Operations.Post));

    public string SellText => CanPost ? "Продай (F9)" : "Запиши чернова (F9)";

    public string TotalText => Money(Total(l => l.GrossAmount));

    public string NetTotalText => $"без ДДС: {Money(Total(l => l.NetAmount))}";

    /// <summary>Съобщение за непознат баркод или друг проблем с последното въвеждане.</summary>
    public string? Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    /// <summary>Потвърждение за последната записана продажба; остава, докато започне нова.</summary>
    public string? LastSaleText
    {
        get => _lastSaleText;
        private set => SetProperty(ref _lastSaleText, value);
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        // Екранът е един за цялата програма: след вход на друг потребител не остава чуждата продажба.
        if (_sessionId != _currentUser.SessionId)
        {
            _sessionId = _currentUser.SessionId;
            Reset();
            LastSaleText = null;
            _lastSaleId = null;
        }

        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        _currency = await _settings.GetAsync(SettingKeys.BaseCurrency, cancellationToken).ConfigureAwait(true) ?? string.Empty;
        await LoadWarehousesAsync(cancellationToken).ConfigureAwait(true);
        await LoadCustomersAsync(cancellationToken).ConfigureAwait(true);
        OnPropertyChanged(nameof(CanPost));
        OnPropertyChanged(nameof(SellText));
        RaiseCartChanged();
    }

    /// <summary>
    /// Enter в полето: добавя маркираното предложение, а при скенер – артикула с този баркод.
    /// Бързо последователно сканиране не губи кодове: полето се освобождава веднага, а кодовете се обработват един след друг.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task AddAsync()
    {
        string text = SearchText.Trim();
        if (text.Length == 0 || IsBusy)
        {
            return;
        }

        if (_suggestionsFor == text && SelectedSuggestion is { } selected)
        {
            AddItem(selected);
            return;
        }

        if (SelectedWarehouse?.Value is not long warehouseId)
        {
            Message = "Изберете склад.";
            return;
        }

        ClearSearch();
        await _addQueue.WaitAsync().ConfigureAwait(true);
        try
        {
            IReadOnlyList<SaleItemDto> found = await _sales.FindItemsAsync(text, warehouseId).ConfigureAwait(true);
            if (found.Count == 1)
            {
                AddItem(found[0], keepSearch: true);
            }
            else if (found.Count == 0)
            {
                Message = $"Няма артикул „{text}“.";
            }
            else if (SearchText.Length == 0)
            {
                // Няколко съвпадения: текстът се връща и потребителят избира от списъка.
                _searchText = text;
                OnPropertyChanged(nameof(SearchText));
                ShowSuggestions(text, found);
            }
            else
            {
                Message = $"„{text}“ отговаря на няколко артикула. Потърсете го отново и изберете от списъка.";
            }
        }
        catch (Exception ex)
        {
            Services.Errors.Handle(ex, Title);
        }
        finally
        {
            _addQueue.Release();
        }
    }

    [RelayCommand]
    private void AddSuggestion(SaleItemDto? item)
    {
        if (item is not null)
        {
            AddItem(item);
        }
    }

    [RelayCommand]
    private void MoveSelection(string? step)
    {
        if (Suggestions.Count == 0 || !int.TryParse(step, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int delta))
        {
            return;
        }

        int index = SelectedSuggestion is null ? -1 : Suggestions.IndexOf(SelectedSuggestion);
        SelectedSuggestion = Suggestions[Math.Clamp(index + delta, 0, Suggestions.Count - 1)];
    }

    [RelayCommand]
    private void ClearSearch()
    {
        _liveSearch.Cancel();
        _searchText = string.Empty;
        OnPropertyChanged(nameof(SearchText));
        ShowSuggestions(null, Array.Empty<SaleItemDto>());
        Message = null;
    }

    [RelayCommand]
    private static void Increase(SaleLineViewModel? line) => line?.Add(1m);

    [RelayCommand]
    private static void Decrease(SaleLineViewModel? line) => line?.Add(-1m);

    [RelayCommand]
    private void Remove(SaleLineViewModel? line)
    {
        if (line is not null)
        {
            line.PropertyChanged -= OnLineChanged;
            Lines.Remove(line);
        }
    }

    private bool HasLines() => !IsEmpty;

    [RelayCommand(CanExecute = nameof(HasLines))]
    private void Clear()
    {
        if (Services.Dialogs.Confirm("Да изчистя ли продажбата?", Title))
        {
            Reset();
        }
    }

    private bool CanSell() => !IsEmpty && !IsBusy && Lines.All(l => l.Quantity is not null);

    [RelayCommand(CanExecute = nameof(CanSell))]
    private async Task SellAsync()
    {
        // Изчаква последния сканиран код, за да влезе и той в продажбата. Код, сканиран по време на записа, остава за следващата.
        await _addQueue.WaitAsync().ConfigureAwait(true);
        try
        {
            if (!CanSell() || SelectedWarehouse?.Value is not long warehouseId)
            {
                return;
            }

            var sale = new SaleModel(
                warehouseId,
                SelectedCustomer?.Value,
                Lines.Select(l => new SaleLineModel(l.Item.ProductId, l.Item.UnitId, l.Quantity!.Value, l.Item.UnitPrice, l.Item.SerialNumberId)).ToList());
            string total = TotalText;
            SaleResultDto? result = null;
            if (!await RunAsync(async ct => result = await _sales.SellAsync(sale, ct).ConfigureAwait(true), Title).ConfigureAwait(true) || result is null)
            {
                return;
            }

            Reset();
            _lastSaleId = result.DocumentId;
            LastSaleText = result.IsPosted
                ? $"Продажба {result.Number} е записана: {total}"
                : $"Продажбата е записана като чернова ({total}). Управителят я приключва от „Изписвания“.";
        }
        finally
        {
            _addQueue.Release();
        }
    }

    /// <summary>Отваря документа на последната продажба (преглед, етикети, сторно).</summary>
    [RelayCommand]
    private void OpenLastSale()
    {
        if (_lastSaleId is long id)
        {
            DocumentEditorViewModel editor = _editorFactory();
            editor.Open(id, DocumentType.Sale);
            Services.Windows.ShowDialog(editor);
        }
    }

    public void Dispose()
    {
        _liveSearch.Cancel();
        _addQueue.Dispose();
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(IsBusy))
        {
            SellCommand.NotifyCanExecuteChanged();
        }
    }

    private void AddItem(SaleItemDto item, bool keepSearch = false)
    {
        if (!keepSearch)
        {
            ClearSearch();
        }

        if (item is { TracksSerialNumbers: true, SerialNumberId: null })
        {
            Message = $"„{item.Name}“ се продава със сериен номер, а в склада няма наличен.";
            return;
        }

        Message = null;
        LastSaleText = null;
        SaleLineViewModel? existing = Lines.FirstOrDefault(l => l.Item.ProductId == item.ProductId && l.Item.UnitId == item.UnitId
            && l.Item.SerialNumberId == item.SerialNumberId);
        if (existing is null)
        {
            var line = new SaleLineViewModel(item);
            line.PropertyChanged += OnLineChanged;
            Lines.Add(line);
        }
        else if (existing.CanChangeQuantity)
        {
            existing.Add(1m);
        }
        else
        {
            Message = $"Сериен № {item.Serial} вече е добавен.";
        }
    }

    private async Task LiveSearchAsync(CancellationToken cancellationToken)
    {
        string text = SearchText.Trim();
        if (text.Length < 2 || SelectedWarehouse?.Value is not long warehouseId)
        {
            ShowSuggestions(null, Array.Empty<SaleItemDto>());
            return;
        }

        try
        {
            IReadOnlyList<SaleItemDto> found = await _sales.FindItemsAsync(text, warehouseId, cancellationToken).ConfigureAwait(true);
            cancellationToken.ThrowIfCancellationRequested();
            ShowSuggestions(text, found);
            Message = found.Count == 0 ? $"Няма артикул „{text}“." : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Services.Errors.Handle(ex, Title);
        }
    }

    private void ShowSuggestions(string? text, IReadOnlyList<SaleItemDto> items)
    {
        _suggestionsFor = text;
        Suggestions.Clear();
        foreach (SaleItemDto item in items)
        {
            Suggestions.Add(item);
        }

        SelectedSuggestion = Suggestions.FirstOrDefault();
        OnPropertyChanged(nameof(HasSuggestions));
    }

    private void Reset()
    {
        foreach (SaleLineViewModel line in Lines)
        {
            line.PropertyChanged -= OnLineChanged;
        }

        Lines.Clear();
        ClearSearch();
        SelectedCustomer = Customers.FirstOrDefault();
    }

    private void OnLineChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SaleLineViewModel.Quantity))
        {
            RaiseCartChanged();
        }
    }

    private void RaiseCartChanged()
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(CanChangeWarehouse));
        OnPropertyChanged(nameof(TotalText));
        OnPropertyChanged(nameof(NetTotalText));
        SellCommand.NotifyCanExecuteChanged();
        ClearCommand.NotifyCanExecuteChanged();
    }

    private decimal? Total(Func<SaleLineViewModel, decimal?> amount) =>
        Lines.Any(l => l.Item.UnitPrice is null) ? null : Lines.Sum(l => amount(l) ?? 0m);

    private string Money(decimal? amount) =>
        amount is decimal value ? string.Format(CultureInfo.CurrentCulture, "{0:N2} {1}", value, _currency).TrimEnd() : "—";

    private async Task LoadWarehousesAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<WarehouseDto> warehouses = await _warehouses.GetWarehousesAsync(includeInactive: false, cancellationToken).ConfigureAwait(true);
        long? selected = SelectedWarehouse?.Value;
        if (selected is not null && !warehouses.Any(w => w.Id == selected && Access?.CanAccessWarehouse(w.Id) == true))
        {
            // Складът вече не е достъпен: редовете са с наличности от него.
            Reset();
        }

        Warehouses.Clear();
        foreach (WarehouseDto warehouse in warehouses.Where(w => Access?.CanAccessWarehouse(w.Id) == true))
        {
            Warehouses.Add(new ChoiceItem<long?>(warehouse.Id, warehouse.Name));
        }

        SelectedWarehouse = Warehouses.FirstOrDefault(w => w.Value == selected) ?? Warehouses.FirstOrDefault();
        OnPropertyChanged(nameof(ShowWarehouse));
        if (Warehouses.Count == 0)
        {
            Message = "Нямате достъп до склад. Администраторът дава достъп от „Потребители“.";
        }
    }

    private async Task LoadCustomersAsync(CancellationToken cancellationToken)
    {
        var customers = new List<ChoiceItem<long?>> { new(null, "Клиент на дребно") };
        if (Can(Code(Resources.Partners, Operations.View)))
        {
            PagedResult<PartnerListItemDto> partners = await _partners.SearchAsync(new PartnerSearch(IsCustomer: true), new PageRequest(0, 500), cancellationToken)
                .ConfigureAwait(true);
            customers.AddRange(partners.Items
                .Where(p => !string.Equals(p.Code, ISaleService.RetailCustomerCode, StringComparison.OrdinalIgnoreCase))
                .Select(p => new ChoiceItem<long?>(p.Id, p.Name)));
        }

        long? selected = SelectedCustomer?.Value;
        Customers.Clear();
        foreach (ChoiceItem<long?> customer in customers)
        {
            Customers.Add(customer);
        }

        SelectedCustomer = Customers.FirstOrDefault(c => c.Value == selected) ?? Customers[0];
    }
}
