using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Catalog;
using Warehouse.Application.Common;
using Warehouse.Application.Documents;
using Warehouse.Application.Partners;
using Warehouse.Application.Posting;
using Warehouse.Application.Stock;
using Warehouse.Application.Warehousing;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using Warehouse.Desktop.ViewModels.Catalog;
using Warehouse.Desktop.ViewModels.Labels;
using Warehouse.Domain.Documents;
using Warehouse.Domain.Enums;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels.Documents;

/// <summary>
/// Складов документ: заглавна част, редове (ръчно, чрез избор на артикул или чрез баркод скенер) и действия
/// по жизнения цикъл – потвърждаване, приключване, връщане за корекция, анулиране, сторниране и изтриване на чернова.
/// Наличността се променя само от приключването в Application слоя.
/// </summary>
public sealed partial class DocumentEditorViewModel : DialogViewModelBase, ILoadable
{
    private static readonly HashSet<DocumentType> ReceiptTypes = new()
    {
        DocumentType.WarehouseReceipt, DocumentType.SupplierDelivery, DocumentType.CustomerReturn, DocumentType.InternalReceipt,
    };

    private readonly IDocumentService _documents;
    private readonly IStockPostingService _posting;
    private readonly IProductService _products;
    private readonly IPartnerService _partners;
    private readonly IWarehouseService _warehouses;
    private readonly IStockQueryService _stock;
    private readonly ICurrentUserContext _currentUser;
    private readonly Func<ProductPickerViewModel> _pickerFactory;
    private readonly Func<LabelPrintViewModel> _labelFactory;

    private long? _documentId;
    private long _version;
    private DocumentType _type;
    private DocumentStatus _status = DocumentStatus.Draft;
    private string? _number;
    private long _authorUserId;
    private DateTime? _documentDate;
    private ChoiceItem<long?>? _selectedSourceWarehouse;
    private ChoiceItem<long?>? _selectedTargetWarehouse;
    private ChoiceItem<long?>? _selectedPartner;
    private string? _externalNumber;
    private string? _referenceNumber;
    private long? _referenceDocumentId;
    private string? _notes;
    private decimal? _totalNetAmount;
    private string? _statusDetails;
    private DocumentLineDto? _selectedLine;
    private decimal _editQuantity;
    private string _scanText = string.Empty;
    private string? _scanMessage;
    private ProductDetailsDto? _lineProduct;
    private ChoiceItem<long>? _lineUnit;
    private decimal _lineQuantity = 1m;
    private decimal? _linePrice;
    private decimal _lineDiscount;
    private string? _lineBatchNumber;
    private DateTime? _lineExpiry;
    private ChoiceItem<long?>? _lineBatch;
    private string? _lineSerial;
    private ChoiceItem<long?>? _lineSerialChoice;
    private ChoiceItem<long?>? _lineSourceLocation;
    private ChoiceItem<long?>? _lineTargetLocation;
    private ChoiceItem<StockStatus>? _lineStockStatus;
    private ChoiceItem<StockStatus?>? _lineTargetStatus;
    private ChoiceItem<MovementDirection>? _lineDirection;
    private string? _lineNote;
    private string? _stockHint;

    public DocumentEditorViewModel(
        ViewModelServices services,
        IDocumentService documents,
        IStockPostingService posting,
        IProductService products,
        IPartnerService partners,
        IWarehouseService warehouses,
        IStockQueryService stock,
        ICurrentUserContext currentUser,
        Func<ProductPickerViewModel> pickerFactory,
        Func<LabelPrintViewModel> labelFactory)
        : base(services)
    {
        _labelFactory = labelFactory;
        _documents = documents;
        _posting = posting;
        _products = products;
        _partners = partners;
        _warehouses = warehouses;
        _stock = stock;
        _currentUser = currentUser;
        _pickerFactory = pickerFactory;

        StockStatuses = Enum.GetValues<StockStatus>()
            .Where(s => s != StockStatus.Reserved && s != StockStatus.Scrapped)
            .Select(s => new ChoiceItem<StockStatus>(s, DisplayNames.Of(s)))
            .ToList();
        TargetStatuses = new List<ChoiceItem<StockStatus?>> { new(null, "(без промяна)") }
            .Concat(StockStatuses.Select(s => new ChoiceItem<StockStatus?>(s.Value, s.Name)))
            .ToList();
        Directions = new List<ChoiceItem<MovementDirection>>
        {
            new(MovementDirection.In, "Увеличение (излишък)"),
            new(MovementDirection.Out, "Намаление (липса)"),
        };
        _lineStockStatus = StockStatuses[0];
        _lineTargetStatus = TargetStatuses[0];
        _lineDirection = Directions[0];
    }

    public override string Title => _documentId is null ? $"Нов документ: {TypeName}" : $"{TypeName} {Number ?? "(чернова)"}";

    public override double PreferredWidth => 1180;

    public override double PreferredHeight => 740;

    /// <summary>Документът е създаден или променен – списъкът трябва да се презареди.</summary>
    public bool WasChanged { get; private set; }

    public DocumentType Type => _type;

    public string TypeName => DisplayNames.Of(_type);

    public DocumentTypeRule Rule => DocumentTypeRules.For(_type);

    public bool IsNew => _documentId is null;

    public bool IsDraft => IsNew || _status == DocumentStatus.Draft;

    public bool IsHeaderEditable => IsDraft && CanEdit;

    public bool AreLinesEditable => !IsNew && IsDraft && CanEdit;

    public DocumentStatus Status
    {
        get => _status;
        private set
        {
            if (SetProperty(ref _status, value))
            {
                RaiseStateChanged();
            }
        }
    }

    public string? Number
    {
        get => _number;
        private set
        {
            if (SetProperty(ref _number, value))
            {
                OnPropertyChanged(nameof(Title));
            }
        }
    }

    public string? StatusDetails
    {
        get => _statusDetails;
        private set => SetProperty(ref _statusDetails, value);
    }

