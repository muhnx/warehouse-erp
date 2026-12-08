using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Catalog;
using Warehouse.Application.Inventory;
using Warehouse.Application.Warehousing;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using Warehouse.Desktop.ViewModels.Catalog;
using Warehouse.Domain.Enums;

namespace Warehouse.Desktop.ViewModels.Inventory;

/// <summary>Създаване на инвентаризация: склад, обхват (целият склад, зона, категория или избрани артикули) и сляпо броене.</summary>
public sealed partial class InventoryCreateViewModel : DialogViewModelBase, ILoadable
{
    private readonly IInventoryService _inventory;
    private readonly IWarehouseService _warehouses;
    private readonly ICatalogReferenceService _references;
    private readonly Func<ProductPickerViewModel> _pickerFactory;
    private ChoiceItem<long?>? _selectedWarehouse;
    private DateTime? _documentDate = DateTime.Today;
    private ChoiceItem<InventoryScopeType>? _selectedScope;
    private ChoiceItem<long?>? _selectedZone;
    private ChoiceItem<long?>? _selectedCategory;
    private ChoiceItem<long>? _selectedProduct;
    private bool _isBlindCount = true;
    private string? _notes;

    public InventoryCreateViewModel(
        ViewModelServices services,
        IInventoryService inventory,
        IWarehouseService warehouses,
        ICatalogReferenceService references,
        Func<ProductPickerViewModel> pickerFactory)
        : base(services)
    {
        _inventory = inventory;
        _warehouses = warehouses;
        _references = references;
        _pickerFactory = pickerFactory;
        Scopes = Enum.GetValues<InventoryScopeType>().Select(s => new ChoiceItem<InventoryScopeType>(s, DisplayNames.Of(s))).ToList();
        _selectedScope = Scopes[0];
    }

    public override string Title => "Нова инвентаризация";

    public override double PreferredWidth => 620;

    public override double PreferredHeight => 600;

    /// <summary>Идентификатор на създадената инвентаризация след успешен запис.</summary>
    public long? CreatedId { get; private set; }

    public ObservableCollection<ChoiceItem<long?>> Warehouses { get; } = new();

    public IReadOnlyList<ChoiceItem<InventoryScopeType>> Scopes { get; }

