using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Reports;
using Warehouse.Application.Common;
using Warehouse.Application.Documents;
using Warehouse.Application.Warehousing;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using Warehouse.Domain.Enums;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels.Documents;

/// <summary>
/// Общ списък със складови документи за група видове (доставки, изписвания, трансфери).
/// Филтри: текст (номер, външен номер, бележка), вид, статус, склад и период.
/// </summary>
public abstract partial class DocumentListViewModel : PagedListViewModel<DocumentListItemDto>
{
    private readonly IDocumentService _documents;
    private readonly IWarehouseService _warehouses;
    private readonly Func<DocumentEditorViewModel> _editorFactory;
    private ChoiceItem<DocumentType?>? _selectedType;
    private ChoiceItem<DocumentStatus?>? _selectedStatus;
    private ChoiceItem<long?>? _selectedWarehouse;
    private ChoiceItem<DocumentType>? _newDocumentType;
    private DateTime? _fromDate;
    private DateTime? _toDate;

    protected DocumentListViewModel(
        ViewModelServices services,
        IDocumentService documents,
        IWarehouseService warehouses,
        Func<DocumentEditorViewModel> editorFactory)
        : base(services)
    {
        _documents = documents;
        _warehouses = warehouses;
        _editorFactory = editorFactory;

        Statuses = new List<ChoiceItem<DocumentStatus?>> { new(null, "Всички статуси") }
            .Concat(Enum.GetValues<DocumentStatus>().Select(s => new ChoiceItem<DocumentStatus?>(s, DisplayNames.Of(s))))
            .ToList();
        _selectedStatus = Statuses[0];
    }

    /// <summary>Видовете документи, показвани в този списък.</summary>
    protected abstract IReadOnlyList<DocumentType> DocumentTypes { get; }

    public ObservableCollection<ChoiceItem<DocumentType?>> Types { get; } = new();

    /// <summary>Видовете, които потребителят има право да създава.</summary>
    public ObservableCollection<ChoiceItem<DocumentType>> NewTypes { get; } = new();

    public IReadOnlyList<ChoiceItem<DocumentStatus?>> Statuses { get; }

    public ObservableCollection<ChoiceItem<long?>> Warehouses { get; } = new();

    public ChoiceItem<DocumentType?>? SelectedType
    {
        get => _selectedType;
        set => SetFilter(ref _selectedType, value);
    }

    public ChoiceItem<DocumentStatus?>? SelectedStatus
    {
        get => _selectedStatus;
        set => SetFilter(ref _selectedStatus, value);
    }

    public ChoiceItem<long?>? SelectedWarehouse
    {
        get => _selectedWarehouse;
        set => SetFilter(ref _selectedWarehouse, value);
    }

