using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Catalog;
using Warehouse.Application.Inventory;
using Warehouse.Application.Stock;
using Warehouse.Application.Warehousing;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using Warehouse.Desktop.ViewModels.Catalog;
using Warehouse.Domain.Enums;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels.Inventory;

/// <summary>
/// Провеждане на инвентаризация: замразяване на наличността, въвеждане на преброявания (ръчно или с баркод скенер),
/// добавяне на неочаквани артикули, преглед на разликите, повторно броене, одобрение и анулиране.
/// </summary>
public sealed partial class InventoryEditorViewModel : DialogViewModelBase, ILoadable
{
    private readonly IInventoryService _inventory;
    private readonly IProductService _products;
    private readonly IWarehouseService _warehouses;
    private readonly IStockQueryService _stock;
    private readonly Func<ProductPickerViewModel> _pickerFactory;
    private long _inventoryId;
    private InventoryDto? _document;
    private InventoryLineDto? _selectedLine;
    private decimal? _countQuantity;
    private string _scanText = string.Empty;
    private string? _scanMessage;
    private ProductDetailsDto? _unexpectedProduct;
    private ChoiceItem<long?>? _unexpectedLocation;
    private ChoiceItem<long?>? _unexpectedBatch;
    private ChoiceItem<long?>? _unexpectedSerial;
    private string _lineFilter = string.Empty;
    private bool _onlyDifferences;

    public InventoryEditorViewModel(
        ViewModelServices services,
        IInventoryService inventory,
        IProductService products,
        IWarehouseService warehouses,
        IStockQueryService stock,
        Func<ProductPickerViewModel> pickerFactory)
        : base(services)
    {
        _inventory = inventory;
        _products = products;
        _warehouses = warehouses;
        _stock = stock;
        _pickerFactory = pickerFactory;
    }

    public override string Title => _document is null ? "Инвентаризация" : $"Инвентаризация {_document.Number ?? "(без номер)"}";

    public override double PreferredWidth => 1100;

    public override double PreferredHeight => 720;

    public bool WasChanged { get; private set; }

    public InventoryStage Stage => _document?.Stage ?? InventoryStage.Preparation;

    public string StageText => DisplayNames.Of(Stage);

    public string ScopeText => _document is null ? string.Empty : DisplayNames.Of(_document.ScopeType);

    public string? SnapshotText => _document?.SnapshotAtUtc is DateTime snapshot
        ? $"Наличността е замразена на {snapshot.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture)}"
        : "Наличността още не е замразена.";

    public bool IsBlindCount => _document?.IsBlindCount == true;

    /// <summary>Счетоводното количество се показва, освен при сляпо броене за потребител без право на одобрение.</summary>
    public bool ShowBookQuantity => _document is not null && (!_document.IsBlindCount || CanApprove);

    public bool ShowValues => Can(Code(Resources.Reports, Operations.ViewCost)) && ShowBookQuantity;

    public bool IsCounting => Stage == InventoryStage.Counting && Can(Code(Resources.Inventory, Operations.Count));

    public bool CanApprove => Can(Code(Resources.Inventory, Operations.Approve));

    public bool CanFreeze => Stage == InventoryStage.Preparation && Can(Code(Resources.Inventory, Operations.Edit));

    public bool CanFinishCounting => IsCounting;

    public bool CanRequestRecount => Stage == InventoryStage.Review && CanApprove;

    public bool CanApproveInventory => Stage == InventoryStage.Review && CanApprove;

    public bool CanCancelInventory => Stage is InventoryStage.Preparation or InventoryStage.Counting or InventoryStage.Review && CanApprove;