    public ObservableCollection<ChoiceItem<long?>> Zones { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> Categories { get; } = new();

    public ObservableCollection<ChoiceItem<long>> Products { get; } = new();

    public ChoiceItem<long?>? SelectedWarehouse
    {
        get => _selectedWarehouse;
        set
        {
            if (SetProperty(ref _selectedWarehouse, value))
            {
                _ = RunAsync(LoadZonesAsync, "Зони");
            }
        }
    }

    public DateTime? DocumentDate
    {
        get => _documentDate;
        set => SetProperty(ref _documentDate, value);
    }

    public ChoiceItem<InventoryScopeType>? SelectedScope
    {
        get => _selectedScope;
        set
        {
            if (SetProperty(ref _selectedScope, value))
            {
                OnPropertyChanged(nameof(IsZoneScope));
                OnPropertyChanged(nameof(IsCategoryScope));
                OnPropertyChanged(nameof(IsProductScope));
            }
        }
    }

    public bool IsZoneScope => SelectedScope?.Value == InventoryScopeType.Zone;

    public bool IsCategoryScope => SelectedScope?.Value == InventoryScopeType.Category;

    public bool IsProductScope => SelectedScope?.Value == InventoryScopeType.Products;

    public ChoiceItem<long?>? SelectedZone
    {
        get => _selectedZone;
        set => SetProperty(ref _selectedZone, value);
    }

    public ChoiceItem<long?>? SelectedCategory
    {
        get => _selectedCategory;
        set => SetProperty(ref _selectedCategory, value);
    }

    public ChoiceItem<long>? SelectedProduct
    {
        get => _selectedProduct;
        set
        {
            if (SetProperty(ref _selectedProduct, value))
            {
                RemoveProductCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>При сляпо броене броячите не виждат очакваното (счетоводно) количество.</summary>
    public bool IsBlindCount
    {
        get => _isBlindCount;
        set => SetProperty(ref _isBlindCount, value);
    }

    public string? Notes
    {
        get => _notes;
        set => SetProperty(ref _notes, value);
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        Warehouses.Clear();
        Warehouses.Add(new ChoiceItem<long?>(null, "(изберете)"));
        foreach (WarehouseDto warehouse in (await _warehouses.GetWarehousesAsync(includeInactive: false, cancellationToken).ConfigureAwait(true))
                     .Where(w => Access?.CanAccessWarehouse(w.Id) == true))
        {
            Warehouses.Add(new ChoiceItem<long?>(warehouse.Id, $"{warehouse.Code} – {warehouse.Name}"));
        }

        IReadOnlyList<CategoryDto> categories = await _references.GetCategoriesAsync(includeInactive: false, cancellationToken).ConfigureAwait(true);
        Categories.Clear();
        Categories.Add(new ChoiceItem<long?>(null, "(изберете)"));
        foreach (CategoryDto category in CategoryTree.Flatten(categories))
        {
            Categories.Add(new ChoiceItem<long?>(category.Id, CategoryTree.IndentedName(category, categories)));
        }

        SelectedCategory = Categories[0];
        SelectedWarehouse = Warehouses.Count == 2 ? Warehouses[1] : Warehouses[0];
    }

    [RelayCommand]
    private void AddProduct()
    {
        ProductPickerViewModel picker = _pickerFactory();
        if (Services.Windows.ShowDialog(picker) && picker.SelectedProduct is { } product && Products.All(p => p.Value != product.Id))
        {
            Products.Add(new ChoiceItem<long>(product.Id, $"{product.Code} – {product.Name}"));
        }
    }

    private bool CanRemoveProduct() => SelectedProduct is not null;

    [RelayCommand(CanExecute = nameof(CanRemoveProduct))]
    private void RemoveProduct()
    {
        if (SelectedProduct is { } product)
        {
            Products.Remove(product);
        }
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        string? error = Validate();
        if (error is not null)
        {
            Services.Dialogs.ShowWarning(error);
            return;
        }

        InventoryScopeType scopeType = SelectedScope!.Value;
        var scope = scopeType switch
        {
            InventoryScopeType.Zone => new InventoryScope(ZoneLocationId: SelectedZone!.Value),
            InventoryScopeType.Category => new InventoryScope(CategoryId: SelectedCategory!.Value),
            InventoryScopeType.Products => new InventoryScope(ProductIds: Products.Select(p => p.Value).ToList()),
            _ => new InventoryScope(),
        };
        var model = new InventoryCreateModel(
            SelectedWarehouse!.Value!.Value,
            DateOnly.FromDateTime(DocumentDate!.Value),
            scopeType,
            scope,
            IsBlindCount,
            string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim());

        if (await RunAsync(async ct => CreatedId = await _inventory.CreateAsync(model, ct).ConfigureAwait(true), "Създаване на инвентаризация").ConfigureAwait(true))
        {
            Close(true);
        }
    }

    private string? Validate()
    {
        if (SelectedWarehouse?.Value is null)
        {
            return "Изберете склад.";
        }

        if (DocumentDate is null)
        {
            return "Изберете дата.";
        }

        return SelectedScope?.Value switch
        {
            InventoryScopeType.Zone when SelectedZone?.Value is null => "Изберете зона.",
            InventoryScopeType.Category when SelectedCategory?.Value is null => "Изберете категория.",
            InventoryScopeType.Products when Products.Count == 0 => "Добавете поне един артикул.",
            null => "Изберете обхват.",
            _ => null,
        };
    }

    private async Task LoadZonesAsync(CancellationToken cancellationToken)
    {
        Zones.Clear();
        Zones.Add(new ChoiceItem<long?>(null, "(изберете)"));
        if (SelectedWarehouse?.Value is long warehouseId)
        {
            foreach (StorageLocationDto zone in (await _warehouses.GetLocationsAsync(warehouseId, includeInactive: false, cancellationToken).ConfigureAwait(true))
                         .Where(l => l.Level == LocationLevel.Zone))
            {
                Zones.Add(new ChoiceItem<long?>(zone.Id, string.IsNullOrWhiteSpace(zone.Name) ? zone.FullCode : $"{zone.FullCode} – {zone.Name}"));
            }
        }

        SelectedZone = Zones[0];
    }
}
