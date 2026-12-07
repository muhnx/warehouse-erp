using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Catalog;
using Warehouse.Application.Common;
using Warehouse.Application.Partners;
using Warehouse.Application.Preferences;
using Warehouse.Application.Reports;
using Warehouse.Application.Warehousing;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using Warehouse.Desktop.ViewModels.Catalog;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels.Reports;

/// <summary>
/// Екран „Справки“: избор на справка, параметри (период, склад, артикул, категория, контрагент, потребител, дни),
/// групиране, сортиране, междинни и общи суми, запазени параметри, печат и експорт в CSV, Excel и PDF.
/// </summary>
public sealed partial class ReportsViewModel : WorkspaceViewModel, ILoadable
{
    private readonly IReportService _reports;
    private readonly IWarehouseService _warehouses;
    private readonly ICatalogReferenceService _references;
    private readonly IPartnerService _partners;
    private readonly Func<ProductPickerViewModel> _pickerFactory;
    private ReportDescriptor? _selectedReport;
    private DateTime? _fromDate;
    private DateTime? _toDate;
    private DateTime? _asOfDate;
    private ChoiceItem<long?>? _selectedWarehouse;
    private ChoiceItem<long?>? _selectedCategory;
    private ChoiceItem<long?>? _selectedPartner;
    private ChoiceItem<long?>? _selectedUser;
    private long? _productId;
    private string _productText = "(всички артикули)";
    private int _days;
    private bool _includeZero;
    private ReportTable? _table;
    private ReportView? _view;
    private ChoiceItem<string?>? _selectedGroup;
    private ChoiceItem<string?>? _selectedSort;
    private bool _sortDescending;
    private bool _showTotals = true;
    private SavedFilter? _selectedSavedFilter;
    private bool _applying;

    public ReportsViewModel(
        ViewModelServices services,
        IReportService reports,
        IWarehouseService warehouses,
        ICatalogReferenceService references,
        IPartnerService partners,
        Func<ProductPickerViewModel> pickerFactory)
        : base(services)
    {
        _reports = reports;
        _warehouses = warehouses;
        _references = references;
        _partners = partners;
        _pickerFactory = pickerFactory;
        DateTime today = DateTime.Today;
        _fromDate = new DateTime(today.Year, today.Month, 1);
        _toDate = today;
        _asOfDate = today;
    }

    public override string Title => "Справки";