    public ChoiceItem<DocumentType>? NewDocumentType
    {
        get => _newDocumentType;
        set
        {
            if (SetProperty(ref _newDocumentType, value))
            {
                NewCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public DateTime? FromDate
    {
        get => _fromDate;
        set => SetFilter(ref _fromDate, value);
    }

    public DateTime? ToDate
    {
        get => _toDate;
        set => SetFilter(ref _toDate, value);
    }

    protected override async Task OnFirstLoadAsync(CancellationToken cancellationToken)
    {
        Types.Clear();
        Types.Add(new ChoiceItem<DocumentType?>(null, "Всички видове"));
        NewTypes.Clear();
        foreach (DocumentType type in DocumentTypes)
        {
            Types.Add(new ChoiceItem<DocumentType?>(type, DisplayNames.Of(type)));
            if (type != DocumentType.Reversal && Can(Code(ResourceFor(type), Operations.Edit)))
            {
                NewTypes.Add(new ChoiceItem<DocumentType>(type, DisplayNames.Of(type)));
            }
        }

        SelectedType = Types[0];
        NewDocumentType = NewTypes.FirstOrDefault();

        Warehouses.Clear();
        Warehouses.Add(new ChoiceItem<long?>(null, "Всички складове"));
        foreach (WarehouseDto warehouse in await _warehouses.GetWarehousesAsync(includeInactive: false, cancellationToken).ConfigureAwait(true))
        {
            Warehouses.Add(new ChoiceItem<long?>(warehouse.Id, warehouse.Name));
        }

        SelectedWarehouse = Warehouses[0];
    }

    protected override Task<PagedResult<DocumentListItemDto>> QueryAsync(PageRequest page, CancellationToken cancellationToken) =>
        _documents.SearchAsync(
            new DocumentSearch
            {
                Types = SelectedType?.Value is DocumentType type ? new[] { type } : DocumentTypes.ToArray(),
                Status = SelectedStatus?.Value,
                WarehouseId = SelectedWarehouse?.Value,
                From = FromDate is DateTime from ? DateOnly.FromDateTime(from) : null,
                To = ToDate is DateTime to ? DateOnly.FromDateTime(to) : null,
                Text = string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim(),
            },
            page,
            cancellationToken);

    protected override IEnumerable<ListColumn> CreateColumns() => new[]
    {
        ListColumn.For<DocumentListItemDto>("number", "Номер", ReportColumnKind.Text, d => d.Number ?? "(чернова)"),
        ListColumn.For<DocumentListItemDto>("type", "Вид", ReportColumnKind.Text, d => d.TypeName, nameof(DocumentListItemDto.TypeName)),
        ListColumn.For<DocumentListItemDto>("date", "Дата", ReportColumnKind.Date, d => d.DocumentDate, nameof(DocumentListItemDto.DocumentDate)),
        ListColumn.For<DocumentListItemDto>("status", "Статус", ReportColumnKind.Text, d => DisplayNames.Of(d.Status), nameof(DocumentListItemDto.Status)),
        ListColumn.For<DocumentListItemDto>("source", "Склад", ReportColumnKind.Text, d => d.SourceWarehouse, nameof(DocumentListItemDto.SourceWarehouse)),
        ListColumn.For<DocumentListItemDto>("target", "Към склад", ReportColumnKind.Text, d => d.TargetWarehouse, nameof(DocumentListItemDto.TargetWarehouse)),
        ListColumn.For<DocumentListItemDto>("partner", "Контрагент", ReportColumnKind.Text, d => d.Partner, nameof(DocumentListItemDto.Partner)),
        ListColumn.For<DocumentListItemDto>("external", "Външен №", ReportColumnKind.Text, d => d.ExternalNumber),
    };

    protected override void CaptureFilter(IDictionary<string, string?> values)
    {
        values["type"] = FilterValues.From(SelectedType?.Value);
        values["status"] = FilterValues.From(SelectedStatus?.Value);
        values["warehouse"] = FilterValues.From(SelectedWarehouse?.Value);
        values["from"] = FilterValues.From(FromDate);
        values["to"] = FilterValues.From(ToDate);
    }

    protected override void RestoreFilter(IReadOnlyDictionary<string, string?> values)
    {
        DocumentType? type = FilterValues.Enum<DocumentType>(values, "type");
        DocumentStatus? status = FilterValues.Enum<DocumentStatus>(values, "status");
        long? warehouse = FilterValues.Id(values, "warehouse");
        SelectedType = Types.FirstOrDefault(t => t.Value == type) ?? Types.FirstOrDefault();
        SelectedStatus = Statuses.FirstOrDefault(s => s.Value == status) ?? Statuses[0];
        SelectedWarehouse = Warehouses.FirstOrDefault(w => w.Value == warehouse) ?? Warehouses.FirstOrDefault();
        FromDate = FilterValues.Date(values, "from");
        ToDate = FilterValues.Date(values, "to");
    }

    protected override string DescribeFilter()
    {
        var parts = new List<string> { base.DescribeFilter() };
        if (SelectedType?.Value is not null)
        {
            parts.Add("Вид: " + SelectedType.Name);
        }

        if (SelectedStatus?.Value is not null)
        {
            parts.Add("Статус: " + SelectedStatus.Name);
        }

        if (SelectedWarehouse?.Value is not null)
        {
            parts.Add("Склад: " + SelectedWarehouse.Name);
        }

        if (FromDate is not null || ToDate is not null)
        {
            parts.Add(string.Format(System.Globalization.CultureInfo.CurrentCulture, "Период: {0:dd.MM.yyyy} – {1:dd.MM.yyyy}", FromDate, ToDate));
        }

        return string.Join("; ", parts.Where(p => p.Length > 0));
    }

    protected override long KeyOf(DocumentListItemDto item) => item.Id;

    protected override void OnSelectedItemChanged() => OpenCommand.NotifyCanExecuteChanged();

    private bool CanCreate() => NewDocumentType is not null;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private async Task NewAsync()
    {
        if (NewDocumentType is null)
        {
            return;
        }

        DocumentEditorViewModel editor = _editorFactory();
        editor.StartNew(NewDocumentType.Value);
        Services.Windows.ShowDialog(editor);
        if (editor.WasChanged)
        {
            await ReloadAsync().ConfigureAwait(true);
        }
    }

    private bool HasSelection() => SelectedItem is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task OpenAsync()
    {
        if (SelectedItem is null)
        {
            return;
        }

        DocumentEditorViewModel editor = _editorFactory();
        editor.Open(SelectedItem.Id, SelectedItem.Type);
        Services.Windows.ShowDialog(editor);
        if (editor.WasChanged)
        {
            await ReloadAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = string.Empty;
        SelectedType = Types.FirstOrDefault();
        SelectedStatus = Statuses[0];
        SelectedWarehouse = Warehouses.FirstOrDefault();
        FromDate = null;
        ToDate = null;
        SearchCommand.Execute(null);
    }
}

/// <summary>Меню „Доставки“: приемане на стока.</summary>
public sealed class DeliveriesViewModel : DocumentListViewModel
{
    private static readonly DocumentType[] Kinds =
    {
        DocumentType.SupplierDelivery, DocumentType.WarehouseReceipt, DocumentType.CustomerReturn, DocumentType.InternalReceipt,
    };

    public DeliveriesViewModel(ViewModelServices services, IDocumentService documents, IWarehouseService warehouses, Func<DocumentEditorViewModel> editorFactory)
        : base(services, documents, warehouses, editorFactory)
    {
    }

    public override string Title => "Доставки";

    protected override IReadOnlyList<DocumentType> DocumentTypes => Kinds;
}

/// <summary>Меню „Изписвания“: продажби, връщания, вътрешно изписване, бракуване, корекции, резервации и сторно.</summary>
public sealed class IssuesViewModel : DocumentListViewModel
{
    private static readonly DocumentType[] Kinds =
    {
        DocumentType.Sale, DocumentType.InternalIssue, DocumentType.SupplierReturn, DocumentType.Scrap, DocumentType.StockCorrection,
        DocumentType.Reservation, DocumentType.ReservationRelease, DocumentType.Reversal,
    };

    public IssuesViewModel(ViewModelServices services, IDocumentService documents, IWarehouseService warehouses, Func<DocumentEditorViewModel> editorFactory)
        : base(services, documents, warehouses, editorFactory)
    {
    }

    public override string Title => "Изписвания";

    protected override IReadOnlyList<DocumentType> DocumentTypes => Kinds;
}

/// <summary>Меню „Трансфери“: между складове и между складови места.</summary>
public sealed class TransfersViewModel : DocumentListViewModel
{
    private static readonly DocumentType[] Kinds = { DocumentType.Transfer, DocumentType.LocationMove };

    public TransfersViewModel(ViewModelServices services, IDocumentService documents, IWarehouseService warehouses, Func<DocumentEditorViewModel> editorFactory)
        : base(services, documents, warehouses, editorFactory)
    {
    }

    public override string Title => "Трансфери";

    protected override IReadOnlyList<DocumentType> DocumentTypes => Kinds;
}
