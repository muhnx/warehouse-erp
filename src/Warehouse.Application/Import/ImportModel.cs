using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Warehouse.Application.Reports;

namespace Warehouse.Application.Import;

/// <summary>Вид на импортираните данни.</summary>
public enum ImportKind
{
    Categories = 1,
    Products = 2,
    Partners = 3,
    OpeningStock = 4,
    Prices = 5,
    Barcodes = 6,
}

/// <summary>Поле, към което се съпоставя колона от файла.</summary>
public sealed class ImportField
{
    public ImportField(string key, string header, bool required, string description, params string[] aliases)
    {
        Key = key;
        Header = header;
        Required = required;
        Description = description;
        Aliases = aliases;
    }

    public string Key { get; }

    public string Header { get; }

    public bool Required { get; }

    public string Description { get; }

    /// <summary>Други често срещани заглавия на колоната, по които полето се разпознава автоматично.</summary>
    public IReadOnlyList<string> Aliases { get; }

    public string DisplayName => Required ? Header + " *" : Header;
}

/// <summary>Допълнителни настройки на импорта.</summary>
public sealed record ImportOptions
{
    /// <summary>Складът за началните наличности.</summary>
    public long? WarehouseId { get; init; }

    /// <summary>Дата на документа за началните наличности; по подразбиране днешната.</summary>
    public DateOnly? DocumentDate { get; init; }

    /// <summary>
    /// Пропускане на редовете с грешки и импорт на останалите. Без тази настройка всяка грешка спира импорта.
    /// Критичните грешки (липсващо задължително поле, грешка при запис) винаги спират импорта без частичен запис.
    /// </summary>
    public bool SkipInvalidRows { get; init; }
}

/// <summary>Заявка за проверка или импорт: данни, съпоставяне поле → индекс на колона и настройки.</summary>
public sealed record ImportRequest(ImportKind Kind, TabularData Data, IReadOnlyDictionary<string, int> Mapping, ImportOptions Options);

/// <summary>Грешка в ред от файла. Ред 0 означава критична грешка, която не е свързана с конкретен ред.</summary>
public sealed record ImportRowError(int RowNumber, string? Field, string Message)
{
    public bool IsCritical => RowNumber == 0;

    public string RowText => IsCritical ? "—" : RowNumber.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Резултат от проверката преди импорта.</summary>
public sealed record ImportCheckResult(int TotalRows, int ValidRows, IReadOnlyList<ImportRowError> Errors, bool SkipInvalidRows)
{
    public bool HasCriticalErrors => Errors.Any(e => e.IsCritical);

    public int InvalidRows => TotalRows - ValidRows;

    /// <summary>Импортът е възможен без критични грешки и с поне един валиден ред; грешни редове се допускат само при пропускане.</summary>
    public bool CanImport => !HasCriticalErrors && ValidRows > 0 && (SkipInvalidRows || InvalidRows == 0);
}

/// <summary>Резултат от импорта с отчет по редове, който може да се отпечата или експортира.</summary>
public sealed record ImportResult(
    ImportKind Kind,
    bool Imported,
    int TotalRows,
    int Created,
    int Updated,
    int Skipped,
    IReadOnlyList<ImportRowError> Errors,
    string? DocumentNumber,
    ReportTable Report)
{
    public string Summary => Imported
        ? $"Импортирани: {Created} нови, {Updated} обновени, {Skipped} пропуснати от общо {TotalRows} реда."
          + (DocumentNumber is null ? string.Empty : $" Документ за начални наличности: {DocumentNumber}.")
        : $"Импортът е отказан: {Errors.Count} грешки. Нищо не е записано.";
}

/// <summary>Описание на полетата по вид импорт.</summary>
public static class ImportKinds
{
    public const string Code = "code";
    public const string Name = "name";
    public const string Parent = "parent";
    public const string Description = "description";
    public const string ShortName = "shortName";
    public const string Unit = "unit";
    public const string Category = "category";
    public const string CatalogNumber = "catalogNumber";
    public const string Manufacturer = "manufacturer";
    public const string Supplier = "supplier";
    public const string TaxGroup = "taxGroup";
    public const string PurchasePrice = "purchasePrice";
    public const string SalePrice = "salePrice";
    public const string MinQuantity = "minQuantity";
    public const string MaxQuantity = "maxQuantity";
    public const string ReorderPoint = "reorderPoint";
    public const string Barcode = "barcode";
    public const string TracksBatches = "tracksBatches";
    public const string TracksExpiry = "tracksExpiry";
    public const string TracksSerials = "tracksSerials";
    public const string PartnerType = "partnerType";
    public const string Role = "role";
    public const string Eik = "eik";
    public const string VatNumber = "vat";
    public const string Address = "address";
    public const string City = "city";
    public const string ContactPerson = "contact";
    public const string Phone = "phone";
    public const string Email = "email";
    public const string BankName = "bank";
    public const string Iban = "iban";
    public const string Bic = "bic";
    public const string Notes = "notes";
    public const string Quantity = "quantity";
    public const string UnitCost = "unitCost";
    public const string Location = "location";
    public const string BatchNumber = "batch";
    public const string ExpiryDate = "expiry";
    public const string Serial = "serial";
    public const string Reason = "reason";
    public const string IsPrimary = "primary";

