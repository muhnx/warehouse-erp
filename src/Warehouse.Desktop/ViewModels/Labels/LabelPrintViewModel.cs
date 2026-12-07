using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Documents;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Labels;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using Warehouse.Desktop.ViewModels.Catalog;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels.Labels;

/// <summary>
/// Печат на етикети за избрани артикули или за редовете на документ: шаблон (размер, полета, вид баркод,
/// подредба на лист A4), брой етикети, партида и срок, преглед и печат.
/// </summary>
public sealed partial class LabelPrintViewModel : DialogViewModelBase, ILoadable
{
    private readonly ILabelService _labels;
    private readonly ILabelPrinter _printer;
    private readonly Func<ProductPickerViewModel> _pickerFactory;
    private LabelTemplateDto? _selectedTemplate;
    private LabelItemRow? _selectedItem;
    private FixedDocument? _preview;
    private string _templateName = string.Empty;
    private decimal _widthMm;
    private decimal _heightMm;
    private bool _showCode;
    private bool _showName;
    private bool _showPrice;
    private bool _showBatch;
    private bool _showExpiry;
    private ChoiceItem<BarcodeSymbology>? _selectedBarcode;
    private decimal _fontSize;
    private int _sheetColumns;
    private int _sheetRows;
    private decimal _sheetMarginMm;
    private bool _isDefault;

    public LabelPrintViewModel(ViewModelServices services, ILabelService labels, ILabelPrinter printer, Func<ProductPickerViewModel> pickerFactory)
        : base(services)
    {
        _labels = labels;
        _printer = printer;
        _pickerFactory = pickerFactory;
        BarcodeTypes = new[]
        {
            new ChoiceItem<BarcodeSymbology>(BarcodeSymbology.Auto, "Автоматично (EAN-13 или Code 128)"),
            new ChoiceItem<BarcodeSymbology>(BarcodeSymbology.Code128, "Code 128"),
            new ChoiceItem<BarcodeSymbology>(BarcodeSymbology.Ean13, "EAN-13"),
            new ChoiceItem<BarcodeSymbology>(BarcodeSymbology.None, "Без баркод"),
        };
    }

    public override string Title => "Печат на етикети";

    public override double PreferredWidth => 1000;

    public override double PreferredHeight => 720;

    /// <summary>Артикули, за които се отваря прозорецът (от списъка с артикули).</summary>
    public IReadOnlyCollection<long> InitialProductIds { get; set; } = Array.Empty<long>();

    /// <summary>Документ, от чиито редове се взимат артикулите, партидите и сроковете.</summary>
    public long? InitialDocumentId { get; set; }

    public ObservableCollection<LabelTemplateDto> Templates { get; } = new();

    public ObservableCollection<LabelItemRow> Items { get; } = new();

    public IReadOnlyList<ChoiceItem<BarcodeSymbology>> BarcodeTypes { get; }

    public bool CanEditTemplates => Can(Code(Resources.Products, Operations.Edit));

