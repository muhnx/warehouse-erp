using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Warehouse.Application;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Backups;
using Warehouse.Application.Catalog;
using Warehouse.Application.Documents;
using Warehouse.Application.Inventory;
using Warehouse.Application.Partners;
using Warehouse.Application.Posting;
using Warehouse.Application.Security;
using Warehouse.Application.Warehousing;
using Warehouse.Domain.Enums;
using Warehouse.Infrastructure;

// Примерни данни за снимките на екраните: малка търговска фирма с храни и инструменти.
// Всичко минава през същите услуги като в приложението, така че правилата (FEFO, наличности, журнал) важат.
// Употреба: DemoData <път до warehouse.db> <папка за архиви> [--no-backup]
// С --no-backup не се създава архив: така се получава примерната база data/warehouse-demo.db, която се предава с проекта.

string databasePath = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "demo", "warehouse.db");
string backupsFolder = args.Length > 1 ? args[1] : Path.Combine(Path.GetDirectoryName(databasePath)!, "..", "Backups");
Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);

IConfiguration configuration = new ConfigurationBuilder()
    .AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Database:Path"] = databasePath,
        ["Database:JournalMode"] = "Wal",
        ["Storage:BackupsFolder"] = backupsFolder,
        ["Storage:ImagesFolder"] = Path.Combine(Path.GetDirectoryName(databasePath)!, "..", "Images"),
        ["Storage:LogsFolder"] = Path.Combine(Path.GetTempPath(), "demo-logs"),
        ["Security:InitialAdminPassword"] = "Admin12345!",
    })
    .Build();

var services = new ServiceCollection();
services.AddLogging();
services.AddSingleton(TimeProvider.System);
services.AddSingleton<ICurrentUserContext>(new AdminContext());
services.AddApplication();
services.AddInfrastructure(configuration);
await using ServiceProvider provider = services.BuildServiceProvider();
T Get<T>() where T : notnull => provider.GetRequiredService<T>();

await Get<IDatabaseInitializer>().InitializeAsync();

var today = DateOnly.FromDateTime(DateTime.Today);
var catalog = Get<ICatalogReferenceService>();
var products = Get<IProductService>();
var partners = Get<IPartnerService>();
var warehouses = Get<IWarehouseService>();
var documents = Get<IDocumentService>();
var posting = Get<IStockPostingService>();

// --- Складове и места ---
IReadOnlyList<WarehouseDto> existing = await warehouses.GetWarehousesAsync(false);
long mainId = existing.First(w => w.Code == "MAIN").Id;
long plovdivId = await warehouses.CreateWarehouseAsync(new WarehouseEditModel(
    await warehouses.SuggestWarehouseCodeAsync(), "Склад Пловдив", "гр. Пловдив, бул. Марица 112", "Иван Димитров"));
long sofiaId = await warehouses.CreateWarehouseAsync(new WarehouseEditModel(
    await warehouses.SuggestWarehouseCodeAsync(), "Хладилен склад София", "гр. София, ул. Складова 5", "Мария Петрова"));

var locations = new Dictionary<string, long>();
foreach (var (zone, zoneName) in new[] { ("A", "Зона A – хранителни стоки"), ("B", "Зона B – инструменти"), ("C", "Зона C – опаковки") })
{
    string code = await warehouses.SuggestLocationCodeAsync(mainId, null);
    long zoneId = await warehouses.CreateLocationAsync(mainId, null, code, zoneName);
    locations[zone] = zoneId;
    for (int i = 1; i <= 2; i++)
    {
        string shelf = await warehouses.SuggestLocationCodeAsync(mainId, zoneId);
        locations[$"{zone}{i}"] = await warehouses.CreateLocationAsync(mainId, zoneId, shelf, $"Стелаж {i}");
    }
}

// --- Номенклатури ---
IReadOnlyList<UnitOfMeasureDto> units = await catalog.GetUnitsAsync(false);
long Unit(string code) => units.First(u => u.Code == code).Id;
IReadOnlyList<TaxGroupDto> taxes = await catalog.GetTaxGroupsAsync();
long vat20 = taxes.First(t => t.Code == "A").Id;
long vat9 = taxes.First(t => t.Code == "B").Id;

long foodId = await catalog.CreateCategoryAsync("Хранителни стоки", null, "Млечни продукти, напитки и пакетирани храни");
long dairyId = await catalog.CreateCategoryAsync("Млечни продукти", foodId, null);
long drinksId = await catalog.CreateCategoryAsync("Напитки", foodId, null);
long toolsId = await catalog.CreateCategoryAsync("Инструменти", null, "Електрически и ръчни инструменти");
long packId = (await catalog.GetCategoriesAsync(false)).First(c => c.Name == "Опаковки").Id;