    public static IReadOnlyList<ImportKind> All { get; } = new[]
    {
        ImportKind.Categories, ImportKind.Products, ImportKind.Partners, ImportKind.OpeningStock, ImportKind.Prices, ImportKind.Barcodes,
    };

    public static string Title(ImportKind kind) => kind switch
    {
        ImportKind.Categories => "Категории",
        ImportKind.Products => "Артикули",
        ImportKind.Partners => "Контрагенти",
        ImportKind.OpeningStock => "Начални наличности",
        ImportKind.Prices => "Цени",
        ImportKind.Barcodes => "Баркодове",
        _ => kind.ToString(),
    };

    public static string Hint(ImportKind kind) => kind switch
    {
        ImportKind.Categories => "Създава нови категории. Родителят се посочва с име или път „Родител / Дете“ и може да е ред от същия файл.",
        ImportKind.Products => "Създава нови артикули. Мерната единица се посочва с код (напр. „бр“), категорията с име или път, доставчикът с код.",
        ImportKind.Partners => "Създава нови контрагенти. Вид: „юридическо“ или „физическо“ лице; роля: „доставчик“, „клиент“ или „доставчик и клиент“.",
        ImportKind.OpeningStock => "Заприхождава началните наличности в избрания склад с един приключен документ „Вътрешно заприхождаване“.",
        ImportKind.Prices => "Променя доставната и/или продажната цена на съществуващи артикули и записва историята на цените.",
        ImportKind.Barcodes => "Добавя баркодове към съществуващи артикули.",
        _ => string.Empty,
    };