    public LabelTemplateDto? SelectedTemplate
    {
        get => _selectedTemplate;
        set
        {
            if (SetProperty(ref _selectedTemplate, value) && value is not null)
            {
                FillEditor(value);
                DeleteTemplateCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public LabelItemRow? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (SetProperty(ref _selectedItem, value))
            {
                RemoveItemCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Прегледът на етикетите за печат.</summary>
    public FixedDocument? Preview
    {
        get => _preview;
        private set => SetProperty(ref _preview, value);
    }

    public int TotalLabels => Items.Sum(i => i.Copies);

    public string TemplateName
    {
        get => _templateName;
        set => SetProperty(ref _templateName, value);
    }

    public decimal WidthMm
    {
        get => _widthMm;
        set => SetProperty(ref _widthMm, value);
    }

    public decimal HeightMm
    {
        get => _heightMm;
        set => SetProperty(ref _heightMm, value);
    }

    public bool ShowCode
    {
        get => _showCode;
        set => SetProperty(ref _showCode, value);
    }

    public bool ShowName
    {
        get => _showName;
        set => SetProperty(ref _showName, value);
    }

    public bool ShowPrice
    {
        get => _showPrice;
        set => SetProperty(ref _showPrice, value);
    }

    public bool ShowBatch
    {
        get => _showBatch;
        set => SetProperty(ref _showBatch, value);
    }

    public bool ShowExpiry
    {
        get => _showExpiry;
        set => SetProperty(ref _showExpiry, value);
    }

    public ChoiceItem<BarcodeSymbology>? SelectedBarcode
    {
        get => _selectedBarcode;
        set => SetProperty(ref _selectedBarcode, value);
    }

    public decimal FontSize
    {
        get => _fontSize;
        set => SetProperty(ref _fontSize, value);
    }

    public int SheetColumns
    {
        get => _sheetColumns;
        set => SetProperty(ref _sheetColumns, value);
    }

    public int SheetRows
    {
        get => _sheetRows;
        set => SetProperty(ref _sheetRows, value);
    }

    public decimal SheetMarginMm
    {
        get => _sheetMarginMm;
        set => SetProperty(ref _sheetMarginMm, value);
    }

    public bool IsDefault
    {
        get => _isDefault;
        set => SetProperty(ref _isDefault, value);
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        OnPropertyChanged(nameof(CanEditTemplates));
        await LoadTemplatesAsync(null, cancellationToken).ConfigureAwait(true);

        IReadOnlyList<LabelItemDto> items = InitialDocumentId is long documentId
            ? await _labels.GetDocumentItemsAsync(documentId, cancellationToken).ConfigureAwait(true)
            : InitialProductIds.Count > 0
                ? await _labels.GetProductItemsAsync(InitialProductIds, cancellationToken).ConfigureAwait(true)
                : Array.Empty<LabelItemDto>();
        foreach (LabelItemDto item in items)
        {
            AddRow(new LabelItemRow(item));
        }

        OnPropertyChanged(nameof(TotalLabels));
    }

    [RelayCommand]
    private async Task AddProductAsync()
    {
        ProductPickerViewModel picker = _pickerFactory();
        if (!Services.Windows.ShowDialog(picker) || picker.SelectedProduct is not { } product)
        {
            return;
        }

        IReadOnlyList<LabelItemDto>? items = null;
        if (await RunAsync(async ct => items = await _labels.GetProductItemsAsync(new[] { product.Id }, ct).ConfigureAwait(true), "Добавяне на артикул")
                .ConfigureAwait(true) && items is not null)
        {
            foreach (LabelItemDto item in items)
            {
                AddRow(new LabelItemRow(item));
            }

            OnPropertyChanged(nameof(TotalLabels));
        }
    }

    private bool HasSelectedItem() => SelectedItem is not null;

    [RelayCommand(CanExecute = nameof(HasSelectedItem))]
    private void RemoveItem()
    {
        if (SelectedItem is { } item)
        {
            item.PropertyChanged -= OnItemChanged;
            Items.Remove(item);
            OnPropertyChanged(nameof(TotalLabels));
        }
    }

    [RelayCommand]
    private async Task PreviewAsync()
    {
        LabelSheet? sheet = await BuildSheetAsync().ConfigureAwait(true);
        if (sheet is not null)
        {
            Preview = _printer.BuildDocument(sheet);
            WarnAboutBarcodes(sheet);
        }
    }

    [RelayCommand]
    private async Task PrintAsync()
    {
        LabelSheet? sheet = await BuildSheetAsync().ConfigureAwait(true);
        if (sheet is null)
        {
            return;
        }

        WarnAboutBarcodes(sheet);
        try
        {
            _printer.Print(sheet, "Етикети");
        }
        catch (System.Printing.PrintSystemException ex)
        {
            Services.Dialogs.ShowError("Печатът не беше успешен: " + ex.Message);
        }
    }

    [RelayCommand]
    private async Task SaveTemplateAsync() => await SaveAsync(asNew: false).ConfigureAwait(true);

    [RelayCommand]
    private async Task SaveTemplateAsNewAsync() => await SaveAsync(asNew: true).ConfigureAwait(true);

    private bool CanDeleteTemplate() => SelectedTemplate is { Id: > 0 };

    [RelayCommand(CanExecute = nameof(CanDeleteTemplate))]
    private async Task DeleteTemplateAsync()
    {
        if (SelectedTemplate is not { Id: > 0 } template || !Services.Dialogs.Confirm($"Да изтрия ли шаблона „{template.Name}“?"))
        {
            return;
        }

        if (await RunAsync(ct => _labels.DeleteTemplateAsync(template.Id, template.Version, ct), "Изтриване на шаблон").ConfigureAwait(true))
        {
            await RunAsync(ct => LoadTemplatesAsync(null, ct), "Шаблони").ConfigureAwait(true);
        }
    }

    private async Task SaveAsync(bool asNew)
    {
        if (SelectedTemplate is null)
        {
            return;
        }

        string name = TemplateName;
        if (asNew)
        {
            string? asked = Services.AskText("Нов шаблон", "Име на новия шаблон:");
            if (asked is null)
            {
                return;
            }

            name = asked;
        }

        bool update = !asNew && SelectedTemplate.Id > 0;
        var model = new LabelTemplateModel(update ? SelectedTemplate.Id : null, update ? SelectedTemplate.Version : 0, name, WidthMm, HeightMm, CurrentLayout(), IsDefault);
        long id = 0;
        if (await RunAsync(async ct => id = await _labels.SaveTemplateAsync(model, ct).ConfigureAwait(true), "Запис на шаблон").ConfigureAwait(true))
        {
            await RunAsync(ct => LoadTemplatesAsync(id, ct), "Шаблони").ConfigureAwait(true);
        }
    }

    private async Task<LabelSheet?> BuildSheetAsync()
    {
        if (SelectedTemplate is null)
        {
            return null;
        }

        if (Items.Count == 0)
        {
            Services.Dialogs.ShowWarning("Добавете поне един артикул.");
            return null;
        }

        // Печатът използва текущите настройки от редактора, дори да не са записани в шаблона.
        LabelTemplateDto template = SelectedTemplate with
        {
            WidthMm = WidthMm,
            HeightMm = HeightMm,
            Layout = CurrentLayout(),
        };
        var requests = Items.Select(i => i.ToRequest()).ToList();
        LabelSheet? sheet = null;
        await RunAsync(async ct => sheet = await _labels.BuildAsync(template, requests, ct).ConfigureAwait(true), "Подготовка на етикетите")
            .ConfigureAwait(true);
        return sheet;
    }

    private void WarnAboutBarcodes(LabelSheet sheet)
    {
        var failed = sheet.Labels.Where(l => l.BarcodeError is not null).Select(l => l.ProductCode).Distinct(StringComparer.Ordinal).ToList();
        if (failed.Count > 0)
        {
            Services.Dialogs.ShowWarning(
                $"За {failed.Count} артикула баркодът не може да се кодира и етикетите са без баркод: {string.Join(", ", failed.Take(10))}"
                + (failed.Count > 10 ? "…" : ".") + " Изберете „Code 128“ или добавете баркод на артикула.");
        }
    }

    private LabelLayout CurrentLayout() => new()
    {
        ShowCode = ShowCode,
        ShowName = ShowName,
        ShowPrice = ShowPrice,
        ShowBatch = ShowBatch,
        ShowExpiry = ShowExpiry,
        Barcode = SelectedBarcode?.Value ?? BarcodeSymbology.Auto,
        FontSize = FontSize,
        SheetColumns = SheetColumns,
        SheetRows = SheetRows,
        SheetMarginMm = SheetMarginMm,
    };

    private void FillEditor(LabelTemplateDto template)
    {
        TemplateName = template.Name;
        WidthMm = template.WidthMm;
        HeightMm = template.HeightMm;
        ShowCode = template.Layout.ShowCode;
        ShowName = template.Layout.ShowName;
        ShowPrice = template.Layout.ShowPrice;
        ShowBatch = template.Layout.ShowBatch;
        ShowExpiry = template.Layout.ShowExpiry;
        SelectedBarcode = BarcodeTypes.FirstOrDefault(b => b.Value == template.Layout.Barcode) ?? BarcodeTypes[0];
        FontSize = template.Layout.FontSize;
        SheetColumns = template.Layout.SheetColumns;
        SheetRows = template.Layout.SheetRows;
        SheetMarginMm = template.Layout.SheetMarginMm;
        IsDefault = template.IsDefault;
    }

    private async Task LoadTemplatesAsync(long? selectId, CancellationToken cancellationToken)
    {
        IReadOnlyList<LabelTemplateDto> templates = await _labels.GetTemplatesAsync(cancellationToken).ConfigureAwait(true);
        Templates.Clear();
        foreach (LabelTemplateDto template in templates)
        {
            Templates.Add(template);
        }

        SelectedTemplate = Templates.FirstOrDefault(t => t.Id == selectId) ?? Templates.FirstOrDefault(t => t.IsDefault) ?? Templates.FirstOrDefault();
    }

    private void AddRow(LabelItemRow row)
    {
        row.PropertyChanged += OnItemChanged;
        Items.Add(row);
    }

    private void OnItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LabelItemRow.Copies))
        {
            OnPropertyChanged(nameof(TotalLabels));
        }
    }
}