    public bool ShowSourceWarehouse => Rule.RequiresSourceWarehouse;

    public bool ShowTargetWarehouse => Rule.RequiresTargetWarehouse;

    public string SourceWarehouseLabel => Rule.RequiresTargetWarehouse ? "Склад _източник:" : "_Склад:";

    public bool ShowPartner => Rule.Partner != PartnerRequirement.None || _type == DocumentType.Reservation;

    public string PartnerLabel => Rule.Partner == PartnerRequirement.Supplier ? "_Доставчик:" : "_Клиент:";

    public bool ShowReference => _type is DocumentType.CustomerReturn or DocumentType.ReservationRelease or DocumentType.Reversal;

    public string ReferenceLabel => _type switch
    {
        DocumentType.CustomerReturn => "По продажба №:",
        DocumentType.ReservationRelease => "Резервация № *:",
        _ => "Сторнира документ:",
    };

    public string NotesLabel => Rule.RequiresNotes ? "_Причина *:" : "_Бележки:";

    /// <summary>Редовете въвеждат нова стока: въвежда се партида, срок и сериен номер като текст.</summary>
    public bool EntersNewStock => ReceiptTypes.Contains(_type) || (_type == DocumentType.StockCorrection && LineDirection?.Value == MovementDirection.In);

    public bool TakesExistingStock => !EntersNewStock && _type != DocumentType.ReservationRelease;

    public bool ShowLinePrice => ReceiptTypes.Contains(_type) || _type is DocumentType.Sale or DocumentType.SupplierReturn
        || (_type == DocumentType.StockCorrection && LineDirection?.Value == MovementDirection.In);

    public bool ShowSourceLocation => TakesExistingStock;

    public bool ShowTargetLocation => EntersNewStock || _type is DocumentType.Transfer or DocumentType.LocationMove;

    public bool ShowStockStatus => _type is DocumentType.LocationMove or DocumentType.Scrap or DocumentType.SupplierReturn;

    public bool ShowTargetStatus => _type == DocumentType.LocationMove;

    public bool ShowDirection => _type == DocumentType.StockCorrection;

    public bool CanSeePrices { get; private set; }

    public bool CanEdit => CanDo(Operations.Edit);

    // Видът е неизвестен, докато документът не се зареди; дотогава няма разрешени действия (иначе ResourceFor хвърля грешка).
    private bool CanDo(string operation) => _type != default && Can(Code(ResourceFor(_type), operation));