async Task<long> Partner(string name, string eik, string city, string contact, string phone, bool supplier, bool customer) =>
    await partners.CreateAsync(new PartnerEditModel
    {
        Code = await partners.SuggestCodeAsync(),
        Type = PartnerType.LegalEntity,
        Name = name,
        Eik = eik,
        VatNumber = "BG" + eik,
        City = city,
        Address = $"гр. {city}",
        ContactPerson = contact,
        Phone = phone,
        Email = null,
        IsSupplier = supplier,
        IsCustomer = customer,
    });

long milkSupplier = await Partner("Родопа Милк ООД", "201234567", "Смолян", "Петър Стоянов", "0301 6 22 11", true, false);
long drinksSupplier = await Partner("Девин Трейд ЕООД", "202345678", "Девин", "Елена Колева", "03041 21 30", true, false);
long toolsSupplier = await Partner("Техномаркет Инструменти АД", "203456789", "София", "Николай Георгиев", "02 955 44 10", true, false);
long shopSofia = await Partner("Магазин Квартален ЕООД", "204567890", "София", "Анна Иванова", "0888 123 456", false, true);
long shopPlovdiv = await Partner("Супермаркет Тракия ООД", "205678901", "Пловдив", "Георги Тодоров", "0899 654 321", false, true);
long builder = await Partner("Строй Инвест ООД", "206789012", "Варна", "Стефан Петров", "052 600 700", true, true);

async Task<long> Product(string name, long category, string unit, long tax, decimal buy, decimal sell, decimal min,
    bool batches = false, bool expiry = false, bool serials = false, string? manufacturer = null, long? supplier = null, string? barcode = null)
{
    long id = await products.CreateAsync(new ProductEditModel
    {
        Code = await products.SuggestCodeAsync(),
        Name = name,
        CategoryId = category,
        BaseUnitId = Unit(unit),
        TaxGroupId = tax,
        MinQuantity = min,
        ReorderPoint = min,
        Manufacturer = manufacturer,
        DefaultSupplierId = supplier,
        TracksBatches = batches,
        TracksExpiry = expiry,
        TracksSerialNumbers = serials,
    }, buy, sell);
    if (barcode is not null)
    {
        await products.AddBarcodeAsync(id, Ean13(barcode), null, true);
    }

    return id;
}

long milk = await Product("Прясно мляко 3% 1 л", dairyId, "бр", vat9, 1.65m, 2.39m, 50, true, true, manufacturer: "Родопа Милк", supplier: milkSupplier, barcode: "380000100001");
long yogurt = await Product("Кисело мляко 3.6% 400 г", dairyId, "бр", vat9, 0.95m, 1.49m, 80, true, true, manufacturer: "Родопа Милк", supplier: milkSupplier, barcode: "380000100002");
long cheese = await Product("Кашкавал от краве мляко", dairyId, "кг", vat9, 14.20m, 19.90m, 10, true, true, manufacturer: "Родопа Милк", supplier: milkSupplier, barcode: "380000100003");
long water = await Product("Минерална вода 1.5 л", drinksId, "бр", vat20, 0.62m, 0.99m, 120, manufacturer: "Девин", supplier: drinksSupplier, barcode: "380000200001");
long juice = await Product("Портокалов сок 1 л", drinksId, "бр", vat20, 1.80m, 2.79m, 40, true, true, manufacturer: "Девин", supplier: drinksSupplier, barcode: "380000200002");
long drill = await Product("Ударна бормашина 750 W", toolsId, "бр", vat20, 89.00m, 139.00m, 3, serials: true, manufacturer: "Bosch", supplier: toolsSupplier, barcode: "380000300001");
long screws = await Product("Винтове за дърво 4×40 (100 бр.)", toolsId, "оп", vat20, 3.10m, 4.99m, 30, manufacturer: "Würth", supplier: toolsSupplier, barcode: "380000300002");
long gloves = await Product("Работни ръкавици", toolsId, "бр", vat20, 2.20m, 3.90m, 25, supplier: toolsSupplier, barcode: "380000300003");
long box = await Product("Кашон 40×30×30 см", packId, "бр", vat20, 0.85m, 1.40m, 100, supplier: builder, barcode: "380000400001");
long tape = await Product("Опаковъчно тиксо 48 мм", packId, "бр", vat20, 1.15m, 1.95m, 40, supplier: builder, barcode: "380000400002");

