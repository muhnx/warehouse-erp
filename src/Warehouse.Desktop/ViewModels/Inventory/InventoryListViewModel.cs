using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Inventory;
using Warehouse.Application.Warehousing;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels.Inventory;

/// <summary>Списък на инвентаризациите с филтър по склад и възможност за показване на приключените.</summary>
public sealed partial class InventoryListViewModel : WorkspaceViewModel, ILoadable
{
    private readonly IInventoryService _inventory;
    private readonly IWarehouseService _warehouses;
    private readonly Func<InventoryCreateViewModel> _createFactory;
    private readonly Func<InventoryEditorViewModel> _editorFactory;
    private ChoiceItem<long?>? _selectedWarehouse;
    private bool _includeFinished;
    private InventoryListItemDto? _selectedItem;
    private bool _loaded;

    public InventoryListViewModel(
        ViewModelServices services,
        IInventoryService inventory,
        IWarehouseService warehouses,
        Func<InventoryCreateViewModel> createFactory,
        Func<InventoryEditorViewModel> editorFactory)
        : base(services)
    {
        _inventory = inventory;
        _warehouses = warehouses;
        _createFactory = createFactory;
        _editorFactory = editorFactory;
    }

    public override string Title => "Инвентаризации";

    public ObservableCollection<InventoryListItemDto> Items { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> Warehouses { get; } = new();

    public bool CanCreate => Can(Code(Resources.Inventory, Operations.Edit));

    public ChoiceItem<long?>? SelectedWarehouse
    {
        get => _selectedWarehouse;
        set
        {
            if (SetProperty(ref _selectedWarehouse, value) && _loaded)
            {
                RefreshCommand.Execute(null);
            }
        }
    }

    public bool IncludeFinished
    {
        get => _includeFinished;
        set
        {
            if (SetProperty(ref _includeFinished, value) && _loaded)
            {
                RefreshCommand.Execute(null);
            }
        }
    }

    public InventoryListItemDto? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (SetProperty(ref _selectedItem, value))
            {
                OpenCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string Summary => $"{Items.Count} инвентаризации";

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        OnPropertyChanged(nameof(CanCreate));
        NewCommand.NotifyCanExecuteChanged();

        Warehouses.Clear();
        Warehouses.Add(new ChoiceItem<long?>(null, "Всички складове"));
        foreach (WarehouseDto warehouse in (await _warehouses.GetWarehousesAsync(includeInactive: false, cancellationToken).ConfigureAwait(true))
                     .Where(w => Access?.CanAccessWarehouse(w.Id) == true))
        {
            Warehouses.Add(new ChoiceItem<long?>(warehouse.Id, $"{warehouse.Code} – {warehouse.Name}"));
        }

        _selectedWarehouse = Warehouses[0];
        OnPropertyChanged(nameof(SelectedWarehouse));
        await LoadItemsAsync(cancellationToken).ConfigureAwait(true);
        _loaded = true;
    }

    [RelayCommand]
    private async Task RefreshAsync() => await RunAsync(LoadItemsAsync, Title).ConfigureAwait(true);

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private async Task NewAsync()
    {
        InventoryCreateViewModel create = _createFactory();
        if (!Services.Windows.ShowDialog(create) || create.CreatedId is not long id)
        {
            return;
        }

        await RunAsync(LoadItemsAsync, Title).ConfigureAwait(true);
        await OpenEditorAsync(id).ConfigureAwait(true);
    }

    private bool HasSelection() => SelectedItem is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task OpenAsync()
    {
        if (SelectedItem is { } item)
        {
            await OpenEditorAsync(item.Id).ConfigureAwait(true);
        }
    }

    private async Task OpenEditorAsync(long inventoryId)
    {
        InventoryEditorViewModel editor = _editorFactory();
        editor.Open(inventoryId);
        Services.Windows.ShowDialog(editor);
        if (editor.WasChanged)
        {
            await RunAsync(LoadItemsAsync, Title).ConfigureAwait(true);
        }
    }

    private async Task LoadItemsAsync(CancellationToken cancellationToken)
    {
        long? selectedId = SelectedItem?.Id;
        var items = await _inventory.SearchAsync(SelectedWarehouse?.Value, IncludeFinished, cancellationToken).ConfigureAwait(true);
        Items.Clear();
        foreach (InventoryListItemDto item in items)
        {
            Items.Add(item);
        }

        SelectedItem = Items.FirstOrDefault(i => i.Id == selectedId);
        OnPropertyChanged(nameof(Summary));
    }
}
