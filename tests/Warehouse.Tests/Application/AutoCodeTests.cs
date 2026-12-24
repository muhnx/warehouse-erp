using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Catalog;
using Warehouse.Application.Import;
using Warehouse.Application.Labels;
using Warehouse.Application.Partners;
using Warehouse.Application.Warehousing;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Settings;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Application;

/// <summary>Автоматично кодиране: празен код при създаване получава следващия свободен код от поредицата с префикс от настройките.</summary>
public sealed class AutoCodeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Product_WithoutCode_GetsSequentialCodes()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);

        // Act
        string suggested = await scenario.Products.SuggestCodeAsync(Ct);
        long first = await scenario.Products.CreateAsync(NewProduct(scenario, string.Empty, "Вода"), 0m, 0m, Ct);
        long second = await scenario.Products.CreateAsync(NewProduct(scenario, "  ", "Сок"), 0m, 0m, Ct);

        // Assert
        Assert.Equal("ART-00001", suggested);
        Assert.Equal("ART-00001", (await scenario.Products.GetAsync(first, Ct)).Data.Code);
        Assert.Equal("ART-00002", (await scenario.Products.GetAsync(second, Ct)).Data.Code);
    }

    [Fact]
    public async Task Product_AutoCode_ContinuesAfterManualCodeWithSamePrefix()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        await scenario.Products.CreateAsync(NewProduct(scenario, "art-00041", "Ръчно кодиран"), 0m, 0m, Ct);
        await scenario.CreateProductAsync(Ct, code: "OTHER-99999");

        // Act
        long auto = await scenario.Products.CreateAsync(NewProduct(scenario, string.Empty, "Автоматичен"), 0m, 0m, Ct);

        // Assert
        Assert.Equal("ART-00042", (await scenario.Products.GetAsync(auto, Ct)).Data.Code);
    }

    [Fact]
    public async Task Product_ManualDuplicateCode_IsStillRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        await scenario.Products.CreateAsync(NewProduct(scenario, string.Empty, "Първи"), 0m, 0m, Ct);

        // Act
        DomainException error = await Assert.ThrowsAsync<DomainException>(
            () => scenario.Products.CreateAsync(NewProduct(scenario, "ART-00001", "Втори"), 0m, 0m, Ct));

        // Assert
        Assert.Contains("ART-00001", error.Message, System.StringComparison.Ordinal);
    }

    [Fact]
    public async Task Product_UpdateWithBlankCode_KeepsExistingCode()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long id = await scenario.CreateProductAsync(Ct, code: "KEEP-1");
        ProductDetailsDto details = await scenario.Products.GetAsync(id, Ct);

        // Act
        await scenario.Products.UpdateAsync(id, details.Version, details.Data with { Code = string.Empty, Name = "Ново име" }, Ct);

        // Assert
        ProductDetailsDto updated = await scenario.Products.GetAsync(id, Ct);
        Assert.Equal("KEEP-1", updated.Data.Code);
        Assert.Equal("Ново име", updated.Data.Name);
    }

    [Fact]
    public async Task Product_PrefixFromSettings_IsUsed()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        await scenario.SetSettingAsync(SettingKeys.ProductCodePrefix, "a", Ct);

        // Act
        long id = await scenario.Products.CreateAsync(NewProduct(scenario, string.Empty, "Артикул"), 0m, 0m, Ct);

        // Assert
        Assert.Equal("A00001", (await scenario.Products.GetAsync(id, Ct)).Data.Code);
    }

    [Fact]
    public async Task Settings_InvalidPrefix_IsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);

        // Act + Assert
        await Assert.ThrowsAsync<DomainException>(() => scenario.SetSettingAsync(SettingKeys.ProductCodePrefix, "ART 1", Ct));
        await Assert.ThrowsAsync<DomainException>(() => scenario.SetSettingAsync(SettingKeys.WarehouseCodePrefix, "ДЪЛЪГ-ПРЕФИКС", Ct));
    }

    [Fact]
    public async Task Warehouse_WithoutCode_GetsSequentialCode()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);

        // Act
        long first = await scenario.Warehouses.CreateWarehouseAsync(new WarehouseEditModel(string.Empty, "Склад Варна", null, null), Ct);
        long second = await scenario.Warehouses.CreateWarehouseAsync(new WarehouseEditModel(string.Empty, "Склад Бургас", null, null), Ct);

        // Assert
        var warehouses = await scenario.Warehouses.GetWarehousesAsync(includeInactive: true, Ct);
        Assert.Equal("SKL-01", warehouses.Single(w => w.Id == first).Code);
        Assert.Equal("SKL-02", warehouses.Single(w => w.Id == second).Code);
        Assert.Equal("SKL-03", await scenario.Warehouses.SuggestWarehouseCodeAsync(Ct));
    }

    [Fact]
    public async Task Warehouse_UpdateWithBlankCode_KeepsCode()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long id = await scenario.CreateWarehouseAsync("W2", Ct);
        WarehouseDto warehouse = (await scenario.Warehouses.GetWarehousesAsync(includeInactive: true, Ct)).Single(w => w.Id == id);

        // Act
        await scenario.Warehouses.UpdateWarehouseAsync(id, warehouse.Version, new WarehouseEditModel(string.Empty, "Преименуван", null, null), Ct);

        // Assert
        WarehouseDto updated = (await scenario.Warehouses.GetWarehousesAsync(includeInactive: true, Ct)).Single(w => w.Id == id);
        Assert.Equal("W2", updated.Code);
        Assert.Equal("Преименуван", updated.Name);
    }

    [Fact]
    public async Task Locations_WithoutCode_GetLettersForZonesAndNumbersBelow()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long warehouseId = await scenario.CreateWarehouseAsync("LOC", Ct);

        // Act
        long zoneA = await scenario.Warehouses.CreateLocationAsync(warehouseId, null, string.Empty, null, Ct);
        long zoneB = await scenario.Warehouses.CreateLocationAsync(warehouseId, null, " ", null, Ct);
        long row1 = await scenario.Warehouses.CreateLocationAsync(warehouseId, zoneA, string.Empty, null, Ct);
        long row2 = await scenario.Warehouses.CreateLocationAsync(warehouseId, zoneA, string.Empty, null, Ct);
        string nextRack = await scenario.Warehouses.SuggestLocationCodeAsync(warehouseId, row2, Ct);

        // Assert
        var locations = await scenario.Warehouses.GetLocationsAsync(warehouseId, includeInactive: true, Ct);
        Assert.Equal("A", locations.Single(l => l.Id == zoneA).FullCode);
        Assert.Equal("B", locations.Single(l => l.Id == zoneB).FullCode);
        Assert.Equal("A-01", locations.Single(l => l.Id == row1).FullCode);
        Assert.Equal("A-02", locations.Single(l => l.Id == row2).FullCode);
        Assert.Equal("01", nextRack);
    }

    [Fact]
    public async Task Partner_WithoutCode_GetsSequentialCode()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IPartnerService partners = scenario.Host.Get<IPartnerService>();

        // Act
        long id = await partners.CreateAsync(
            new PartnerEditModel { Code = string.Empty, Type = PartnerType.LegalEntity, Name = "Нов клиент ООД", IsCustomer = true }, Ct);

        // Assert
        Assert.Equal("K-0001", (await partners.GetAsync(id, Ct)).Data.Code);
    }

    [Fact]
    public async Task ImportProducts_RowsWithoutCode_GetCodesAfterCodesInFile()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        const string csv = "Код;Наименование;Мерна единица\n;Вода;бр\nART-00007;Сок;бр\n;Чай;бр\n";
        TabularData data = scenario.Host.Get<ITabularFileReader>().Read(new MemoryStream(Encoding.UTF8.GetBytes(csv)), "import.csv");
        var request = new ImportRequest(ImportKind.Products, data, ImportKinds.SuggestMapping(ImportKind.Products, data.Headers), new ImportOptions());

        // Act
        ImportResult result = await scenario.Host.Get<IImportService>().ImportAsync(request, Ct);

        // Assert
        Assert.True(result.Imported, result.Summary);
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        Assert.Equal("ART-00008", await context.Products.Where(p => p.Name == "Вода").Select(p => p.Code).SingleAsync(Ct));
        Assert.Equal("ART-00007", await context.Products.Where(p => p.Name == "Сок").Select(p => p.Code).SingleAsync(Ct));
        Assert.Equal("ART-00009", await context.Products.Where(p => p.Name == "Чай").Select(p => p.Code).SingleAsync(Ct));
    }

    [Fact]
    public async Task Product_WithoutBarcode_GetsSequentialInternalEan13()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);

        // Act
        string? suggested = await scenario.Products.SuggestBarcodeAsync(Ct);
        long first = await scenario.Products.CreateAsync(NewProduct(scenario, string.Empty, "Вода"), 0m, 0m, Ct);
        long second = await scenario.Products.CreateAsync(NewProduct(scenario, string.Empty, "Сок"), 0m, 0m, Ct);

        // Assert
        Assert.Equal("2000000000015", suggested);
        ProductBarcodeDto firstBarcode = Assert.Single((await scenario.Products.GetAsync(first, Ct)).Barcodes);
        ProductBarcodeDto secondBarcode = Assert.Single((await scenario.Products.GetAsync(second, Ct)).Barcodes);
        Assert.Equal("2000000000015", firstBarcode.Code);
        Assert.True(firstBarcode.IsPrimary);
        Assert.Equal("2000000000022", secondBarcode.Code);
        Assert.True(BarcodeEncoder.IsEan13Candidate(secondBarcode.Code));
        Assert.Equal(first, (await scenario.Products.FindByBarcodeAsync("2000000000015", Ct))?.ProductId);
    }

    [Fact]
    public async Task Product_WithTypedBarcode_KeepsItAndRejectsDuplicate()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);

        // Act
        long id = await scenario.Products.CreateAsync(NewProduct(scenario, string.Empty, "Мляко") with { Barcode = "3800123456789" }, 0m, 0m, Ct);
        DomainException error = await Assert.ThrowsAsync<DomainException>(
            () => scenario.Products.CreateAsync(NewProduct(scenario, string.Empty, "Друго") with { Barcode = "3800123456789" }, 0m, 0m, Ct));

        // Assert
        Assert.Equal("3800123456789", Assert.Single((await scenario.Products.GetAsync(id, Ct)).Barcodes).Code);
        Assert.Contains("3800123456789", error.Message, System.StringComparison.Ordinal);
    }

    [Fact]
    public async Task Product_AutoBarcodeDisabled_CreatesWithoutBarcode_AndGenerateAddsOne()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        await scenario.SetSettingAsync(SettingKeys.AutoBarcode, "false", Ct);
        long id = await scenario.Products.CreateAsync(NewProduct(scenario, string.Empty, "Без баркод"), 0m, 0m, Ct);
        bool emptyAfterCreate = (await scenario.Products.GetAsync(id, Ct)).Barcodes.Count == 0;

        // Act
        string generated = await scenario.Products.GenerateBarcodeAsync(id, Ct);

        // Assert
        Assert.True(emptyAfterCreate);
        Assert.Null(await scenario.Products.SuggestBarcodeAsync(Ct));
        Assert.Equal("2000000000015", generated);
        Assert.True(Assert.Single((await scenario.Products.GetAsync(id, Ct)).Barcodes).IsPrimary);
    }

    [Fact]
    public async Task ImportProducts_RowsWithoutBarcode_GetAutoBarcodesDifferentFromFile()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        const string csv = "Код;Наименование;Мерна единица;Баркод\nI1;Вода;бр;\nI2;Сок;бр;2000000000015\n";
        TabularData data = scenario.Host.Get<ITabularFileReader>().Read(new MemoryStream(Encoding.UTF8.GetBytes(csv)), "import.csv");
        var request = new ImportRequest(ImportKind.Products, data, ImportKinds.SuggestMapping(ImportKind.Products, data.Headers), new ImportOptions());

        // Act
        ImportResult result = await scenario.Host.Get<IImportService>().ImportAsync(request, Ct);

        // Assert
        Assert.True(result.Imported, result.Summary);
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        long water = await context.Products.Where(p => p.Code == "I1").Select(p => p.Id).SingleAsync(Ct);
        Assert.Equal("2000000000022", await context.ProductBarcodes.Where(b => b.ProductId == water).Select(b => b.Code).SingleAsync(Ct));
    }

    private static ProductEditModel NewProduct(StockScenario scenario, string code, string name) => new()
    {
        Code = code,
        Name = name,
        BaseUnitId = scenario.PieceUnitId,
    };
}
