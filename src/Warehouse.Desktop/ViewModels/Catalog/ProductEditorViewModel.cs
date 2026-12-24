using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Catalog;
using Warehouse.Application.Common;
using Warehouse.Application.Partners;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using Warehouse.Domain.Catalog;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels.Catalog;

/// <summary>
/// Карта на артикул: основни данни, цени, допълнителни мерни единици и баркодове.
/// Новият артикул се записва първо; мерните единици и баркодовете се добавят след това в същия прозорец.
/// </summary>
public sealed partial class ProductEditorViewModel : DialogViewModelBase, ILoadable
{
    private readonly IProductService _products;
    private readonly ICatalogReferenceService _references;
    private readonly IPartnerService _partners;
    private long? _productId;
    private long _version;
    private string _code = string.Empty;
    private string _codePlaceholder = string.Empty;
    private string _initialBarcode = string.Empty;
    private string _barcodePlaceholder = "по желание – сканирайте или въведете";
    private string _name = string.Empty;
    private string? _shortName;
    private string? _description;
    private string? _catalogNumber;
    private string? _manufacturer;
    private string? _imagePath;
    private ChoiceItem<long?>? _selectedCategory;
    private UnitOfMeasureDto? _selectedBaseUnit;
    private ChoiceItem<long?>? _selectedTaxGroup;
    private ChoiceItem<long?>? _selectedSupplier;
    private decimal _minQuantity;
    private decimal? _maxQuantity;
    private decimal _reorderPoint;
    private bool _tracksBatches;
    private bool _tracksSerialNumbers;
    private bool _tracksExpiry;
    private decimal _purchasePrice;
    private decimal _salePrice;
    private bool _canSeePurchasePrice = true;
    private bool _canSeeSalePrice = true;
    private string? _priceChangeReason;
    private bool _isActive = true;
    private bool _hasMovements;
    private DateTime? _createdAtUtc;
    private DateTime? _modifiedAtUtc;
    private UnitOfMeasureDto? _newUnit;
    private decimal _newUnitFactor = 1m;
    private bool _newUnitDefaultForPurchase;
    private bool _newUnitDefaultForSale;
    private string _newBarcode = string.Empty;
    private ChoiceItem<long?>? _newBarcodeUnit;
    private bool _newBarcodeIsPrimary;

    public ProductEditorViewModel(ViewModelServices services, IProductService products, ICatalogReferenceService references, IPartnerService partners)
        : base(services)
    {
        _products = products;
        _references = references;
        _partners = partners;
    }

    public override string Title => IsExisting ? $"Артикул {Code}" : "Нов артикул";

    public override double PreferredWidth => 880;

    public override double PreferredHeight => 680;

    /// <summary>Задава се преди отваряне: null за нов артикул.</summary>
    public long? ProductId
    {
        get => _productId;
        set
        {
            if (SetProperty(ref _productId, value))
            {
                OnPropertyChanged(nameof(IsExisting));
                OnPropertyChanged(nameof(Title));
            }
        }
    }

    public bool IsExisting => ProductId is not null;

    /// <summary>Има поне един успешен запис – списъкът трябва да се презареди.</summary>
    public bool WasSaved { get; private set; }

    public ObservableCollection<ChoiceItem<long?>> Categories { get; } = new();

