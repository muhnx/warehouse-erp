using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Warehousing;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using Warehouse.Domain.Enums;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels.Warehousing;

/// <summary>Складове и йерархия от складови места (зона → ред → стелаж → ниво → клетка).</summary>
public sealed partial class WarehouseListViewModel : WorkspaceViewModel, ILoadable
{
    private readonly IWarehouseService _warehouses;
    private readonly Func<WarehouseEditorViewModel> _editorFactory;
    private readonly Func<LocationEditorViewModel> _locationFactory;
    private WarehouseDto? _selectedWarehouse;
    private LocationNode? _selectedLocation;
    private bool _includeInactive;

    public WarehouseListViewModel(
        ViewModelServices services,
        IWarehouseService warehouses,
        Func<WarehouseEditorViewModel> editorFactory,
        Func<LocationEditorViewModel> locationFactory)
        : base(services)
    {
        _warehouses = warehouses;
        _editorFactory = editorFactory;
        _locationFactory = locationFactory;
    }

    public override string Title => "Складове";

    public ObservableCollection<WarehouseDto> Warehouses { get; } = new();

    public ObservableCollection<LocationNode> Locations { get; } = new();

    public bool CanEdit => Can(Code(Resources.Warehouses, Operations.Edit));

    public bool IncludeInactive
    {
        get => _includeInactive;
        set
        {
            if (SetProperty(ref _includeInactive, value))
            {
                RefreshCommand.Execute(null);
            }
        }
    }

    public WarehouseDto? SelectedWarehouse
    {
        get => _selectedWarehouse;
        set
        {
            if (SetProperty(ref _selectedWarehouse, value))
            {
                EditWarehouseCommand.NotifyCanExecuteChanged();
                ToggleWarehouseCommand.NotifyCanExecuteChanged();
                DeleteWarehouseCommand.NotifyCanExecuteChanged();
                AddLocationCommand.NotifyCanExecuteChanged();
                _ = RunAsync(LoadLocationsAsync, "Складови места");
            }
        }
    }

    public LocationNode? SelectedLocation
    {
        get => _selectedLocation;
        private set
        {
            if (SetProperty(ref _selectedLocation, value))
            {
                RenameLocationCommand.NotifyCanExecuteChanged();
                ToggleLocationCommand.NotifyCanExecuteChanged();
                DeleteLocationCommand.NotifyCanExecuteChanged();
                OnPropertyChanged(nameof(AddLocationText));
            }
        }
    }

    public string AddLocationText => SelectedLocation is null ? "Добави _зона" : "Добави _подниво";

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        OnPropertyChanged(nameof(CanEdit));
        NewWarehouseCommand.NotifyCanExecuteChanged();
        await LoadWarehousesAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RefreshAsync() => await RunAsync(LoadWarehousesAsync, Title).ConfigureAwait(true);

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task NewWarehouseAsync()
    {
        WarehouseEditorViewModel editor = _editorFactory();
        if (Services.Windows.ShowDialog(editor))
        {
            await RunAsync(LoadWarehousesAsync, Title).ConfigureAwait(true);
        }
    }

    private bool CanEditWarehouse() => SelectedWarehouse is not null && CanEdit;

    [RelayCommand(CanExecute = nameof(CanEditWarehouse))]
    private async Task EditWarehouseAsync()
    {
        if (SelectedWarehouse is null)
        {
            return;
        }

        WarehouseEditorViewModel editor = _editorFactory();
        editor.Edit(SelectedWarehouse);
        if (Services.Windows.ShowDialog(editor))
        {
            await RunAsync(LoadWarehousesAsync, Title).ConfigureAwait(true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanEditWarehouse))]
    private async Task ToggleWarehouseAsync()
    {
        if (SelectedWarehouse is not { } warehouse)
        {
            return;
        }

        string question = warehouse.IsActive
            ? $"Да деактивирам ли склад „{warehouse.Name}“? В неактивен склад не се създават нови документи."
            : $"Да активирам ли отново склад „{warehouse.Name}“?";
        if (Services.Dialogs.Confirm(question)
            && await RunAsync(ct => _warehouses.SetWarehouseActiveAsync(warehouse.Id, warehouse.Version, !warehouse.IsActive, ct), "Промяна на активност").ConfigureAwait(true))
        {
            await RunAsync(LoadWarehousesAsync, Title).ConfigureAwait(true);
        }
    }

    /// <summary>Изтрива избрания склад с местата му, ако в него никога не е имало документи и движения.</summary>
    [RelayCommand(CanExecute = nameof(CanEditWarehouse))]
    private async Task DeleteWarehouseAsync()
    {
        if (SelectedWarehouse is not { } warehouse
            || !Services.Dialogs.Confirm($"Да изтрия ли окончателно склад {warehouse.Code} „{warehouse.Name}“ заедно с неговите складови места?\n\nИзтриването е възможно само за склад без документи и движения.", "Изтриване на склад"))
        {
            return;
        }

        if (await RunAsync(ct => _warehouses.DeleteWarehouseAsync(warehouse.Id, warehouse.Version, ct), "Изтриване на склад").ConfigureAwait(true))
        {
            SelectedWarehouse = null;
            await RunAsync(LoadWarehousesAsync, Title).ConfigureAwait(true);
        }
    }

    private bool CanAddLocation() => SelectedWarehouse is not null && CanEdit && (SelectedLocation is null || SelectedLocation.Level < LocationLevel.Bin);