// --- Документи ---
async Task<long> Draft(DocumentHeaderModel header, params DocumentLineModel[] lines)
{
    long id = await documents.CreateDraftAsync(header);
    foreach (DocumentLineModel line in lines)
    {
        await documents.AddLineAsync(id, (await documents.GetAsync(id)).Version, line);
    }

    return id;
}

async Task<long> Post(DocumentHeaderModel header, params DocumentLineModel[] lines)
{
    long id = await Draft(header, lines);
    await posting.PostAsync(id, (await documents.GetAsync(id)).Version);
    return id;
}

DocumentHeaderModel Delivery(int daysAgo, long supplier, string invoice, long warehouse = 0) => new()
{
    Type = DocumentType.SupplierDelivery,
    DocumentDate = today.AddDays(-daysAgo),
    TargetWarehouseId = warehouse == 0 ? mainId : warehouse,
    PartnerId = supplier,
    ExternalNumber = invoice,
};

DocumentHeaderModel Sale(int daysAgo, long customer, long warehouse = 0) => new()
{
    Type = DocumentType.Sale,
    DocumentDate = today.AddDays(-daysAgo),
    SourceWarehouseId = warehouse == 0 ? mainId : warehouse,
    PartnerId = customer,
};

DocumentLineModel In(long product, decimal qty, decimal price, string loc, string? batch = null, int? expiresInDays = null, string? serial = null) => new()
{
    ProductId = product,
    Quantity = qty,
    UnitPrice = price,
    TargetLocationId = locations[loc],
    BatchNumber = batch,
    ExpiryDate = expiresInDays is null ? null : today.AddDays(expiresInDays.Value),
    Serial = serial,
};

DocumentLineModel Out(long product, decimal qty) => new() { ProductId = product, Quantity = qty };

await Post(Delivery(12, milkSupplier, "0000012345"),
    In(milk, 240, 1.60m, "A1", "M-2611", 4),
    In(yogurt, 300, 0.92m, "A1", "Y-2611", 9),
    In(cheese, 35.5m, 14.00m, "A2", "K-2611", 60));
await Post(Delivery(10, drinksSupplier, "0000004410"),
    In(water, 600, 0.60m, "A2"),
    In(juice, 120, 1.75m, "A2", "J-2612", 120));
await Post(Delivery(9, toolsSupplier, "0000098771"),
    In(drill, 1, 89.00m, "B1", serial: "BSH-750-0001"),
    In(drill, 1, 89.00m, "B1", serial: "BSH-750-0002"),
    In(drill, 1, 89.00m, "B1", serial: "BSH-750-0003"),
    In(drill, 1, 89.00m, "B1", serial: "BSH-750-0004"),
    In(screws, 80, 3.05m, "B2"),
    In(gloves, 60, 2.10m, "B2"));
await Post(Delivery(8, builder, "0000000731"),
    In(box, 500, 0.82m, "C1"),
    In(tape, 90, 1.10m, "C2"));
await Post(Delivery(5, milkSupplier, "0000012388"),
    In(milk, 200, 1.70m, "A1", "M-2612", 8),
    In(yogurt, 150, 0.98m, "A1", "Y-2612", 14));

await Post(Sale(7, shopSofia), Out(milk, 120), Out(yogurt, 90), Out(water, 240), Out(cheese, 6.25m));
await Post(Sale(4, shopPlovdiv), Out(milk, 80), Out(yogurt, 160), Out(juice, 48), Out(water, 180));
await Post(Sale(3, builder), Out(drill, 1) with { Serial = "BSH-750-0001" }, Out(drill, 1) with { Serial = "BSH-750-0002" }, Out(screws, 55), Out(gloves, 40), Out(box, 120));
await Post(Sale(1, shopSofia), Out(milk, 60), Out(water, 96), Out(juice, 30));

await Post(new DocumentHeaderModel
{
    Type = DocumentType.Transfer,
    DocumentDate = today.AddDays(-2),
    SourceWarehouseId = mainId,
    TargetWarehouseId = plovdivId,
    Notes = "Зареждане на склад Пловдив",
}, Out(water, 60), Out(box, 100), Out(tape, 20));

await Post(new DocumentHeaderModel
{
    Type = DocumentType.Scrap,
    DocumentDate = today.AddDays(-1),
    SourceWarehouseId = mainId,
    Notes = "Повредени опаковки при разтоварване",
}, Out(yogurt, 12));