    public static IReadOnlyList<ImportField> Fields(ImportKind kind) => kind switch
    {
        ImportKind.Categories => new[]
        {
            new ImportField(Name, "Наименование", true, "Име на категорията", "категория", "name", "category"),
            new ImportField(Parent, "Родителска категория", false, "Име или път на родителската категория", "родител", "parent"),
            new ImportField(Description, "Описание", false, "Описание", "description"),
        },
        ImportKind.Products => new[]
        {
            new ImportField(Code, "Код", false, "Уникален код на артикула; празно – автоматичен код", "код на артикул", "артикул", "code", "sku"),
            new ImportField(Name, "Наименование", true, "Наименование", "име", "name"),
            new ImportField(Unit, "Мерна единица", true, "Код на основната мерна единица", "мярка", "м.ед.", "ме", "unit", "uom"),
            new ImportField(Category, "Категория", false, "Име или път на категорията", "група", "category"),
            new ImportField(ShortName, "Кратко наименование", false, "Кратко наименование", "кратко име"),
            new ImportField(Description, "Описание", false, "Описание", "description"),
            new ImportField(CatalogNumber, "Каталожен номер", false, "Каталожен номер", "кат. номер", "catalog number"),
            new ImportField(Manufacturer, "Производител", false, "Производител", "марка", "manufacturer", "brand"),
            new ImportField(Supplier, "Доставчик", false, "Код на доставчика по подразбиране", "код на доставчик", "supplier"),
            new ImportField(TaxGroup, "Данъчна група", false, "Код на данъчната група", "ддс група", "tax"),
            new ImportField(PurchasePrice, "Доставна цена", false, "Доставна цена без ДДС", "покупна цена", "цена доставна", "cost", "purchase price"),
            new ImportField(SalePrice, "Продажна цена", false, "Продажна цена без ДДС", "цена", "цена продажна", "price", "sale price"),
            new ImportField(MinQuantity, "Минимално количество", false, "Минимално количество", "минимум", "min"),
            new ImportField(MaxQuantity, "Максимално количество", false, "Максимално количество", "максимум", "max"),
            new ImportField(ReorderPoint, "Точка за презареждане", false, "Количество, при което се предлага доставка", "точка на поръчка", "reorder point"),
            new ImportField(Barcode, "Баркод", false, "Основен баркод", "ean", "barcode"),
            new ImportField(TracksBatches, "Партиди", false, "Проследяване по партиди (да/не)", "по партиди", "batches"),
            new ImportField(TracksExpiry, "Срок на годност", false, "Проследяване по срок на годност (да/не)", "по срок", "expiry"),
            new ImportField(TracksSerials, "Серийни номера", false, "Проследяване по серийни номера (да/не)", "по серийни номера", "serials"),
        },
        ImportKind.Partners => new[]
        {
            new ImportField(Code, "Код", false, "Уникален код на контрагента; празно – автоматичен код", "код на контрагент", "code"),
            new ImportField(Name, "Наименование", true, "Наименование", "име", "фирма", "name"),
            new ImportField(PartnerType, "Вид", false, "Юридическо или физическо лице", "вид лице", "тип", "type"),
            new ImportField(Role, "Роля", false, "Доставчик, клиент или доставчик и клиент", "роли", "role"),
            new ImportField(Eik, "ЕИК", false, "ЕИК/Булстат", "булстат", "eik"),
            new ImportField(VatNumber, "ДДС номер", false, "ДДС номер", "ин по ддс", "vat"),
            new ImportField(Address, "Адрес", false, "Адрес", "address"),
            new ImportField(City, "Град", false, "Населено място", "населено място", "city"),
            new ImportField(ContactPerson, "Лице за контакт", false, "Лице за контакт", "мол", "contact"),
            new ImportField(Phone, "Телефон", false, "Телефон", "тел.", "phone"),
            new ImportField(Email, "Електронна поща", false, "Електронна поща", "email", "e-mail", "имейл"),
            new ImportField(BankName, "Банка", false, "Банка", "bank"),
            new ImportField(Iban, "IBAN", false, "IBAN", "сметка"),
            new ImportField(Bic, "BIC", false, "BIC", "bic"),
            new ImportField(Notes, "Бележки", false, "Бележки", "notes"),
        },
        ImportKind.OpeningStock => new[]
        {
            new ImportField(Code, "Код на артикул", true, "Код на съществуващ артикул", "код", "артикул", "code", "sku"),
            new ImportField(Quantity, "Количество", true, "Количество в основната мерна единица", "наличност", "кол.", "quantity", "qty"),
            new ImportField(UnitCost, "Единична цена", false, "Доставна цена за единица; по подразбиране доставната цена на артикула", "доставна цена", "цена", "cost"),
            new ImportField(Location, "Складово място", false, "Пълен код на складовото място в избрания склад", "място", "location"),
            new ImportField(BatchNumber, "Партида", false, "Номер на партида", "партиден номер", "batch", "lot"),
            new ImportField(ExpiryDate, "Срок на годност", false, "Дата на изтичане", "годен до", "expiry"),
            new ImportField(Serial, "Сериен номер", false, "Сериен номер (количество 1)", "сериен", "serial"),
        },
        ImportKind.Prices => new[]
        {
            new ImportField(Code, "Код на артикул", true, "Код на съществуващ артикул", "код", "артикул", "code", "sku"),
            new ImportField(PurchasePrice, "Доставна цена", false, "Нова доставна цена; празно – без промяна", "покупна цена", "cost", "purchase price"),
            new ImportField(SalePrice, "Продажна цена", false, "Нова продажна цена; празно – без промяна", "цена", "price", "sale price"),
            new ImportField(Reason, "Причина", false, "Причина за промяната", "основание", "reason"),
        },
        ImportKind.Barcodes => new[]
        {
            new ImportField(Code, "Код на артикул", true, "Код на съществуващ артикул", "код", "артикул", "code", "sku"),
            new ImportField(Barcode, "Баркод", true, "Баркод", "ean", "barcode"),
            new ImportField(Unit, "Мерна единица", false, "Код на допълнителна мерна единица на артикула (напр. кашон)", "мярка", "unit"),
            new ImportField(IsPrimary, "Основен", false, "Основен баркод (да/не)", "основен баркод", "primary"),
        },
        _ => Array.Empty<ImportField>(),
    };