    [RelayCommand(CanExecute = nameof(CanAddLocation))]
    private async Task AddLocationAsync()
    {
        if (SelectedWarehouse is null)
        {
            return;
        }

        LocationEditorViewModel editor = _locationFactory();
        editor.Create(SelectedWarehouse.Id, SelectedLocation?.Id, SelectedLocation?.FullCode, SelectedLocation is null ? LocationLevel.Zone : SelectedLocation.Level + 1);
        if (Services.Windows.ShowDialog(editor))
        {
            await RunAsync(LoadLocationsAsync, "Складови места").ConfigureAwait(true);
        }
    }

    private bool HasLocation() => SelectedLocation is not null && CanEdit;

    [RelayCommand(CanExecute = nameof(HasLocation))]
    private async Task RenameLocationAsync()
    {
        if (SelectedLocation is null)
        {
            return;
        }

        LocationEditorViewModel editor = _locationFactory();
        editor.Rename(SelectedLocation.Dto);
        if (Services.Windows.ShowDialog(editor))
        {
            await RunAsync(LoadLocationsAsync, "Складови места").ConfigureAwait(true);
        }
    }

    [RelayCommand(CanExecute = nameof(HasLocation))]
    private async Task ToggleLocationAsync()
    {
        if (SelectedLocation is not { } node)
        {
            return;
        }

        string question = node.IsActive
            ? $"Да деактивирам ли място {node.FullCode}? Мястото трябва да е празно."
            : $"Да активирам ли отново място {node.FullCode}?";
        if (Services.Dialogs.Confirm(question)
            && await RunAsync(ct => _warehouses.SetLocationActiveAsync(node.Id, node.Dto.Version, !node.IsActive, ct), "Промяна на активност").ConfigureAwait(true))
        {
            await RunAsync(LoadLocationsAsync, "Складови места").ConfigureAwait(true);
        }
    }

    /// <summary>Изтрива избраното място, ако няма подчинени места и складова история.</summary>
    [RelayCommand(CanExecute = nameof(HasLocation))]
    private async Task DeleteLocationAsync()
    {
        if (SelectedLocation is not { } node
            || !Services.Dialogs.Confirm($"Да изтрия ли окончателно място {node.FullCode}?", "Изтриване на складово място"))
        {
            return;
        }

        if (await RunAsync(ct => _warehouses.DeleteLocationAsync(node.Id, node.Dto.Version, ct), "Изтриване на складово място").ConfigureAwait(true))
        {
            await RunAsync(LoadLocationsAsync, "Складови места").ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private void ClearLocationSelection()
    {
        if (SelectedLocation is not null)
        {
            SelectedLocation.IsSelected = false;
        }

        SelectedLocation = null;
        AddLocationCommand.NotifyCanExecuteChanged();
    }

    private async Task LoadWarehousesAsync(CancellationToken cancellationToken)
    {
        long? selectedId = SelectedWarehouse?.Id;
        IReadOnlyList<WarehouseDto> warehouses = await _warehouses.GetWarehousesAsync(IncludeInactive, cancellationToken).ConfigureAwait(true);
        Warehouses.Clear();
        foreach (WarehouseDto warehouse in warehouses)
        {
            Warehouses.Add(warehouse);
        }

        SelectedWarehouse = Warehouses.FirstOrDefault(w => w.Id == selectedId) ?? Warehouses.FirstOrDefault();
    }

    private async Task LoadLocationsAsync(CancellationToken cancellationToken)
    {
        long? selectedId = SelectedLocation?.Id;
        SelectedLocation = null;
        Locations.Clear();
        if (SelectedWarehouse is null)
        {
            return;
        }

        IReadOnlyList<StorageLocationDto> locations = await _warehouses.GetLocationsAsync(SelectedWarehouse.Id, includeInactive: true, cancellationToken)
            .ConfigureAwait(true);
        var nodes = locations.ToDictionary(l => l.Id, l => new LocationNode(l, OnNodeSelected));
        foreach (LocationNode node in nodes.Values.OrderBy(n => n.FullCode, StringComparer.Ordinal))
        {
            if (node.Dto.ParentId is long parentId && nodes.TryGetValue(parentId, out LocationNode? parent))
            {
                parent.Children.Add(node);
            }
            else
            {
                Locations.Add(node);
            }
        }

        if (selectedId is long id && nodes.TryGetValue(id, out LocationNode? previous))
        {
            previous.IsSelected = true;
        }

        AddLocationCommand.NotifyCanExecuteChanged();
    }

    private void OnNodeSelected(LocationNode node)
    {
        SelectedLocation = node.IsSelected ? node : SelectedLocation == node ? null : SelectedLocation;
        AddLocationCommand.NotifyCanExecuteChanged();
    }
}

/// <summary>Възел в дървото на складовите места.</summary>
public sealed class LocationNode : ObservableObject
{
    private readonly Action<LocationNode> _selectionChanged;
    private bool _isSelected;

    public LocationNode(StorageLocationDto dto, Action<LocationNode> selectionChanged)
    {
        Dto = dto;
        _selectionChanged = selectionChanged;
    }

    public StorageLocationDto Dto { get; }

    public long Id => Dto.Id;

    public string FullCode => Dto.FullCode;

    public LocationLevel Level => Dto.Level;

    public bool IsActive => Dto.IsActive;

    public string DisplayText => $"{Dto.Code}{(string.IsNullOrWhiteSpace(Dto.Name) ? string.Empty : " – " + Dto.Name)} ({DisplayNames.Of(Dto.Level)}){(Dto.IsActive ? string.Empty : " · неактивно")}";

    public ObservableCollection<LocationNode> Children { get; } = new();

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                _selectionChanged(this);
            }
        }
    }
}