    public ObservableCollection<InventoryLineDto> Lines { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> Locations { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> UnexpectedBatches { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> UnexpectedSerials { get; } = new();

    public string Progress
    {
        get
        {
            if (_document is null)
            {
                return string.Empty;
            }

            int counted = _document.Lines.Count(l => l.CountedQuantity is not null);
            string text = $"Преброени {counted} от {_document.Lines.Count} реда";
            if (ShowBookQuantity && Stage is InventoryStage.Review or InventoryStage.Approved or InventoryStage.Closed)
            {
                int differences = _document.Lines.Count(l => l.Difference is decimal d && d != 0);
                text += $"; разлики: {differences}";
            }

            return text;
        }
    }

    public string LineFilter
    {
        get => _lineFilter;
        set
        {
            if (SetProperty(ref _lineFilter, value))
            {
                ApplyFilter();
            }
        }
    }

    public bool OnlyDifferences
    {
        get => _onlyDifferences;
        set
        {
            if (SetProperty(ref _onlyDifferences, value))
            {
                ApplyFilter();
            }
        }
    }

    public InventoryLineDto? SelectedLine
    {
        get => _selectedLine;
        set
        {
            if (SetProperty(ref _selectedLine, value))
            {
                CountQuantity = value?.RecountQuantity ?? value?.CountedQuantity;
                RecordCountCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public decimal? CountQuantity
    {
        get => _countQuantity;
        set
        {
            if (SetProperty(ref _countQuantity, value))
            {
                Require(value is < 0, nameof(CountQuantity), "Количеството не може да е отрицателно.");
                RecordCountCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string ScanText
    {
        get => _scanText;
        set => SetProperty(ref _scanText, value);
    }

    public string? ScanMessage
    {
        get => _scanMessage;
        private set => SetProperty(ref _scanMessage, value);
    }

    public string UnexpectedProductText => _unexpectedProduct is null ? "(няма избран артикул)" : $"{_unexpectedProduct.Data.Code} – {_unexpectedProduct.Data.Name}";

    public bool UnexpectedTracksBatches => _unexpectedProduct?.Data.TracksBatches == true;

    public bool UnexpectedTracksSerials => _unexpectedProduct?.Data.TracksSerialNumbers == true;

    public ChoiceItem<long?>? UnexpectedLocation
    {
        get => _unexpectedLocation;
        set => SetProperty(ref _unexpectedLocation, value);
    }

    public ChoiceItem<long?>? UnexpectedBatch
    {
        get => _unexpectedBatch;
        set => SetProperty(ref _unexpectedBatch, value);
    }

    public ChoiceItem<long?>? UnexpectedSerial
    {
        get => _unexpectedSerial;
        set => SetProperty(ref _unexpectedSerial, value);
    }

    public void Open(long inventoryId) => _inventoryId = inventoryId;

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        await ReloadAsync(cancellationToken).ConfigureAwait(true);
        WasChanged = false;
        Locations.Clear();
        Locations.Add(new ChoiceItem<long?>(null, "(без място)"));
        foreach (StorageLocationDto location in await _warehouses.GetLocationsAsync(_document!.WarehouseId, includeInactive: false, cancellationToken).ConfigureAwait(true))
        {
            Locations.Add(new ChoiceItem<long?>(location.Id, location.FullCode));
        }

        UnexpectedLocation = Locations[0];
    }

    [RelayCommand]
    private async Task FreezeAsync()
    {
        if (CanFreeze && Services.Dialogs.Confirm(
                "Да замразя ли наличността? Ще бъде направена снимка на текущите количества и броенето започва. Движенията по включените артикули се блокират до одобрение или анулиране.",
                "Замразяване"))
        {
            await RunAsync(async ct =>
            {
                await _inventory.FreezeAsync(_inventoryId, _document!.Version, ct).ConfigureAwait(true);
                await ReloadAsync(ct).ConfigureAwait(true);
            }, "Замразяване").ConfigureAwait(true);
        }
    }

    private bool CanRecordCount() => IsCounting && SelectedLine is not null && CountQuantity is >= 0;

    [RelayCommand(CanExecute = nameof(CanRecordCount))]
    private async Task RecordCountAsync()
    {
        if (SelectedLine is not { } line || CountQuantity is not decimal quantity)
        {
            return;
        }

        int index = Lines.IndexOf(line);
        if (await RunAsync(async ct =>
            {
                await _inventory.RecordCountAsync(_inventoryId, line.Id, quantity, ct).ConfigureAwait(true);
                await ReloadAsync(ct).ConfigureAwait(true);
            }, "Записване на преброяване").ConfigureAwait(true))
        {
            // Преминаване към следващия ред за бързо въвеждане с клавиатура.
            SelectedLine = index + 1 < Lines.Count ? Lines[index + 1] : Lines.FirstOrDefault(l => l.Id == line.Id);
        }
    }

    /// <summary>Сканиране при броене: увеличава с 1 преброеното количество на реда на артикула.</summary>
    [RelayCommand]
    private async Task ScanAsync()
    {
        string code = ScanText.Trim();
        ScanText = string.Empty;
        if (code.Length == 0 || !IsCounting)
        {
            return;
        }

        await RunAsync(ct => ScanCoreAsync(code, ct), "Сканиране").ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task PickUnexpectedProductAsync()
    {
        ProductPickerViewModel picker = _pickerFactory();
        if (Services.Windows.ShowDialog(picker) && picker.SelectedProduct is { } product)
        {
            await RunAsync(ct => SelectUnexpectedProductAsync(product.Id, ct), "Избор на артикул").ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task AddUnexpectedAsync()
    {
        if (!IsCounting || _unexpectedProduct is null)
        {
            Services.Dialogs.ShowWarning("Изберете артикул, който е намерен, но липсва в списъка.");
            return;
        }

        if (UnexpectedTracksSerials && UnexpectedSerial?.Value is null)
        {
            Services.Dialogs.ShowWarning("Изберете сериен номер.");
            return;
        }

        long productId = _unexpectedProduct.Id;
        long lineId = 0;
        if (await RunAsync(async ct =>
            {
                lineId = await _inventory.AddUnexpectedItemAsync(_inventoryId, productId, UnexpectedLocation?.Value, UnexpectedBatch?.Value, UnexpectedSerial?.Value, ct)
                    .ConfigureAwait(true);
                await ReloadAsync(ct).ConfigureAwait(true);
            }, "Добавяне на артикул").ConfigureAwait(true))
        {
            SelectedLine = Lines.FirstOrDefault(l => l.Id == lineId);
            _unexpectedProduct = null;
            UnexpectedBatches.Clear();
            UnexpectedSerials.Clear();
            RaiseUnexpectedChanged();
        }
    }

    [RelayCommand]
    private async Task FinishCountingAsync()
    {
        if (CanFinishCounting && Services.Dialogs.Confirm("Да приключа ли броенето? Инвентаризацията преминава към преглед на разликите.", "Край на броенето"))
        {
            await RunAsync(async ct =>
            {
                await _inventory.FinishCountingAsync(_inventoryId, _document!.Version, ct).ConfigureAwait(true);
                await ReloadAsync(ct).ConfigureAwait(true);
            }, "Край на броенето").ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task RequestRecountAsync()
    {
        if (CanRequestRecount && Services.Dialogs.Confirm("Да върна ли инвентаризацията за повторно броене?", "Повторно броене"))
        {
            await RunAsync(async ct =>
            {
                await _inventory.RequestRecountAsync(_inventoryId, _document!.Version, ct).ConfigureAwait(true);
                await ReloadAsync(ct).ConfigureAwait(true);
            }, "Повторно броене").ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task ApproveAsync()
    {
        if (!CanApproveInventory || !Services.Dialogs.Confirm(
                "Да одобря ли инвентаризацията? Ще бъдат създадени и приключени коригиращи документи за всички разлики. Действието е необратимо.",
                "Одобряване"))
        {
            return;
        }

        InventoryApprovalResult? result = null;
        if (await RunAsync(async ct =>
            {
                result = await _inventory.ApproveAsync(_inventoryId, _document!.Version, ct).ConfigureAwait(true);
                await ReloadAsync(ct).ConfigureAwait(true);
            }, "Одобряване").ConfigureAwait(true) && result is not null)
        {
            string documents = result.CorrectionNumbers.Count == 0 ? "няма разлики, не са създадени корекции" : "корекции: " + string.Join(", ", result.CorrectionNumbers);
            string values = ShowValues
                ? string.Format(CultureInfo.CurrentCulture, "\nСтойност на липсите: {0:N2}\nСтойност на излишъците: {1:N2}", result.ShortageValue, result.SurplusValue)
                : string.Empty;
            Services.Dialogs.ShowInformation($"Инвентаризацията е одобрена ({documents}).{values}");
        }
    }

    [RelayCommand]
    private async Task CancelInventoryAsync()
    {
        if (!CanCancelInventory)
        {
            return;
        }

        string? reason = Services.AskText("Анулиране на инвентаризация", "Въведете причина за анулирането:");
        if (reason is not null)
        {
            await RunAsync(async ct =>
            {
                await _inventory.CancelAsync(_inventoryId, _document!.Version, reason, ct).ConfigureAwait(true);
                await ReloadAsync(ct).ConfigureAwait(true);
            }, "Анулиране").ConfigureAwait(true);
        }
    }

    private async Task ScanCoreAsync(string code, CancellationToken cancellationToken)
    {
        BarcodeLookupDto? found = await _products.FindByBarcodeAsync(code, cancellationToken).ConfigureAwait(true);
        if (found is null)
        {
            ScanMessage = $"Няма артикул с баркод {code}.";
            Services.Dialogs.ShowWarning(ScanMessage);
            return;
        }

        List<InventoryLineDto> candidates = _document!.Lines.Where(l => l.ProductId == found.ProductId).ToList();
        InventoryLineDto? line = SelectedLine is { } selected && selected.ProductId == found.ProductId && candidates.Count > 1
            ? selected
            : candidates.Count == 1 ? candidates[0] : null;
        if (line is null)
        {
            ScanMessage = candidates.Count == 0
                ? $"{found.Code} – {found.Name} не е в списъка. Добавете го като неочакван артикул."
                : $"{found.Code} – {found.Name} е на няколко места/партиди. Изберете реда и сканирайте отново.";
            if (candidates.Count == 0)
            {
                await SelectUnexpectedProductAsync(found.ProductId, cancellationToken).ConfigureAwait(true);
            }

            return;
        }

        decimal factor = found.Factor;
        decimal current = line.RecountQuantity ?? line.CountedQuantity ?? 0m;
        decimal quantity = current + factor;
        await _inventory.RecordCountAsync(_inventoryId, line.Id, quantity, cancellationToken).ConfigureAwait(true);
        await ReloadAsync(cancellationToken).ConfigureAwait(true);
        SelectedLine = Lines.FirstOrDefault(l => l.Id == line.Id);
        ScanMessage = string.Format(CultureInfo.CurrentCulture, "{0} – {1}: преброени {2:0.####}", found.Code, found.Name, quantity);
    }

    private async Task SelectUnexpectedProductAsync(long productId, CancellationToken cancellationToken)
    {
        _unexpectedProduct = await _products.GetAsync(productId, cancellationToken).ConfigureAwait(true);
        UnexpectedBatches.Clear();
        UnexpectedSerials.Clear();
        UnexpectedBatches.Add(new ChoiceItem<long?>(null, "(без партида)"));
        UnexpectedSerials.Add(new ChoiceItem<long?>(null, "(изберете)"));
        if (_unexpectedProduct.Data.TracksBatches)
        {
            foreach (BatchDto batch in await _stock.GetBatchesAsync(productId, cancellationToken).ConfigureAwait(true))
            {
                UnexpectedBatches.Add(new ChoiceItem<long?>(batch.Id, batch.BatchNumber));
            }
        }

        if (_unexpectedProduct.Data.TracksSerialNumbers)
        {
            foreach (SerialNumberDto serial in await _stock.GetSerialNumbersAsync(productId, inStockOnly: false, cancellationToken).ConfigureAwait(true))
            {
                UnexpectedSerials.Add(new ChoiceItem<long?>(serial.Id, serial.Serial));
            }
        }

        UnexpectedBatch = UnexpectedBatches[0];
        UnexpectedSerial = UnexpectedSerials[0];
        RaiseUnexpectedChanged();
    }

    private async Task ReloadAsync(CancellationToken cancellationToken)
    {
        _document = await _inventory.GetAsync(_inventoryId, cancellationToken).ConfigureAwait(true);
        WasChanged = true;
        ApplyFilter();
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Stage));
        OnPropertyChanged(nameof(StageText));
        OnPropertyChanged(nameof(ScopeText));
        OnPropertyChanged(nameof(SnapshotText));
        OnPropertyChanged(nameof(IsBlindCount));
        OnPropertyChanged(nameof(ShowBookQuantity));
        OnPropertyChanged(nameof(ShowValues));
        OnPropertyChanged(nameof(IsCounting));
        OnPropertyChanged(nameof(CanApprove));
        OnPropertyChanged(nameof(CanFreeze));
        OnPropertyChanged(nameof(CanFinishCounting));
        OnPropertyChanged(nameof(CanRequestRecount));
        OnPropertyChanged(nameof(CanApproveInventory));
        OnPropertyChanged(nameof(CanCancelInventory));
        OnPropertyChanged(nameof(Progress));
        RecordCountCommand.NotifyCanExecuteChanged();
    }

    private void ApplyFilter()
    {
        if (_document is null)
        {
            return;
        }

        long? selectedId = SelectedLine?.Id;
        string filter = LineFilter.Trim();
        IEnumerable<InventoryLineDto> lines = _document.Lines;
        if (filter.Length > 0)
        {
            lines = lines.Where(l => l.ProductCode.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                || l.ProductName.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                || (l.LocationCode?.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ?? false)
                || (l.BatchNumber?.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ?? false)
                || (l.Serial?.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ?? false));
        }

        if (OnlyDifferences)
        {
            lines = lines.Where(l => l.CountedQuantity is null || (l.Difference is decimal d && d != 0));
        }

        Lines.Clear();
        foreach (InventoryLineDto line in lines)
        {
            Lines.Add(line);
        }

        SelectedLine = Lines.FirstOrDefault(l => l.Id == selectedId);
    }

    private void RaiseUnexpectedChanged()
    {
        OnPropertyChanged(nameof(UnexpectedProductText));
        OnPropertyChanged(nameof(UnexpectedTracksBatches));
        OnPropertyChanged(nameof(UnexpectedTracksSerials));
    }
}