    public ObservableCollection<UnitOfMeasureDto> AllUnits { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> TaxGroups { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> Suppliers { get; } = new();

    public ObservableCollection<ProductUnitDto> ProductUnits { get; } = new();

    public ObservableCollection<ProductBarcodeView> Barcodes { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> BarcodeUnits { get; } = new();

    public bool CanEdit => Can(Code(Resources.Products, Operations.Edit));

    public bool CanManageBarcodes => Can(Code(Resources.Products, Operations.ManageBarcodes)) || CanEdit;

    public string Code
    {
        get => _code;
        set => SetAndValidate(ref _code, value);
    }

    /// <summary>Сивата подсказка в празното поле „Код“, например „Автоматично: ART-00012“.</summary>
    public string CodePlaceholder
    {
        get => _codePlaceholder;
        private set => SetProperty(ref _codePlaceholder, value);
    }

    /// <summary>Баркод, въведен още при създаването на артикула (по желание). Записва се като основен баркод.</summary>
    public string InitialBarcode
    {
        get => _initialBarcode;
        set => SetProperty(ref _initialBarcode, value);
    }

    /// <summary>Сивата подсказка в празното поле „Баркод“, например „Автоматично: 2000000000015“.</summary>
    public string BarcodePlaceholder
    {
        get => _barcodePlaceholder;
        private set => SetProperty(ref _barcodePlaceholder, value);
    }

    public string Name
    {
        get => _name;
        set => SetAndValidate(ref _name, value);
    }

    public string? ShortName
    {
        get => _shortName;
        set => SetAndValidate(ref _shortName, value);
    }

    public string? Description
    {
        get => _description;
        set => SetProperty(ref _description, value);
    }

    public string? CatalogNumber
    {
        get => _catalogNumber;
        set => SetProperty(ref _catalogNumber, value);
    }

    public string? Manufacturer
    {
        get => _manufacturer;
        set => SetProperty(ref _manufacturer, value);
    }

    public string? ImagePath
    {
        get => _imagePath;
        set => SetProperty(ref _imagePath, value);
    }

    public ChoiceItem<long?>? SelectedCategory
    {
        get => _selectedCategory;
        set => SetProperty(ref _selectedCategory, value);
    }

    public UnitOfMeasureDto? SelectedBaseUnit
    {
        get => _selectedBaseUnit;
        set => SetAndValidate(ref _selectedBaseUnit, value);
    }

    public ChoiceItem<long?>? SelectedTaxGroup
    {
        get => _selectedTaxGroup;
        set => SetProperty(ref _selectedTaxGroup, value);
    }

    public ChoiceItem<long?>? SelectedSupplier
    {
        get => _selectedSupplier;
        set => SetProperty(ref _selectedSupplier, value);
    }

    public decimal MinQuantity
    {
        get => _minQuantity;
        set => SetAndValidate(ref _minQuantity, value);
    }

    public decimal? MaxQuantity
    {
        get => _maxQuantity;
        set => SetAndValidate(ref _maxQuantity, value);
    }

    public decimal ReorderPoint
    {
        get => _reorderPoint;
        set => SetAndValidate(ref _reorderPoint, value);
    }

    public bool TracksBatches
    {
        get => _tracksBatches;
        set
        {
            if (SetProperty(ref _tracksBatches, value) && !value)
            {
                TracksExpiry = false;
            }
        }
    }

    public bool TracksSerialNumbers
    {
        get => _tracksSerialNumbers;
        set => SetAndValidate(ref _tracksSerialNumbers, value);
    }

    public bool TracksExpiry
    {
        get => _tracksExpiry;
        set
        {
            if (SetProperty(ref _tracksExpiry, value) && value)
            {
                TracksBatches = true;
            }
        }
    }

    public decimal PurchasePrice
    {
        get => _purchasePrice;
        set => SetAndValidate(ref _purchasePrice, value);
    }

    public decimal SalePrice
    {
        get => _salePrice;
        set => SetAndValidate(ref _salePrice, value);
    }

    public bool CanSeePurchasePrice
    {
        get => _canSeePurchasePrice;
        private set => SetProperty(ref _canSeePurchasePrice, value);
    }

    public bool CanSeeSalePrice
    {
        get => _canSeeSalePrice;
        private set => SetProperty(ref _canSeeSalePrice, value);
    }

    public string? PriceChangeReason
    {
        get => _priceChangeReason;
        set => SetProperty(ref _priceChangeReason, value);
    }

    public bool IsActive
    {
        get => _isActive;
        private set => SetProperty(ref _isActive, value);
    }

    /// <summary>След първото движение основната мерна единица и проследяването не се променят.</summary>
    public bool HasMovements
    {
        get => _hasMovements;
        private set
        {
            if (SetProperty(ref _hasMovements, value))
            {
                OnPropertyChanged(nameof(CanChangeTracking));
            }
        }
    }

    public bool CanChangeTracking => !HasMovements && CanEdit;

    public DateTime? CreatedAtUtc
    {
        get => _createdAtUtc;
        private set => SetProperty(ref _createdAtUtc, value);
    }

    public DateTime? ModifiedAtUtc
    {
        get => _modifiedAtUtc;
        private set => SetProperty(ref _modifiedAtUtc, value);
    }

    public UnitOfMeasureDto? NewUnit
    {
        get => _newUnit;
        set
        {
            if (SetProperty(ref _newUnit, value))
            {
                AddUnitCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public decimal NewUnitFactor
    {
        get => _newUnitFactor;
        set
        {
            if (SetProperty(ref _newUnitFactor, value))
            {
                Require(value <= 0, nameof(NewUnitFactor), "Коефициентът трябва да е по-голям от нула.");
                AddUnitCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool NewUnitDefaultForPurchase
    {
        get => _newUnitDefaultForPurchase;
        set => SetProperty(ref _newUnitDefaultForPurchase, value);
    }

    public bool NewUnitDefaultForSale
    {
        get => _newUnitDefaultForSale;
        set => SetProperty(ref _newUnitDefaultForSale, value);
    }

    public string NewBarcode
    {
        get => _newBarcode;
        set
        {
            if (SetProperty(ref _newBarcode, value))
            {
                AddBarcodeCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public ChoiceItem<long?>? NewBarcodeUnit
    {
        get => _newBarcodeUnit;
        set => SetProperty(ref _newBarcodeUnit, value);
    }

    public bool NewBarcodeIsPrimary
    {
        get => _newBarcodeIsPrimary;
        set => SetProperty(ref _newBarcodeIsPrimary, value);
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanManageBarcodes));
        OnPropertyChanged(nameof(CanChangeTracking));
        CanSeePurchasePrice = Can(Code(Resources.Reports, Operations.ViewCost));
        CanSeeSalePrice = Can(Code(Resources.Reports, Operations.ViewSalePrice));

        IReadOnlyList<CategoryDto> categories = await _references.GetCategoriesAsync(includeInactive: false, cancellationToken).ConfigureAwait(true);
        Categories.Clear();
        Categories.Add(new ChoiceItem<long?>(null, "(без категория)"));
        foreach (CategoryDto category in CategoryTree.Flatten(categories))
        {
            Categories.Add(new ChoiceItem<long?>(category.Id, CategoryTree.IndentedName(category, categories)));
        }

        AllUnits.Clear();
        foreach (UnitOfMeasureDto unit in await _references.GetUnitsAsync(includeInactive: false, cancellationToken).ConfigureAwait(true))
        {
            AllUnits.Add(unit);
        }

        TaxGroups.Clear();
        TaxGroups.Add(new ChoiceItem<long?>(null, "(по подразбиране)"));
        foreach (TaxGroupDto group in await _references.GetTaxGroupsAsync(cancellationToken).ConfigureAwait(true))
        {
            TaxGroups.Add(new ChoiceItem<long?>(group.Id, $"{group.Code} – {group.Name}"));
        }

        Suppliers.Clear();
        Suppliers.Add(new ChoiceItem<long?>(null, "(няма)"));
        PagedResult<PartnerListItemDto> suppliers = await _partners.SearchAsync(new PartnerSearch(IsSupplier: true), new PageRequest(0, 500), cancellationToken)
            .ConfigureAwait(true);
        foreach (PartnerListItemDto supplier in suppliers.Items)
        {
            Suppliers.Add(new ChoiceItem<long?>(supplier.Id, $"{supplier.Code} – {supplier.Name}"));
        }

        if (ProductId is long id)
        {
            await LoadProductAsync(id, cancellationToken).ConfigureAwait(true);
        }
        else
        {
            SelectedCategory = Categories[0];
            SelectedTaxGroup = TaxGroups[0];
            SelectedSupplier = Suppliers[0];
            SelectedBaseUnit = AllUnits.FirstOrDefault(u => u.Code == "бр") ?? AllUnits.FirstOrDefault();
            string nextCode = await _products.SuggestCodeAsync(cancellationToken).ConfigureAwait(true);
            CodePlaceholder = $"Автоматично: {nextCode}";
            if (await _products.SuggestBarcodeAsync(cancellationToken).ConfigureAwait(true) is string nextBarcode)
            {
                BarcodePlaceholder = $"Автоматично: {nextBarcode} (или сканирайте)";
            }
        }

        ValidateAll();
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        ValidateAll();
        if (HasErrors)
        {
            Services.Dialogs.ShowWarning(FirstError ?? "Проверете въведените данни.");
            return;
        }

        ProductEditModel model = BuildModel();
        bool isNew = ProductId is null;
        bool saved;
        if (ProductId is long id)
        {
            saved = await RunAsync(ct => _products.UpdateAsync(id, _version, model, ct), "Запис на артикул").ConfigureAwait(true);
        }
        else
        {
            long newId = 0;
            await RunAsync(
                    // Въведеният баркод се записва заедно с артикула; празен баркод се генерира автоматично (ако е включено).
                    async ct => newId = await _products.CreateAsync(model with { Barcode = Blank(InitialBarcode) }, PurchasePrice, SalePrice, ct)
                        .ConfigureAwait(true),
                    "Създаване на артикул")
                .ConfigureAwait(true);
            saved = newId != 0;
            if (saved)
            {
                ProductId = newId;
                InitialBarcode = string.Empty;
                CodePlaceholder = string.Empty;
                BarcodePlaceholder = string.Empty;
            }
        }

        if (!saved)
        {
            return;
        }

        WasSaved = true;
        await RunAsync(ct => LoadProductAsync(ProductId!.Value, ct), Title).ConfigureAwait(true);
        Services.Dialogs.ShowInformation(isNew
            ? (Barcodes.Count > 0
                ? $"Артикулът е записан с код {Code} и баркод {Barcodes[0].Code}. Ако е нужно, добавете още баркодове и мерни единици в съседните раздели."
                : $"Артикулът е записан с код {Code}. Ако е нужно, добавете баркодове и мерни единици в съседните раздели.")
            : "Артикулът е записан.");
    }

    [RelayCommand]
    private async Task ChangePricesAsync()
    {
        if (ProductId is not long id)
        {
            return;
        }

        if (PurchasePrice < 0 || SalePrice < 0)
        {
            Services.Dialogs.ShowWarning("Цените не могат да са отрицателни.");
            return;
        }

        if (await RunAsync(ct => _products.ChangePricesAsync(id, _version, PurchasePrice, SalePrice, PriceChangeReason, ct), "Промяна на цени").ConfigureAwait(true))
        {
            WasSaved = true;
            PriceChangeReason = null;
            await RunAsync(ct => LoadProductAsync(id, ct), Title).ConfigureAwait(true);
            Services.Dialogs.ShowInformation("Цените са променени. Старите стойности са запазени в ценовата история.");
        }
    }

    [RelayCommand]
    private void PickImage()
    {
        string? path = Services.Dialogs.OpenFile("Снимка на артикула", "Изображения|*.png;*.jpg;*.jpeg;*.bmp;*.gif|Всички файлове|*.*");
        if (path is not null)
        {
            ImagePath = path;
        }
    }

    private bool CanAddUnit() => NewUnit is not null && NewUnitFactor > 0;

    [RelayCommand(CanExecute = nameof(CanAddUnit))]
    private async Task AddUnitAsync()
    {
        if (ProductId is not long id || NewUnit is null)
        {
            return;
        }

        if (await RunAsync(ct => _products.AddUnitAsync(id, NewUnit.Id, NewUnitFactor, NewUnitDefaultForPurchase, NewUnitDefaultForSale, ct), "Добавяне на мерна единица")
            .ConfigureAwait(true))
        {
            WasSaved = true;
            NewUnit = null;
            NewUnitFactor = 1m;
            NewUnitDefaultForPurchase = false;
            NewUnitDefaultForSale = false;
            await RunAsync(ct => LoadProductAsync(id, ct), Title).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task RemoveUnitAsync(ProductUnitDto? unit)
    {
        if (ProductId is not long id || unit is null || !Services.Dialogs.Confirm($"Да премахна ли мерната единица „{unit.UnitCode}“ от артикула?"))
        {
            return;
        }

        if (await RunAsync(ct => _products.RemoveUnitAsync(id, unit.UnitId, ct), "Премахване на мерна единица").ConfigureAwait(true))
        {
            WasSaved = true;
            await RunAsync(ct => LoadProductAsync(id, ct), Title).ConfigureAwait(true);
        }
    }

    /// <summary>Добавя автоматичен вътрешен EAN-13 баркод (за артикули, създадени без баркод).</summary>
    [RelayCommand]
    private async Task GenerateBarcodeAsync()
    {
        if (ProductId is not long id)
        {
            return;
        }

        if (await RunAsync(ct => _products.GenerateBarcodeAsync(id, ct), "Генериране на баркод").ConfigureAwait(true))
        {
            WasSaved = true;
            await RunAsync(ct => LoadProductAsync(id, ct), Title).ConfigureAwait(true);
        }
    }

    private bool CanAddBarcode() => !string.IsNullOrWhiteSpace(NewBarcode);

    [RelayCommand(CanExecute = nameof(CanAddBarcode))]
    private async Task AddBarcodeAsync()
    {
        if (ProductId is not long id)
        {
            return;
        }

        string code = NewBarcode.Trim();
        if (await RunAsync(ct => _products.AddBarcodeAsync(id, code, NewBarcodeUnit?.Value, NewBarcodeIsPrimary || Barcodes.Count == 0, ct), "Добавяне на баркод")
            .ConfigureAwait(true))
        {
            WasSaved = true;
            NewBarcode = string.Empty;
            NewBarcodeIsPrimary = false;
            await RunAsync(ct => LoadProductAsync(id, ct), Title).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task RemoveBarcodeAsync(ProductBarcodeView? barcode)
    {
        if (ProductId is not long id || barcode is null || !Services.Dialogs.Confirm($"Да премахна ли баркод {barcode.Code}?"))
        {
            return;
        }

        if (await RunAsync(ct => _products.RemoveBarcodeAsync(id, barcode.Code, ct), "Премахване на баркод").ConfigureAwait(true))
        {
            WasSaved = true;
            await RunAsync(ct => LoadProductAsync(id, ct), Title).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task SetPrimaryBarcodeAsync(ProductBarcodeView? barcode)
    {
        if (ProductId is not long id || barcode is null || barcode.IsPrimary)
        {
            return;
        }

        if (await RunAsync(ct => _products.SetPrimaryBarcodeAsync(id, barcode.Code, ct), "Основен баркод").ConfigureAwait(true))
        {
            WasSaved = true;
            await RunAsync(ct => LoadProductAsync(id, ct), Title).ConfigureAwait(true);
        }
    }

    private async Task LoadProductAsync(long id, CancellationToken cancellationToken)
    {
        ProductDetailsDto details = await _products.GetAsync(id, cancellationToken).ConfigureAwait(true);
        ProductEditModel data = details.Data;
        _version = details.Version;
        Code = data.Code;
        Name = data.Name;
        ShortName = data.ShortName;
        Description = data.Description;
        CatalogNumber = data.CatalogNumber;
        Manufacturer = data.Manufacturer;
        ImagePath = data.ImagePath;
        SelectedCategory = Categories.FirstOrDefault(c => c.Value == data.CategoryId) ?? Categories[0];
        SelectedBaseUnit = AllUnits.FirstOrDefault(u => u.Id == data.BaseUnitId);
        SelectedTaxGroup = TaxGroups.FirstOrDefault(t => t.Value == data.TaxGroupId) ?? TaxGroups[0];
        SelectedSupplier = Suppliers.FirstOrDefault(s => s.Value == data.DefaultSupplierId) ?? Suppliers[0];
        MinQuantity = data.MinQuantity;
        MaxQuantity = data.MaxQuantity;
        ReorderPoint = data.ReorderPoint;
        _tracksBatches = data.TracksBatches;
        _tracksSerialNumbers = data.TracksSerialNumbers;
        _tracksExpiry = data.TracksExpiry;
        OnPropertyChanged(nameof(TracksBatches));
        OnPropertyChanged(nameof(TracksSerialNumbers));
        OnPropertyChanged(nameof(TracksExpiry));
        CanSeePurchasePrice = details.PurchasePrice is not null;
        CanSeeSalePrice = details.SalePrice is not null;
        PurchasePrice = details.PurchasePrice ?? 0m;
        SalePrice = details.SalePrice ?? 0m;
        IsActive = details.IsActive;
        HasMovements = details.HasMovements;
        CreatedAtUtc = details.CreatedAtUtc;
        ModifiedAtUtc = details.ModifiedAtUtc;

        ProductUnits.Clear();
        BarcodeUnits.Clear();
        BarcodeUnits.Add(new ChoiceItem<long?>(null, $"{SelectedBaseUnit?.Code ?? "основна"} (основна)"));
        foreach (ProductUnitDto unit in details.Units)
        {
            ProductUnits.Add(unit);
            BarcodeUnits.Add(new ChoiceItem<long?>(unit.ProductUnitId, string.Format(CultureInfo.CurrentCulture, "{0} (× {1:0.######})", unit.UnitCode, unit.Factor)));
        }

        NewBarcodeUnit = BarcodeUnits[0];
        Barcodes.Clear();
        foreach (ProductBarcodeDto barcode in details.Barcodes.OrderByDescending(b => b.IsPrimary).ThenBy(b => b.Code, StringComparer.Ordinal))
        {
            string unitName = BarcodeUnits.FirstOrDefault(u => u.Value == barcode.ProductUnitId)?.Name ?? string.Empty;
            Barcodes.Add(new ProductBarcodeView(barcode.Code, unitName, barcode.IsPrimary));
        }

        OnPropertyChanged(nameof(Title));
        ValidateAll();
    }

    private ProductEditModel BuildModel() => new()
    {
        Code = Code.Trim(),
        Name = Name.Trim(),
        ShortName = Blank(ShortName),
        Description = Blank(Description),
        CategoryId = SelectedCategory?.Value,
        BaseUnitId = SelectedBaseUnit!.Id,
        CatalogNumber = Blank(CatalogNumber),
        Manufacturer = Blank(Manufacturer),
        DefaultSupplierId = SelectedSupplier?.Value,
        TaxGroupId = SelectedTaxGroup?.Value,
        MinQuantity = MinQuantity,
        MaxQuantity = MaxQuantity,
        ReorderPoint = ReorderPoint,
        ImagePath = Blank(ImagePath),
        TracksBatches = TracksBatches,
        TracksSerialNumbers = TracksSerialNumbers,
        TracksExpiry = TracksExpiry,
    };

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private void ValidateAll()
    {
        // Кодът не е задължителен: празен код при нов артикул се генерира автоматично, а при редакция остава същият.
        Require(Code.Trim().Length > Product.MaxCodeLength, nameof(Code), $"Кодът е до {Product.MaxCodeLength} знака.");

        Require(string.IsNullOrWhiteSpace(Name), nameof(Name), "Въведете наименование.");
        if (!string.IsNullOrWhiteSpace(Name))
        {
            Require(Name.Trim().Length > Product.MaxNameLength, nameof(Name), $"Наименованието е до {Product.MaxNameLength} знака.");
        }

        Require(ShortName?.Trim().Length > Product.MaxShortNameLength, nameof(ShortName), $"Краткото наименование е до {Product.MaxShortNameLength} знака.");
        Require(SelectedBaseUnit is null, nameof(SelectedBaseUnit), "Изберете основна мерна единица.");
        Require(TracksSerialNumbers && SelectedBaseUnit is { DecimalPlaces: > 0 }, nameof(TracksSerialNumbers),
            "Артикул със серийни номера трябва да е в мерна единица без дробни количества (например брой).");
        Require(MinQuantity < 0, nameof(MinQuantity), "Количеството не може да е отрицателно.");
        Require(ReorderPoint < 0, nameof(ReorderPoint), "Количеството не може да е отрицателно.");
        Require(MaxQuantity is decimal max && max < MinQuantity, nameof(MaxQuantity), "Максималното количество не може да е по-малко от минималното.");
        Require(PurchasePrice < 0, nameof(PurchasePrice), "Цената не може да е отрицателна.");
        Require(SalePrice < 0, nameof(SalePrice), "Цената не може да е отрицателна.");
    }

    private void SetAndValidate<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
    {
        if (SetProperty(ref field, value, propertyName))
        {
            ValidateAll();
            if (propertyName == nameof(Code))
            {
                OnPropertyChanged(nameof(Title));
            }
        }
    }
}

/// <summary>Баркод с наименованието на мерната си единица.</summary>
public sealed record ProductBarcodeView(string Code, string UnitName, bool IsPrimary);