    /// <summary>Предлага съпоставяне по заглавията на колоните: точно име на полето, ключ или познат синоним.</summary>
    public static Dictionary<string, int> SuggestMapping(ImportKind kind, IReadOnlyList<string> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        var normalizedHeaders = headers.Select(Normalize).ToList();
        var mapping = new Dictionary<string, int>(StringComparer.Ordinal);
        var used = new HashSet<int>();
        foreach (ImportField field in Fields(kind))
        {
            var candidates = new[] { field.Header, field.Key }.Concat(field.Aliases).Select(Normalize).ToList();
            for (int i = 0; i < normalizedHeaders.Count; i++)
            {
                if (!used.Contains(i) && candidates.Contains(normalizedHeaders[i], StringComparer.Ordinal))
                {
                    mapping[field.Key] = i;
                    used.Add(i);
                    break;
                }
            }
        }

        return mapping;
    }

    private static string Normalize(string? text) =>
        new string((text ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
}

/// <summary>Разчитане на стойности от импортирани файлове (числа с точка или запетая, „да/не“, дати).</summary>
public static class ImportValues
{
    private static readonly string[] DateFormats =
    {
        "yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm:ss", "dd.MM.yyyy HH:mm:ss",
    };

    /// <summary>Число: допуска интервали за хилядите, запетая или точка за десетичен знак.</summary>
    public static bool TryDecimal(string text, out decimal value)
    {
        ArgumentNullException.ThrowIfNull(text);
        string cleaned = new string(text.Where(c => !char.IsWhiteSpace(c) && c != ' ').ToArray());
        int comma = cleaned.LastIndexOf(',');
        int dot = cleaned.LastIndexOf('.');
        if (comma >= 0 && dot >= 0)
        {
            // Последният знак е десетичният, другият е разделител за хилядите.
            cleaned = comma > dot
                ? cleaned.Replace(".", string.Empty, StringComparison.Ordinal).Replace(',', '.')
                : cleaned.Replace(",", string.Empty, StringComparison.Ordinal);
        }
        else if (comma >= 0)
        {
            cleaned = cleaned.Replace(',', '.');
        }

        return decimal.TryParse(cleaned, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out value);
    }

    public static bool TryBool(string text, out bool value)
    {
        ArgumentNullException.ThrowIfNull(text);
        switch (text.Trim().ToUpperInvariant())
        {
            case "ДА":
            case "Д":
            case "YES":
            case "Y":
            case "TRUE":
            case "1":
            case "X":
            case "✓":
                value = true;
                return true;
            case "НЕ":
            case "Н":
            case "NO":
            case "N":
            case "FALSE":
            case "0":
            case "-":
                value = false;
                return true;
            default:
                value = false;
                return false;
        }
    }

    public static bool TryDate(string text, out DateOnly value)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (DateTime.TryParseExact(text.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsed))
        {
            value = DateOnly.FromDateTime(parsed);
            return true;
        }

        value = default;
        return false;
    }
}