    public ObservableCollection<ReportDescriptor> Reports { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> Warehouses { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> Categories { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> Partners { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> Users { get; } = new();

    public ObservableCollection<ChoiceItem<string?>> GroupOptions { get; } = new();

    public ObservableCollection<ChoiceItem<string?>> SortOptions { get; } = new();

    public ObservableCollection<SavedFilter> SavedFilters { get; } = new();

    public bool CanExport => Can(Code(Resources.Reports, Operations.Export));

    public ReportDescriptor? SelectedReport
    {
        get => _selectedReport;
        set
        {
            if (SetProperty(ref _selectedReport, value))
            {
                OnReportChanged();
            }
        }
    }

    public bool HasReport => SelectedReport is not null;

    public bool UsesPeriod => Uses(ReportParameterKinds.Period);

    public bool UsesAsOfDate => Uses(ReportParameterKinds.AsOfDate);

    public bool UsesWarehouse => Uses(ReportParameterKinds.Warehouse);

    public bool UsesProduct => Uses(ReportParameterKinds.Product);

    public bool UsesCategory => Uses(ReportParameterKinds.Category);

    public bool UsesPartner => Uses(ReportParameterKinds.Partner);

    public bool UsesUser => Uses(ReportParameterKinds.User);

    public bool UsesDays => Uses(ReportParameterKinds.Days);

    public bool UsesIncludeZero => Uses(ReportParameterKinds.IncludeZero);

    public DateTime? FromDate
    {
        get => _fromDate;
        set => SetProperty(ref _fromDate, value);
    }

    public DateTime? ToDate
    {
        get => _toDate;
        set => SetProperty(ref _toDate, value);
    }

    public DateTime? AsOfDate
    {
        get => _asOfDate;
        set => SetProperty(ref _asOfDate, value);
    }

    public ChoiceItem<long?>? SelectedWarehouse
    {
        get => _selectedWarehouse;
        set => SetProperty(ref _selectedWarehouse, value);
    }

    public ChoiceItem<long?>? SelectedCategory
    {
        get => _selectedCategory;
        set => SetProperty(ref _selectedCategory, value);
    }

    public ChoiceItem<long?>? SelectedPartner
    {
        get => _selectedPartner;
        set => SetProperty(ref _selectedPartner, value);
    }

    public ChoiceItem<long?>? SelectedUser
    {
        get => _selectedUser;
        set => SetProperty(ref _selectedUser, value);
    }

    public string ProductText
    {
        get => _productText;
        private set => SetProperty(ref _productText, value);
    }

    public int Days
    {
        get => _days;
        set => SetProperty(ref _days, value);
    }

    public bool IncludeZero
    {
        get => _includeZero;
        set => SetProperty(ref _includeZero, value);
    }

    /// <summary>Подредената справка, показвана в таблицата.</summary>
    public ReportView? View
    {
        get => _view;
        private set
        {
            if (SetProperty(ref _view, value))
            {
                OnPropertyChanged(nameof(HasResult));
                OnPropertyChanged(nameof(ResultInfo));
            }
        }
    }

    public bool HasResult => View is not null;

    public string ResultInfo => View is null ? string.Empty : $"{View.DataRowCount} реда · {View.Table.Subtitle}";

    public ChoiceItem<string?>? SelectedGroup
    {
        get => _selectedGroup;
        set
        {
            if (SetProperty(ref _selectedGroup, value))
            {
                Relayout();
            }
        }
    }

    public ChoiceItem<string?>? SelectedSort
    {
        get => _selectedSort;
        set
        {
            if (SetProperty(ref _selectedSort, value))
            {
                Relayout();
            }
        }
    }

    public bool SortDescending
    {
        get => _sortDescending;
        set
        {
            if (SetProperty(ref _sortDescending, value))
            {
                Relayout();
            }
        }
    }

    public bool ShowTotals
    {
        get => _showTotals;
        set
        {
            if (SetProperty(ref _showTotals, value))
            {
                Relayout();
            }
        }
    }

    public SavedFilter? SelectedSavedFilter
    {
        get => _selectedSavedFilter;
        set
        {
            if (SetProperty(ref _selectedSavedFilter, value))
            {
                DeleteSavedFilterCommand.NotifyCanExecuteChanged();
                if (value is not null && !_applying)
                {
                    Restore(value.Values);
                }
            }
        }
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        OnPropertyChanged(nameof(CanExport));
        Reports.Clear();
        foreach (ReportDescriptor report in await _reports.GetAvailableAsync(cancellationToken).ConfigureAwait(true))
        {
            Reports.Add(report);
        }

        Warehouses.Clear();
        Warehouses.Add(new ChoiceItem<long?>(null, "Всички складове"));
        foreach (WarehouseDto warehouse in (await _warehouses.GetWarehousesAsync(includeInactive: true, cancellationToken).ConfigureAwait(true))
                     .Where(w => Access?.CanAccessWarehouse(w.Id) == true))
        {
            Warehouses.Add(new ChoiceItem<long?>(warehouse.Id, $"{warehouse.Code} – {warehouse.Name}"));
        }

        IReadOnlyList<CategoryDto> categories = await _references.GetCategoriesAsync(includeInactive: true, cancellationToken).ConfigureAwait(true);
        Categories.Clear();
        Categories.Add(new ChoiceItem<long?>(null, "Всички категории"));
        foreach (CategoryDto category in CategoryTree.Flatten(categories))
        {
            Categories.Add(new ChoiceItem<long?>(category.Id, CategoryTree.IndentedName(category, categories)));
        }

        Partners.Clear();
        Partners.Add(new ChoiceItem<long?>(null, "Всички контрагенти"));
        if (Can(Code(Resources.Partners, Operations.View)))
        {
            PagedResult<PartnerListItemDto> partners = await _partners.SearchAsync(new PartnerSearch(), new PageRequest(0, 500), cancellationToken).ConfigureAwait(true);
            foreach (PartnerListItemDto partner in partners.Items)
            {
                Partners.Add(new ChoiceItem<long?>(partner.Id, $"{partner.Code} – {partner.Name}"));
            }
        }

        Users.Clear();
        Users.Add(new ChoiceItem<long?>(null, "Всички потребители"));
        if (Can(Code(Resources.AuditLog, Operations.View)))
        {
            foreach (ReportUserChoice user in await _reports.GetUsersAsync(cancellationToken).ConfigureAwait(true))
            {
                Users.Add(new ChoiceItem<long?>(user.Id, $"{user.UserName} ({user.FullName})"));
            }
        }

        SelectedWarehouse = Warehouses[0];
        SelectedCategory = Categories[0];
        SelectedPartner = Partners[0];
        SelectedUser = Users[0];
        SelectedReport = Reports.FirstOrDefault();
    }

    private bool CanRun() => SelectedReport is not null;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        if (SelectedReport is not { } report)
        {
            return;
        }

        if (report.Uses(ReportParameterKinds.Period) && FromDate > ToDate)
        {
            Services.Dialogs.ShowWarning("Началната дата е след крайната.");
            return;
        }

        if (report.Code == "stock-card" && _productId is null)
        {
            Services.Dialogs.ShowWarning("Изберете артикул за складовия картон.");
            return;
        }

        ReportParameters parameters = BuildParameters();
        ReportTable? table = null;
        if (await RunAsync(async ct => table = await _reports.RunAsync(report.Code, parameters, ct).ConfigureAwait(true), report.Title).ConfigureAwait(true)
            && table is not null)
        {
            ApplyTable(table, report);
        }
    }

    [RelayCommand]
    private async Task PickProductAsync()
    {
        ProductPickerViewModel picker = _pickerFactory();
        if (Services.Windows.ShowDialog(picker) && picker.SelectedProduct is { } product)
        {
            _productId = product.Id;
            ProductText = $"{product.Code} – {product.Name}";
        }

        await Task.CompletedTask.ConfigureAwait(true);
    }

    [RelayCommand]
    private void ClearProduct()
    {
        _productId = null;
        ProductText = "(всички артикули)";
    }

    [RelayCommand]
    private async Task ExportAsync(ExportFormat format)
    {
        if (View is not null)
        {
            await ExportViewAsync(View, format).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private void Print()
    {
        if (View is not null)
        {
            PrintView(View);
        }
    }

    [RelayCommand]
    private async Task SaveFilterAsync()
    {
        if (SelectedReport is not { } report)
        {
            return;
        }

        string? name = Services.AskText("Запазване на параметри", $"Име за параметрите на справка „{report.Title}“:");
        if (name is null)
        {
            return;
        }

        var filter = new SavedFilter(name, Capture());
        if (await RunAsync(ct => Services.Preferences.SaveFilterAsync(ViewKey(report), filter, ct), "Запазване на параметри").ConfigureAwait(true))
        {
            await RunAsync(ct => LoadSavedFiltersAsync(report, ct), "Запазени параметри").ConfigureAwait(true);
        }
    }

    private bool CanDeleteSavedFilter() => SelectedSavedFilter is not null;

    [RelayCommand(CanExecute = nameof(CanDeleteSavedFilter))]
    private async Task DeleteSavedFilterAsync()
    {
        if (SelectedReport is not { } report || SelectedSavedFilter is not { } filter
            || !Services.Dialogs.Confirm($"Да изтрия ли запазените параметри „{filter.Name}“?"))
        {
            return;
        }

        if (await RunAsync(ct => Services.Preferences.DeleteFilterAsync(ViewKey(report), filter.Name, ct), "Изтриване на параметри").ConfigureAwait(true))
        {
            await RunAsync(ct => LoadSavedFiltersAsync(report, ct), "Запазени параметри").ConfigureAwait(true);
        }
    }

    private void OnReportChanged()
    {
        View = null;
        _table = null;
        GroupOptions.Clear();
        SortOptions.Clear();
        Days = SelectedReport?.DefaultDays ?? 0;
        foreach (string name in new[]
                 {
                     nameof(HasReport), nameof(UsesPeriod), nameof(UsesAsOfDate), nameof(UsesWarehouse), nameof(UsesProduct),
                     nameof(UsesCategory), nameof(UsesPartner), nameof(UsesUser), nameof(UsesDays), nameof(UsesIncludeZero),
                 })
        {
            OnPropertyChanged(name);
        }

        RunCommand.NotifyCanExecuteChanged();
        if (SelectedReport is { } report)
        {
            _ = RunAsync(ct => LoadSavedFiltersAsync(report, ct), "Запазени параметри");
        }
    }

    private void ApplyTable(ReportTable table, ReportDescriptor report)
    {
        _table = table;
        _applying = true;
        try
        {
            GroupOptions.Clear();
            GroupOptions.Add(new ChoiceItem<string?>(null, "(без групиране)"));
            foreach (ReportColumn column in table.Columns.Where(c => c.Kind is ReportColumnKind.Text or ReportColumnKind.Date))
            {
                GroupOptions.Add(new ChoiceItem<string?>(column.Key, column.Header));
            }

            SortOptions.Clear();
            SortOptions.Add(new ChoiceItem<string?>(null, "(по подразбиране)"));
            foreach (ReportColumn column in table.Columns)
            {
                SortOptions.Add(new ChoiceItem<string?>(column.Key, column.Header));
            }

            string? group = _selectedGroup?.Value ?? report.DefaultGroupKey;
            _selectedGroup = GroupOptions.FirstOrDefault(g => g.Value == group) ?? GroupOptions[0];
            _selectedSort = SortOptions.FirstOrDefault(s => s.Value == _selectedSort?.Value) ?? SortOptions[0];
            OnPropertyChanged(nameof(SelectedGroup));
            OnPropertyChanged(nameof(SelectedSort));
        }
        finally
        {
            _applying = false;
        }

        Relayout();
    }

    private void Relayout()
    {
        if (_table is null || _applying)
        {
            return;
        }

        View = ReportLayout.Build(_table, new ReportLayoutOptions(SelectedGroup?.Value, SelectedSort?.Value, SortDescending, ShowTotals));
    }

    private ReportParameters BuildParameters() => new()
    {
        FromDate = UsesPeriod && FromDate is DateTime from ? DateOnly.FromDateTime(from) : null,
        ToDate = UsesPeriod && ToDate is DateTime to ? DateOnly.FromDateTime(to) : null,
        AsOfDate = UsesAsOfDate && AsOfDate is DateTime asOf ? DateOnly.FromDateTime(asOf) : null,
        WarehouseId = UsesWarehouse ? SelectedWarehouse?.Value : null,
        ProductId = UsesProduct ? _productId : null,
        CategoryId = UsesCategory ? SelectedCategory?.Value : null,
        PartnerId = UsesPartner ? SelectedPartner?.Value : null,
        UserId = UsesUser ? SelectedUser?.Value : null,
        Days = UsesDays && Days > 0 ? Days : null,
        IncludeZero = UsesIncludeZero && IncludeZero,
    };

    private Dictionary<string, string?> Capture() => new(StringComparer.Ordinal)
    {
        ["from"] = FilterValues.From(FromDate),
        ["to"] = FilterValues.From(ToDate),
        ["asOf"] = FilterValues.From(AsOfDate),
        ["warehouse"] = FilterValues.From(SelectedWarehouse?.Value),
        ["category"] = FilterValues.From(SelectedCategory?.Value),
        ["partner"] = FilterValues.From(SelectedPartner?.Value),
        ["user"] = FilterValues.From(SelectedUser?.Value),
        ["product"] = FilterValues.From(_productId),
        ["productText"] = _productId is null ? null : ProductText,
        ["days"] = FilterValues.From((long?)Days),
        ["zero"] = FilterValues.From(IncludeZero),
        ["group"] = SelectedGroup?.Value,
        ["sort"] = SelectedSort?.Value,
        ["desc"] = FilterValues.From(SortDescending),
    };

    private void Restore(IReadOnlyDictionary<string, string?> values)
    {
        FromDate = FilterValues.Date(values, "from") ?? FromDate;
        ToDate = FilterValues.Date(values, "to") ?? ToDate;
        AsOfDate = FilterValues.Date(values, "asOf") ?? AsOfDate;
        long? warehouse = FilterValues.Id(values, "warehouse");
        long? category = FilterValues.Id(values, "category");
        long? partner = FilterValues.Id(values, "partner");
        long? user = FilterValues.Id(values, "user");
        SelectedWarehouse = Warehouses.FirstOrDefault(w => w.Value == warehouse) ?? Warehouses[0];
        SelectedCategory = Categories.FirstOrDefault(c => c.Value == category) ?? Categories[0];
        SelectedPartner = Partners.FirstOrDefault(p => p.Value == partner) ?? Partners[0];
        SelectedUser = Users.FirstOrDefault(u => u.Value == user) ?? Users[0];
        _productId = FilterValues.Id(values, "product");
        ProductText = _productId is null ? "(всички артикули)" : values.GetValueOrDefault("productText") ?? $"#{_productId}";
        Days = FilterValues.Number(values, "days") ?? Days;
        IncludeZero = FilterValues.Bool(values, "zero");
        _sortDescending = FilterValues.Bool(values, "desc");
        OnPropertyChanged(nameof(SortDescending));
        string? group = values.GetValueOrDefault("group");
        string? sort = values.GetValueOrDefault("sort");
        _selectedGroup = new ChoiceItem<string?>(group, group ?? string.Empty);
        _selectedSort = new ChoiceItem<string?>(sort, sort ?? string.Empty);
        RunCommand.Execute(null);
    }

    private async Task LoadSavedFiltersAsync(ReportDescriptor report, CancellationToken cancellationToken)
    {
        ViewPreferences preferences = await Services.Preferences.GetAsync(ViewKey(report), cancellationToken).ConfigureAwait(true);
        _applying = true;
        SavedFilters.Clear();
        foreach (SavedFilter filter in preferences.Filters)
        {
            SavedFilters.Add(filter);
        }

        _selectedSavedFilter = null;
        OnPropertyChanged(nameof(SelectedSavedFilter));
        DeleteSavedFilterCommand.NotifyCanExecuteChanged();
        _applying = false;
    }

    private bool Uses(ReportParameterKinds kind) => SelectedReport?.Uses(kind) == true;

    private static string ViewKey(ReportDescriptor report) => "report:" + report.Code;
}