// Грешно въведена доставка, поправена със сторно.
long wrong = await Post(Delivery(6, drinksSupplier, "0000004499"), In(water, 48, 0.60m, "A2"));
await posting.ReverseAsync(wrong, (await documents.GetAsync(wrong)).Version, "Грешно количество във фактурата");

// Чернови за демонстрацията: продажба над наличното и нова доставка.
await Draft(Sale(0, builder), Out(cheese, 50), Out(tape, 10));
await Draft(Delivery(0, toolsSupplier, "0000098802"), In(gloves, 50, 2.15m, "B2"), In(screws, 40, 3.10m, "B2"));

// Контролният пример от заданието: начална наличност 0, доставка 20, изписване 7 – остават 13.
// Черновата за още 14 бр. е готова за демонстрация: при „Приключи“ програмата отказва и остатъкът остава 13.
long control = await Product("Контролен артикул (пример от заданието)", toolsId, "бр", vat20, 1.50m, 2.50m, 15, supplier: toolsSupplier);
await Post(Delivery(2, toolsSupplier, "0000098790"), In(control, 20, 1.50m, "B2"));
await Post(new DocumentHeaderModel
{
    Type = DocumentType.InternalIssue,
    DocumentDate = today.AddDays(-1),
    SourceWarehouseId = mainId,
    Notes = "Контролен пример: изписване на 7 бр.",
}, Out(control, 7));
await Draft(new DocumentHeaderModel
{
    Type = DocumentType.InternalIssue,
    DocumentDate = today,
    SourceWarehouseId = mainId,
    Notes = "Контролен пример: опит за изписване на още 14 бр. (трябва да бъде отказан)",
}, Out(control, 14));

// --- Инвентаризация с разлика, чакаща одобрение ---
var inventoryService = Get<IInventoryService>();
long inventoryId = await inventoryService.CreateAsync(new InventoryCreateModel(
    mainId, today, InventoryScopeType.Products, new InventoryScope(ProductIds: new[] { water, screws, gloves, box, tape }), false, "Месечна проверка"));
await inventoryService.FreezeAsync(inventoryId, (await inventoryService.GetAsync(inventoryId)).Version);
foreach (InventoryLineDto line in (await inventoryService.GetAsync(inventoryId)).Lines)
{
    decimal counted = line.BookQuantity ?? 0;
    if (line.ProductId == gloves) counted -= 2;
    if (line.ProductId == box) counted += 5;
    await inventoryService.RecordCountAsync(inventoryId, line.Id, counted);
}

await inventoryService.FinishCountingAsync(inventoryId, (await inventoryService.GetAsync(inventoryId)).Version);

// --- Потребители ---
var users = Get<IUserAdministrationService>();
IReadOnlyList<RoleChoiceDto> roles = await users.GetRoleChoicesAsync();
Console.WriteLine("Роли: " + string.Join(", ", roles.Select(r => r.Name)));
long RoleLike(string part) => (roles.FirstOrDefault(r => r.Name.Contains(part, StringComparison.OrdinalIgnoreCase)) ?? roles.Last()).Id;
await users.CreateAsync(new UserEditModel
{
    UserName = "mpetrova", FullName = "Мария Петрова", RoleIds = new[] { RoleLike("Склад") }, WarehouseIds = new[] { mainId, sofiaId },
}, "Temp-Pass-2026!");
await users.CreateAsync(new UserEditModel
{
    UserName = "gtodorov", FullName = "Георги Тодоров", RoleIds = new[] { RoleLike("Управ") }, WarehouseIds = new[] { plovdivId },
}, "Temp-Pass-2026!");

// --- Архив ---
if (!args.Contains("--no-backup"))
{
    await Get<IBackupService>().CreateBackupAsync();
}

Console.WriteLine($"Готово: {databasePath}");

static string Ean13(string first12)
{
    int sum = 0;
    for (int i = 0; i < 12; i++)
    {
        sum += (first12[i] - '0') * (i % 2 == 0 ? 1 : 3);
    }

    return first12 + ((10 - sum % 10) % 10).ToString(System.Globalization.CultureInfo.InvariantCulture);
}

internal sealed class AdminContext : ICurrentUserContext
{
    public long? UserId => 1;

    public string? UserName => "admin";

    public string MachineName => Environment.MachineName;

    public Guid? SessionId { get; } = Guid.NewGuid();
}