    public ObservableCollection<ChoiceItem<long?>> SourceWarehouses { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> TargetWarehouses { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> Partners { get; } = new();

    public ObservableCollection<DocumentLineDto> Lines { get; } = new();

    public ObservableCollection<ChoiceItem<long>> LineUnits { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> LineBatches { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> LineSerials { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> SourceLocations { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> TargetLocations { get; } = new();

    public IReadOnlyList<ChoiceItem<StockStatus>> StockStatuses { get; }

    public IReadOnlyList<ChoiceItem<StockStatus?>> TargetStatuses { get; }

    public IReadOnlyList<ChoiceItem<MovementDirection>> Directions { get; }

    public DateTime? DocumentDate
    {
        get => _documentDate;
        set => SetProperty(ref _documentDate, value);
    }

    public ChoiceItem<long?>? SelectedSourceWarehouse
    {
        get => _selectedSourceWarehouse;
        set
        {
            if (SetProperty(ref _selectedSourceWarehouse, value))
            {
                _ = RunAsync(LoadLocationsAsync, "Складови места");
            }
        }
    }

    public ChoiceItem<long?>? SelectedTargetWarehouse
    {
        get => _selectedTargetWarehouse;
        set
        {
            if (SetProperty(ref _selectedTargetWarehouse, value))
            {
                _ = RunAsync(LoadLocationsAsync, "Складови места");
            }
        }
    }

    public ChoiceItem<long?>? SelectedPartner
    {
        get => _selectedPartner;
        set => SetProperty(ref _selectedPartner, value);
    }

    public string? ExternalNumber
    {
        get => _externalNumber;
        set => SetProperty(ref _externalNumber, value);
    }

    public string? ReferenceNumber
    {
        get => _referenceNumber;
        set => SetProperty(ref _referenceNumber, value);
    }

    public string? Notes
    {
        get => _notes;
        set => SetProperty(ref _notes, value);
    }

    public decimal? TotalNetAmount
    {
        get => _totalNetAmount;
        private set => SetProperty(ref _totalNetAmount, value);
    }

    public DocumentLineDto? SelectedLine
    {
        get => _selectedLine;
        set
        {
            if (SetProperty(ref _selectedLine, value))
            {
                EditQuantity = value?.Quantity ?? 0m;
                RemoveLineCommand.NotifyCanExecuteChanged();
                ChangeQuantityCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public decimal EditQuantity
    {
        get => _editQuantity;
        set
        {
            if (SetProperty(ref _editQuantity, value))
            {
                ChangeQuantityCommand.NotifyCanExecuteChanged();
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

    public string LineProductText => _lineProduct is null ? "(изберете артикул – F2 или сканирайте баркод)" : $"{_lineProduct.Data.Code} – {_lineProduct.Data.Name}";

    public bool HasLineProduct => _lineProduct is not null;

    public bool LineTracksBatches => _lineProduct?.Data.TracksBatches == true;

    public bool LineTracksExpiry => _lineProduct?.Data.TracksExpiry == true;

    public bool LineTracksSerials => _lineProduct?.Data.TracksSerialNumbers == true;

    public ChoiceItem<long>? LineUnit
    {
        get => _lineUnit;
        set => SetProperty(ref _lineUnit, value);
    }

    public decimal LineQuantity
    {
        get => _lineQuantity;
        set
        {
            if (SetProperty(ref _lineQuantity, value))
            {
                Require(value <= 0, nameof(LineQuantity), "Количеството трябва да е по-голямо от нула.");
                AddLineCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public decimal? LinePrice
    {
        get => _linePrice;
        set => SetProperty(ref _linePrice, value);
    }

    public decimal LineDiscount
    {
        get => _lineDiscount;
        set
        {
            if (SetProperty(ref _lineDiscount, value))
            {
                Require(value is < 0 or > 100, nameof(LineDiscount), "Отстъпката е между 0 и 100%.");
            }
        }
    }

    public string? LineBatchNumber
    {
        get => _lineBatchNumber;
        set => SetProperty(ref _lineBatchNumber, value);
    }

    public DateTime? LineExpiry
    {
        get => _lineExpiry;
        set => SetProperty(ref _lineExpiry, value);
    }

    public ChoiceItem<long?>? LineBatch
    {
        get => _lineBatch;
        set => SetProperty(ref _lineBatch, value);
    }

    public string? LineSerial
    {
        get => _lineSerial;
        set => SetProperty(ref _lineSerial, value);
    }

    public ChoiceItem<long?>? LineSerialChoice
    {
        get => _lineSerialChoice;
        set => SetProperty(ref _lineSerialChoice, value);
    }

    public ChoiceItem<long?>? LineSourceLocation
    {
        get => _lineSourceLocation;
        set => SetProperty(ref _lineSourceLocation, value);
    }

    public ChoiceItem<long?>? LineTargetLocation
    {
        get => _lineTargetLocation;
        set => SetProperty(ref _lineTargetLocation, value);
    }

    public ChoiceItem<StockStatus>? LineStockStatus
    {
        get => _lineStockStatus;
        set => SetProperty(ref _lineStockStatus, value);
    }

    public ChoiceItem<StockStatus?>? LineTargetStatus
    {
        get => _lineTargetStatus;
        set => SetProperty(ref _lineTargetStatus, value);
    }

    public ChoiceItem<MovementDirection>? LineDirection
    {
        get => _lineDirection;
        set
        {
            if (SetProperty(ref _lineDirection, value))
            {
                OnPropertyChanged(nameof(EntersNewStock));
                OnPropertyChanged(nameof(TakesExistingStock));
                OnPropertyChanged(nameof(ShowLinePrice));
                OnPropertyChanged(nameof(ShowSourceLocation));
                OnPropertyChanged(nameof(ShowTargetLocation));
            }
        }
    }

    public string? LineNote
    {
        get => _lineNote;
        set => SetProperty(ref _lineNote, value);
    }

    /// <summary>Наличност и предложение по FEFO/FIFO за избрания артикул при изписване.</summary>
    public string? StockHint
    {
        get => _stockHint;
        private set => SetProperty(ref _stockHint, value);
    }

    /// <summary>Подготвя нов документ от посочения вид. Записва се при първия запис на заглавната част или първия ред.</summary>
    public void StartNew(DocumentType type)
    {
        _type = type;
        _documentId = null;
        RaiseStateChanged();
    }

    public void Open(long documentId, DocumentType type)
    {
        _documentId = documentId;
        _type = type;
        RaiseStateChanged();
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        if (_documentId is long id)
        {
            DocumentDto document = await _documents.GetAsync(id, cancellationToken).ConfigureAwait(true);
            _type = document.Header.Type;
            await LoadReferenceDataAsync(cancellationToken).ConfigureAwait(true);
            await ApplyDocumentAsync(document, cancellationToken).ConfigureAwait(true);
        }
        else
        {
            await LoadReferenceDataAsync(cancellationToken).ConfigureAwait(true);
            DocumentDate = DateTime.Today;
            SelectedSourceWarehouse = SourceWarehouses.Skip(1).FirstOrDefault() ?? SourceWarehouses.FirstOrDefault();
            SelectedTargetWarehouse = ShowSourceWarehouse
                ? TargetWarehouses.Skip(1).FirstOrDefault(w => w.Value != SelectedSourceWarehouse?.Value)
                : TargetWarehouses.Skip(1).FirstOrDefault();
            SelectedPartner = Partners.FirstOrDefault();
        }

        CanSeePrices = Can(Code(Resources.Reports, DocumentUsesSalePrice() ? Operations.ViewSalePrice : Operations.ViewCost));
        OnPropertyChanged(nameof(CanSeePrices));
        RaiseStateChanged();
    }

    [RelayCommand]
    private async Task SaveHeaderAsync()
    {
        if (await SaveHeaderCoreAsync().ConfigureAwait(true))
        {
            ScanMessage = "Заглавната част е записана.";
        }
    }

    [RelayCommand]
    private async Task PickProductAsync()
    {
        if (!AreLinesEditable && !IsNew)
        {
            return;
        }

        ProductPickerViewModel picker = _pickerFactory();
        if (Services.Windows.ShowDialog(picker) && picker.SelectedProduct is not null)
        {
            await RunAsync(ct => SelectLineProductAsync(picker.SelectedProduct.Id, null, ct), "Избор на артикул").ConfigureAwait(true);
        }
    }

    /// <summary>Сканиране: намира артикула по баркод; при повторно сканиране увеличава количеството на същия ред.</summary>
    [RelayCommand]
    private async Task ScanAsync()
    {
        string code = ScanText.Trim();
        ScanText = string.Empty;
        if (code.Length == 0)
        {
            return;
        }

        if (IsNew && !await SaveHeaderCoreAsync().ConfigureAwait(true))
        {
            return;
        }

        if (!AreLinesEditable)
        {
            ScanMessage = "Редове се добавят само в чернова.";
            return;
        }

        await RunAsync(ct => ScanCoreAsync(code, ct), "Сканиране").ConfigureAwait(true);
    }

    /// <summary>Преизчислява предложението по FEFO/FIFO за текущото количество и мерна единица.</summary>
    [RelayCommand]
    private async Task SuggestAllocationAsync()
    {
        if (TakesExistingStock && HasLineProduct)
        {
            await RunAsync(UpdateStockHintAsync, "Предложение за изписване").ConfigureAwait(true);
        }
    }

    private bool CanAddLine() => HasLineProduct && LineQuantity > 0;

    [RelayCommand(CanExecute = nameof(CanAddLine))]
    private async Task AddLineAsync()
    {
        if (_lineProduct is null)
        {
            return;
        }

        if (IsNew && !await SaveHeaderCoreAsync().ConfigureAwait(true))
        {
            return;
        }

        if (!AreLinesEditable)
        {
            return;
        }

        DocumentLineModel line = BuildLine();
        if (await RunAsync(async ct =>
            {
                await _documents.AddLineAsync(_documentId!.Value, _version, line, ct).ConfigureAwait(true);
                await ReloadAsync(ct).ConfigureAwait(true);
            }, "Добавяне на ред").ConfigureAwait(true))
        {
            ScanMessage = $"Добавен ред: {_lineProduct.Data.Code} × {LineQuantity.ToString("0.####", CultureInfo.CurrentCulture)}";
            ClearLineEntry();
        }
    }

    private bool CanChangeLine() => AreLinesEditable && SelectedLine is not null && EditQuantity > 0 && EditQuantity != SelectedLine.Quantity;

    [RelayCommand(CanExecute = nameof(CanChangeLine))]
    private async Task ChangeQuantityAsync()
    {
        if (SelectedLine is not { } line)
        {
            return;
        }

        decimal quantity = EditQuantity;
        await RunAsync(async ct =>
        {
            await _documents.ChangeLineQuantityAsync(_documentId!.Value, _version, line.LineNo, quantity, ct).ConfigureAwait(true);
            await ReloadAsync(ct).ConfigureAwait(true);
        }, "Промяна на количество").ConfigureAwait(true);
    }

    private bool CanRemoveLine() => AreLinesEditable && SelectedLine is not null;

    [RelayCommand(CanExecute = nameof(CanRemoveLine))]
    private async Task RemoveLineAsync()
    {
        if (SelectedLine is not { } line || !Services.Dialogs.Confirm($"Да изтрия ли ред {line.LineNo} ({line.ProductCode} {line.ProductName})?"))
        {
            return;
        }

        await RunAsync(async ct =>
        {
            await _documents.RemoveLineAsync(_documentId!.Value, _version, line.LineNo, ct).ConfigureAwait(true);
            await ReloadAsync(ct).ConfigureAwait(true);
        }, "Изтриване на ред").ConfigureAwait(true);
    }

    public bool CanConfirmDocument => !IsNew && Status == DocumentStatus.Draft && CanEdit && _type != DocumentType.Reversal;

    [RelayCommand]
    private async Task ConfirmDocumentAsync()
    {
        if (!CanConfirmDocument || !await SaveHeaderCoreAsync().ConfigureAwait(true))
        {
            return;
        }

        string? number = null;
        if (await RunAsync(async ct =>
            {
                number = await _documents.ConfirmAsync(_documentId!.Value, _version, ct).ConfigureAwait(true);
                await ReloadAsync(ct).ConfigureAwait(true);
            }, "Потвърждаване").ConfigureAwait(true))
        {
            Services.Dialogs.ShowInformation($"Документът е потвърден с номер {number}.");
        }
    }

    public bool CanPostDocument => !IsNew && Status is DocumentStatus.Draft or DocumentStatus.Confirmed
        && CanDo(Operations.Post) && _type != DocumentType.Reversal;

    [RelayCommand]
    private async Task PostDocumentAsync()
    {
        if (!CanPostDocument)
        {
            return;
        }

        if (Status == DocumentStatus.Draft && !await SaveHeaderCoreAsync().ConfigureAwait(true))
        {
            return;
        }

        if (!Services.Dialogs.Confirm(
                $"Да приключа ли документа ({Lines.Count} реда)?\n\nСлед приключване наличността се променя и документът не може да се редактира. Поправка е възможна само чрез сторно.",
                "Приключване"))
        {
            return;
        }

        string? number = null;
        if (await RunAsync(async ct =>
            {
                number = await _posting.PostAsync(_documentId!.Value, _version, ct).ConfigureAwait(true);
                await ReloadAsync(ct).ConfigureAwait(true);
            }, "Приключване").ConfigureAwait(true))
        {
            Services.Dialogs.ShowInformation($"Документ {number} е приключен.");
        }
    }

    public bool CanReturnToDraft => !IsNew && Status == DocumentStatus.Confirmed && CanEdit;

    [RelayCommand]
    private async Task ReturnToDraftAsync()
    {
        if (CanReturnToDraft)
        {
            await RunAsync(async ct =>
            {
                await _documents.ReturnToDraftAsync(_documentId!.Value, _version, ct).ConfigureAwait(true);
                await ReloadAsync(ct).ConfigureAwait(true);
            }, "Връщане за корекция").ConfigureAwait(true);
        }
    }

    public bool CanCancelDocument => !IsNew && Status is DocumentStatus.Draft or DocumentStatus.Confirmed && Number is not null
        && CanDo(Operations.Cancel);

    [RelayCommand]
    private async Task CancelDocumentAsync()
    {
        if (!CanCancelDocument)
        {
            return;
        }

        string? reason = Services.AskText("Анулиране", $"Анулиране на документ {Number}. Въведете причина:");
        if (reason is null)
        {
            return;
        }

        await RunAsync(async ct =>
        {
            await _documents.CancelAsync(_documentId!.Value, _version, reason, ct).ConfigureAwait(true);
            await ReloadAsync(ct).ConfigureAwait(true);
        }, "Анулиране").ConfigureAwait(true);
    }

    public bool CanReverseDocument => !IsNew && Status == DocumentStatus.Posted && _type is not (DocumentType.Reversal or DocumentType.Inventory)
        && Can(Code(Resources.Documents, Operations.Reverse));

    [RelayCommand]
    private async Task ReverseDocumentAsync()
    {
        if (!CanReverseDocument)
        {
            return;
        }

        string? reason = Services.AskText("Сторниране",
            $"Сторниране на документ {Number}. Ще бъде създаден и приключен сторниращ документ с обратни движения. Въведете причина:");
        if (reason is null)
        {
            return;
        }

        long reversalId = 0;
        if (await RunAsync(async ct =>
            {
                reversalId = await _posting.ReverseAsync(_documentId!.Value, _version, reason, ct).ConfigureAwait(true);
                await ReloadAsync(ct).ConfigureAwait(true);
            }, "Сторниране").ConfigureAwait(true))
        {
            string? reversalNumber = null;
            await RunAsync(async ct => reversalNumber = (await _documents.GetAsync(reversalId, ct).ConfigureAwait(true)).Number, "Сторниране").ConfigureAwait(true);
            Services.Dialogs.ShowInformation($"Документът е сторниран със сторниращ документ {reversalNumber}. За поправка създайте нов коректен документ.");
        }
    }

    public bool CanDeleteDraft => !IsNew && Status == DocumentStatus.Draft && Number is null
        && (CanDo(Operations.DeleteDraft)
            || (_authorUserId == _currentUser.UserId && CanDo(Operations.DeleteOwnDraft)));

    [RelayCommand]
    private async Task DeleteDraftAsync()
    {
        if (!CanDeleteDraft || !Services.Dialogs.Confirm("Да изтрия ли черновата? Действието е необратимо.", "Изтриване на чернова"))
        {
            return;
        }

        if (await RunAsync(ct => _documents.DeleteDraftAsync(_documentId!.Value, _version, ct), "Изтриване на чернова").ConfigureAwait(true))
        {
            WasChanged = true;
            Close(true);
        }
    }

    private async Task<bool> SaveHeaderCoreAsync()
    {
        if (!IsHeaderEditable)
        {
            return !IsNew;
        }

        string? error = ValidateHeader();
        if (error is not null)
        {
            Services.Dialogs.ShowWarning(error);
            return false;
        }

        return await RunAsync(async ct =>
        {
            long? reference = await ResolveReferenceAsync(ct).ConfigureAwait(true);
            var header = new DocumentHeaderModel
            {
                Type = _type,
                DocumentDate = DateOnly.FromDateTime(DocumentDate!.Value),
                SourceWarehouseId = ShowSourceWarehouse ? SelectedSourceWarehouse?.Value : null,
                TargetWarehouseId = ShowTargetWarehouse ? SelectedTargetWarehouse?.Value : null,
                PartnerId = ShowPartner ? SelectedPartner?.Value : null,
                ExternalNumber = string.IsNullOrWhiteSpace(ExternalNumber) ? null : ExternalNumber.Trim(),
                ReferenceDocumentId = reference,
                Notes = string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim(),
            };

            if (_documentId is long id)
            {
                await _documents.UpdateHeaderAsync(id, _version, header, ct).ConfigureAwait(true);
            }
            else
            {
                _documentId = await _documents.CreateDraftAsync(header, ct).ConfigureAwait(true);
            }

            await ReloadAsync(ct).ConfigureAwait(true);
        }, "Запис на документ").ConfigureAwait(true);
    }

    private string? ValidateHeader()
    {
        if (DocumentDate is null)
        {
            return "Изберете дата на документа.";
        }

        if (ShowSourceWarehouse && SelectedSourceWarehouse?.Value is null)
        {
            return "Изберете склад.";
        }

        if (ShowTargetWarehouse && SelectedTargetWarehouse?.Value is null)
        {
            return "Изберете склад получател.";
        }

        if (ShowSourceWarehouse && ShowTargetWarehouse && SelectedSourceWarehouse?.Value == SelectedTargetWarehouse?.Value)
        {
            return "Складът източник и складът получател трябва да са различни.";
        }

        if (Rule.Partner != PartnerRequirement.None && SelectedPartner?.Value is null)
        {
            return Rule.Partner == PartnerRequirement.Supplier ? "Изберете доставчик." : "Изберете клиент.";
        }

        if (Rule.RequiresNotes && string.IsNullOrWhiteSpace(Notes))
        {
            return "Въведете причина в бележките на документа.";
        }

        if (_type == DocumentType.ReservationRelease && string.IsNullOrWhiteSpace(ReferenceNumber))
        {
            return "Въведете номера на резервацията, която се освобождава.";
        }

        return null;
    }

    private async Task<long?> ResolveReferenceAsync(CancellationToken cancellationToken)
    {
        if (!ShowReference || _type == DocumentType.Reversal)
        {
            return _referenceDocumentId;
        }

        if (string.IsNullOrWhiteSpace(ReferenceNumber))
        {
            return null;
        }

        string number = ReferenceNumber.Trim();
        DocumentType expected = _type == DocumentType.ReservationRelease ? DocumentType.Reservation : DocumentType.Sale;
        PagedResult<DocumentListItemDto> found = await _documents.SearchAsync(
                new DocumentSearch { Types = new[] { expected }, Text = number },
                new PageRequest(0, 20),
                cancellationToken)
            .ConfigureAwait(true);
        DocumentListItemDto? match = found.Items.FirstOrDefault(d => string.Equals(d.Number, number, StringComparison.OrdinalIgnoreCase))
            ?? throw new Warehouse.Domain.Common.DomainException($"Не е намерен документ „{DisplayNames.Of(expected)}“ с номер {number}.");
        return match.Id;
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

        bool needsDetails = found.TracksSerialNumbers || (found.TracksBatches && EntersNewStock);
        if (needsDetails)
        {
            await SelectLineProductAsync(found.ProductId, found.UnitId, cancellationToken).ConfigureAwait(true);
            ScanMessage = $"{found.Code} – {found.Name}: въведете {(found.TracksSerialNumbers ? "сериен номер" : "партида")} и натиснете „Добави ред“.";
            return;
        }

        DocumentLineDto? existing = Lines.FirstOrDefault(l => l.ProductId == found.ProductId && l.UnitCode == found.UnitCode
            && l.BatchNumber is null && l.Serial is null);
        if (existing is not null)
        {
            decimal quantity = existing.Quantity + 1m;
            await _documents.ChangeLineQuantityAsync(_documentId!.Value, _version, existing.LineNo, quantity, cancellationToken).ConfigureAwait(true);
            await ReloadAsync(cancellationToken).ConfigureAwait(true);
            SelectedLine = Lines.FirstOrDefault(l => l.LineNo == existing.LineNo);
            ScanMessage = $"{found.Code} – {found.Name}: количество {quantity.ToString("0.####", CultureInfo.CurrentCulture)} {found.UnitCode}";
            return;
        }

        int lineNo = await _documents.AddLineAsync(
                _documentId!.Value,
                _version,
                new DocumentLineModel
                {
                    ProductId = found.ProductId,
                    Quantity = 1m,
                    UnitId = found.UnitId,
                    SourceLocationId = ShowSourceLocation ? LineSourceLocation?.Value : null,
                    TargetLocationId = ShowTargetLocation ? LineTargetLocation?.Value : null,
                    Direction = ShowDirection ? LineDirection?.Value : null,
                },
                cancellationToken)
            .ConfigureAwait(true);
        await ReloadAsync(cancellationToken).ConfigureAwait(true);
        SelectedLine = Lines.FirstOrDefault(l => l.LineNo == lineNo);
        ScanMessage = $"{found.Code} – {found.Name}: добавен ред, 1 {found.UnitCode}";
    }

    private async Task SelectLineProductAsync(long productId, long? unitId, CancellationToken cancellationToken)
    {
        ProductDetailsDto product = await _products.GetAsync(productId, cancellationToken).ConfigureAwait(true);
        _lineProduct = product;
        LineUnits.Clear();
        string baseCode = product.Units.Count == 0 ? "основна" : "основна";
        LineUnits.Add(new ChoiceItem<long>(product.Data.BaseUnitId, $"{baseCode} м. ед."));
        foreach (ProductUnitDto unit in product.Units)
        {
            LineUnits.Add(new ChoiceItem<long>(unit.UnitId, string.Format(CultureInfo.CurrentCulture, "{0} (× {1:0.######})", unit.UnitCode, unit.Factor)));
        }

        ProductUnitDto? defaultUnit = EntersNewStock ? product.Units.FirstOrDefault(u => u.IsDefaultForPurchase) : product.Units.FirstOrDefault(u => u.IsDefaultForSale);
        long selectedUnit = unitId ?? defaultUnit?.UnitId ?? product.Data.BaseUnitId;
        LineUnit = LineUnits.FirstOrDefault(u => u.Value == selectedUnit) ?? LineUnits[0];
        LinePrice = null;
        LineQuantity = 1m;
        LineBatchNumber = null;
        LineExpiry = null;
        LineSerial = null;

        LineBatches.Clear();
        LineSerials.Clear();
        StockHint = null;
        if (TakesExistingStock)
        {
            LineBatches.Add(new ChoiceItem<long?>(null, product.Data.TracksExpiry ? "(автоматично – FEFO)" : "(автоматично – FIFO)"));
            if (product.Data.TracksBatches)
            {
                foreach (BatchDto batch in (await _stock.GetBatchesAsync(productId, cancellationToken).ConfigureAwait(true)).Where(b => b.Quantity > 0))
                {
                    string expiry = batch.ExpiryDate is DateOnly date ? $", срок {date.ToString("dd.MM.yyyy", CultureInfo.CurrentCulture)}" : string.Empty;
                    LineBatches.Add(new ChoiceItem<long?>(batch.Id, string.Format(CultureInfo.CurrentCulture, "{0} ({1:0.####}{2})", batch.BatchNumber, batch.Quantity, expiry)));
                }
            }

            LineSerials.Add(new ChoiceItem<long?>(null, "(изберете)"));
            if (product.Data.TracksSerialNumbers)
            {
                foreach (SerialNumberDto serial in await _stock.GetSerialNumbersAsync(productId, inStockOnly: true, cancellationToken).ConfigureAwait(true))
                {
                    LineSerials.Add(new ChoiceItem<long?>(serial.Id, serial.Serial));
                }
            }

            await UpdateStockHintAsync(cancellationToken).ConfigureAwait(true);
        }

        LineBatch = LineBatches.FirstOrDefault();
        LineSerialChoice = LineSerials.FirstOrDefault();
        OnPropertyChanged(nameof(LineProductText));
        OnPropertyChanged(nameof(HasLineProduct));
        OnPropertyChanged(nameof(LineTracksBatches));
        OnPropertyChanged(nameof(LineTracksExpiry));
        OnPropertyChanged(nameof(LineTracksSerials));
        AddLineCommand.NotifyCanExecuteChanged();
    }

    private async Task UpdateStockHintAsync(CancellationToken cancellationToken)
    {
        if (_lineProduct is null || SelectedSourceWarehouse?.Value is not long warehouseId)
        {
            StockHint = null;
            return;
        }

        decimal factor = LineUnit is null || LineUnit.Value == _lineProduct.Data.BaseUnitId
            ? 1m
            : _lineProduct.Units.FirstOrDefault(u => u.UnitId == LineUnit.Value)?.Factor ?? 1m;
        DateOnly date = DocumentDate is DateTime d ? DateOnly.FromDateTime(d) : DateOnly.FromDateTime(DateTime.Today);
        AllocationProposalDto proposal = await _stock.SuggestAllocationAsync(warehouseId, _lineProduct.Id, Math.Max(LineQuantity, 0.0001m) * factor, date, cancellationToken)
            .ConfigureAwait(true);
        var text = new StringBuilder("Предложение: ");
        if (proposal.Suggestions.Count == 0)
        {
            text.Append("няма свободна наличност.");
        }
        else
        {
            text.AppendJoin("; ", proposal.Suggestions.Select(s => string.Format(
                CultureInfo.CurrentCulture,
                "{0}{1}{2} – {3:0.####}",
                s.BatchNumber is null ? string.Empty : "партида " + s.BatchNumber,
                s.ExpiryDate is DateOnly expiry ? $" (срок {expiry.ToString("dd.MM.yyyy", CultureInfo.CurrentCulture)})" : string.Empty,
                s.LocationCode is null ? string.Empty : $" @ {s.LocationCode}",
                s.Quantity)));
        }

        if (proposal.Shortage > 0)
        {
            text.Append(CultureInfo.CurrentCulture, $". Недостиг: {proposal.Shortage:0.####}");
        }

        StockHint = text.ToString();
    }

    private DocumentLineModel BuildLine()
    {
        bool takesExisting = TakesExistingStock;
        return new DocumentLineModel
        {
            ProductId = _lineProduct!.Id,
            Quantity = LineQuantity,
            UnitId = LineUnit?.Value,
            UnitPrice = ShowLinePrice ? LinePrice : null,
            DiscountPercent = ShowLinePrice ? LineDiscount : 0m,
            BatchId = takesExisting ? LineBatch?.Value : null,
            BatchNumber = !takesExisting && LineTracksBatches && !string.IsNullOrWhiteSpace(LineBatchNumber) ? LineBatchNumber.Trim() : null,
            ExpiryDate = !takesExisting && LineTracksExpiry && LineExpiry is DateTime expiry ? DateOnly.FromDateTime(expiry) : null,
            SerialNumberId = takesExisting && LineTracksSerials ? LineSerialChoice?.Value : null,
            Serial = !takesExisting && LineTracksSerials && !string.IsNullOrWhiteSpace(LineSerial) ? LineSerial.Trim() : null,
            SourceLocationId = ShowSourceLocation ? LineSourceLocation?.Value : null,
            TargetLocationId = ShowTargetLocation ? LineTargetLocation?.Value : null,
            StockStatus = ShowStockStatus && LineStockStatus is not null ? LineStockStatus.Value : StockStatus.Available,
            TargetStockStatus = ShowTargetStatus ? LineTargetStatus?.Value : null,
            Direction = ShowDirection ? LineDirection?.Value : null,
            Note = string.IsNullOrWhiteSpace(LineNote) ? null : LineNote.Trim(),
        };
    }

    private void ClearLineEntry()
    {
        _lineProduct = null;
        LineUnits.Clear();
        LineBatches.Clear();
        LineSerials.Clear();
        LineQuantity = 1m;
        LinePrice = null;
        LineDiscount = 0m;
        LineBatchNumber = null;
        LineExpiry = null;
        LineSerial = null;
        LineNote = null;
        StockHint = null;
        OnPropertyChanged(nameof(LineProductText));
        OnPropertyChanged(nameof(HasLineProduct));
        OnPropertyChanged(nameof(LineTracksBatches));
        OnPropertyChanged(nameof(LineTracksExpiry));
        OnPropertyChanged(nameof(LineTracksSerials));
        AddLineCommand.NotifyCanExecuteChanged();
    }

    private async Task ReloadAsync(CancellationToken cancellationToken)
    {
        DocumentDto document = await _documents.GetAsync(_documentId!.Value, cancellationToken).ConfigureAwait(true);
        await ApplyDocumentAsync(document, cancellationToken).ConfigureAwait(true);
        WasChanged = true;
    }

    private async Task ApplyDocumentAsync(DocumentDto document, CancellationToken cancellationToken)
    {
        _version = document.Version;
        _authorUserId = document.AuthorUserId;
        Number = document.Number;
        Status = document.Status;
        DocumentHeaderModel header = document.Header;
        DocumentDate = header.DocumentDate.ToDateTime(TimeOnly.MinValue);
        _selectedSourceWarehouse = SourceWarehouses.FirstOrDefault(w => w.Value == header.SourceWarehouseId) ?? EnsureChoice(SourceWarehouses, header.SourceWarehouseId);
        _selectedTargetWarehouse = TargetWarehouses.FirstOrDefault(w => w.Value == header.TargetWarehouseId) ?? EnsureChoice(TargetWarehouses, header.TargetWarehouseId);
        OnPropertyChanged(nameof(SelectedSourceWarehouse));
        OnPropertyChanged(nameof(SelectedTargetWarehouse));
        SelectedPartner = Partners.FirstOrDefault(p => p.Value == header.PartnerId) ?? EnsureChoice(Partners, header.PartnerId);
        ExternalNumber = header.ExternalNumber;
        Notes = header.Notes;
        _referenceDocumentId = header.ReferenceDocumentId;
        ReferenceNumber = await ReferenceNumberAsync(header.ReferenceDocumentId, cancellationToken).ConfigureAwait(true);
        TotalNetAmount = document.TotalNetAmount;

        Lines.Clear();
        foreach (DocumentLineDto line in document.Lines)
        {
            Lines.Add(line);
        }

        StatusDetails = document.Status switch
        {
            DocumentStatus.Posted when document.PostedAtUtc is DateTime posted =>
                $"Приключен на {posted.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture)}",
            DocumentStatus.Cancelled => $"Анулиран: {document.CancelReason}",
            DocumentStatus.Reversed => "Сторниран – виж сторниращия документ в „Изписвания“.",
            _ => null,
        };

        await LoadLocationsAsync(cancellationToken).ConfigureAwait(true);
        RaiseStateChanged();
    }

    private async Task<string?> ReferenceNumberAsync(long? referenceId, CancellationToken cancellationToken)
    {
        if (referenceId is not long id)
        {
            return null;
        }

        try
        {
            return (await _documents.GetAsync(id, cancellationToken).ConfigureAwait(true)).Number;
        }
        catch (AccessDeniedException)
        {
            return $"#{id.ToString(CultureInfo.InvariantCulture)}";
        }
    }

    private static ChoiceItem<long?>? EnsureChoice(ObservableCollection<ChoiceItem<long?>> items, long? value)
    {
        if (value is null)
        {
            return items.FirstOrDefault(i => i.Value is null);
        }

        // Неактивен склад или контрагент: показва се като идентификатор, за да не се загуби стойността.
        var item = new ChoiceItem<long?>(value, $"#{value.Value.ToString(CultureInfo.InvariantCulture)} (неактивен)");
        items.Add(item);
        return item;
    }

    private async Task LoadReferenceDataAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<WarehouseDto> warehouses = await _warehouses.GetWarehousesAsync(includeInactive: false, cancellationToken).ConfigureAwait(true);
        SourceWarehouses.Clear();
        TargetWarehouses.Clear();
        SourceWarehouses.Add(new ChoiceItem<long?>(null, "(изберете)"));
        TargetWarehouses.Add(new ChoiceItem<long?>(null, "(изберете)"));
        foreach (WarehouseDto warehouse in warehouses.Where(w => Access?.CanAccessWarehouse(w.Id) == true))
        {
            SourceWarehouses.Add(new ChoiceItem<long?>(warehouse.Id, $"{warehouse.Code} – {warehouse.Name}"));
        }

        // Трансферът може да е към склад, до който потребителят няма достъп за изписване; правото се проверява при запис.
        foreach (WarehouseDto warehouse in warehouses)
        {
            TargetWarehouses.Add(new ChoiceItem<long?>(warehouse.Id, $"{warehouse.Code} – {warehouse.Name}"));
        }

        Partners.Clear();
        Partners.Add(new ChoiceItem<long?>(null, "(изберете)"));
        if (ShowPartner)
        {
            bool suppliers = Rule.Partner == PartnerRequirement.Supplier;
            PagedResult<PartnerListItemDto> partners = await _partners.SearchAsync(
                    new PartnerSearch(IsSupplier: suppliers ? true : null, IsCustomer: suppliers ? null : true),
                    new PageRequest(0, 500),
                    cancellationToken)
                .ConfigureAwait(true);
            foreach (PartnerListItemDto partner in partners.Items)
            {
                Partners.Add(new ChoiceItem<long?>(partner.Id, $"{partner.Code} – {partner.Name}"));
            }
        }
    }

    private async Task LoadLocationsAsync(CancellationToken cancellationToken)
    {
        long? sourceWarehouse = SelectedSourceWarehouse?.Value;
        long? targetWarehouse = _type == DocumentType.LocationMove || !ShowTargetWarehouse ? sourceWarehouse : SelectedTargetWarehouse?.Value;
        await FillLocationsAsync(SourceLocations, sourceWarehouse, cancellationToken).ConfigureAwait(true);
        await FillLocationsAsync(TargetLocations, targetWarehouse, cancellationToken).ConfigureAwait(true);
        LineSourceLocation = SourceLocations.FirstOrDefault();
        LineTargetLocation = TargetLocations.FirstOrDefault();
    }

    private async Task FillLocationsAsync(ObservableCollection<ChoiceItem<long?>> target, long? warehouseId, CancellationToken cancellationToken)
    {
        target.Clear();
        target.Add(new ChoiceItem<long?>(null, "(без място)"));
        if (warehouseId is not long id)
        {
            return;
        }

        foreach (StorageLocationDto location in await _warehouses.GetLocationsAsync(id, includeInactive: false, cancellationToken).ConfigureAwait(true))
        {
            target.Add(new ChoiceItem<long?>(location.Id, string.IsNullOrWhiteSpace(location.Name) ? location.FullCode : $"{location.FullCode} – {location.Name}"));
        }
    }

    private bool DocumentUsesSalePrice() =>
        _type is DocumentType.Sale or DocumentType.CustomerReturn or DocumentType.Reservation or DocumentType.ReservationRelease;

    private void RaiseStateChanged()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(TypeName));
        OnPropertyChanged(nameof(Rule));
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(IsDraft));
        OnPropertyChanged(nameof(IsHeaderEditable));
        OnPropertyChanged(nameof(AreLinesEditable));
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(ShowSourceWarehouse));
        OnPropertyChanged(nameof(ShowTargetWarehouse));
        OnPropertyChanged(nameof(SourceWarehouseLabel));
        OnPropertyChanged(nameof(ShowPartner));
        OnPropertyChanged(nameof(PartnerLabel));
        OnPropertyChanged(nameof(ShowReference));
        OnPropertyChanged(nameof(ReferenceLabel));
        OnPropertyChanged(nameof(NotesLabel));
        OnPropertyChanged(nameof(EntersNewStock));
        OnPropertyChanged(nameof(TakesExistingStock));
        OnPropertyChanged(nameof(ShowLinePrice));
        OnPropertyChanged(nameof(ShowSourceLocation));
        OnPropertyChanged(nameof(ShowTargetLocation));
        OnPropertyChanged(nameof(ShowStockStatus));
        OnPropertyChanged(nameof(ShowTargetStatus));
        OnPropertyChanged(nameof(ShowDirection));
        OnPropertyChanged(nameof(CanConfirmDocument));
        OnPropertyChanged(nameof(CanPostDocument));
        OnPropertyChanged(nameof(CanReturnToDraft));
        OnPropertyChanged(nameof(CanCancelDocument));
        OnPropertyChanged(nameof(CanReverseDocument));
        OnPropertyChanged(nameof(CanDeleteDraft));
        RemoveLineCommand.NotifyCanExecuteChanged();
        ChangeQuantityCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Етикети за редовете на документа (артикул, партида, срок; по един етикет на единица).</summary>
    [RelayCommand]
    private void PrintLabels()
    {
        if (_documentId is not long documentId)
        {
            Services.Dialogs.ShowWarning("Запишете документа, преди да печатате етикети.");
            return;
        }

        LabelPrintViewModel labels = _labelFactory();
        labels.InitialDocumentId = documentId;
        Services.Windows.ShowDialog(labels);
    }
}
