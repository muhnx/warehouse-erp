using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Catalog;
using Warehouse.Application.Import;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Application;

/// <summary>Импорт от CSV и Excel: съпоставяне, проверка, запис „всичко или нищо“ и пропускане на грешни редове.</summary>
public sealed class ImportTests
{
    private static readonly string[] OnlyValidCode = { "C1" };
    private static readonly string[] ExpectedHeaders = { "Код", "Наименование" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Categories_WithParentInSameFile_AreCreatedAsHierarchy()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        ImportRequest request = Csv(scenario, ImportKind.Categories, "Наименование;Родителска категория\nМлечни;Храни\nХрани;\nСирена;Храни / Млечни\n");

        // Act
        ImportResult result = await scenario.Host.Get<IImportService>().ImportAsync(request, Ct);

        // Assert
        Assert.True(result.Imported, result.Summary);
        Assert.Equal(3, result.Created);
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        var categories = await context.ProductCategories.ToListAsync(Ct);
        long foods = categories.Single(c => c.Name == "Храни").Id;
        long dairy = categories.Single(c => c.Name == "Млечни").Id;
        Assert.Equal(foods, categories.Single(c => c.Name == "Млечни").ParentId);
        Assert.Equal(dairy, categories.Single(c => c.Name == "Сирена").ParentId);
    }

    [Fact]
    public async Task Products_ValidCsv_CreatesProductsWithPricesAndBarcode()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        ImportRequest request = Csv(scenario, ImportKind.Products,
            "Код;Наименование;Мерна единица;Доставна цена;Продажна цена;Баркод;Партиди\n"
            + "A1;Мляко;бр;1,20;2,50;4006381333931;не\n"
            + "A2;Сирене;кг;9.80;12.40;;да\n");

        // Act
        ImportResult result = await scenario.Host.Get<IImportService>().ImportAsync(request, Ct);

        // Assert
        Assert.True(result.Imported, result.Summary);
        Assert.Equal(2, result.Created);
        BarcodeLookupDto? milk = await scenario.Products.FindByBarcodeAsync("4006381333931", Ct);
        Assert.NotNull(milk);
        ProductDetailsDto details = await scenario.Products.GetAsync(milk.ProductId, Ct);
        Assert.Equal(2.50m, details.SalePrice);
        Assert.Equal(1.20m, details.PurchasePrice);
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        Assert.True(await context.Products.Where(p => p.Code == "A2").Select(p => p.TracksBatches).SingleAsync(Ct));
        Assert.Equal(4, await context.PriceHistory.CountAsync(h => h.ProductId != 0 && (h.Reason == "Импорт"), Ct));
    }

    [Fact]
    public async Task Products_WithInvalidRow_RejectsWholeImportAndSavesNothing()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        ImportRequest request = Csv(scenario, ImportKind.Products,
            "Код;Наименование;Мерна единица;Продажна цена\nB1;Добър ред;бр;1\nB2;Лош ред;литри;abc\nB1;Повторен код;бр;1\n");
        IImportService import = scenario.Host.Get<IImportService>();

        // Act
        ImportCheckResult check = await import.ValidateAsync(request, Ct);
        ImportResult result = await import.ImportAsync(request, Ct);

        // Assert
        Assert.False(check.CanImport);
        Assert.Equal(1, check.ValidRows);
        Assert.Contains(check.Errors, e => e.RowNumber == 3 && e.Field == "Мерна единица");
        Assert.Contains(check.Errors, e => e.RowNumber == 3 && e.Field == "Продажна цена");
        Assert.Contains(check.Errors, e => e.RowNumber == 4 && e.Field == "Код");
        Assert.False(result.Imported);
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        Assert.False(await context.Products.AnyAsync(p => EF.Functions.Like(p.Code, "B%"), Ct));
        Assert.Contains(result.Report.Rows, r => (string?)r[1] == "Грешка");
    }

    [Fact]
    public async Task Products_SkipInvalidRows_ImportsOnlyValidRowsAndReportsSkipped()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        ImportRequest request = Csv(scenario, ImportKind.Products,
            "Код;Наименование;Мерна единица\nC1;Добър ред;бр\nC2;;бр\n", skipInvalidRows: true);

        // Act
        ImportResult result = await scenario.Host.Get<IImportService>().ImportAsync(request, Ct);

        // Assert
        Assert.True(result.Imported);
        Assert.Equal(1, result.Created);
        Assert.Equal(1, result.Skipped);
        Assert.Contains(result.Errors, e => e.RowNumber == 3 && e.Field == "Наименование");
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        Assert.Equal(OnlyValidCode, await context.Products.Where(p => EF.Functions.Like(p.Code, "C%")).Select(p => p.Code).ToListAsync(Ct));
    }

    [Fact]
    public async Task MissingRequiredMapping_IsCriticalAndBlocksImport()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        TabularData data = Read(scenario, "Код;Име на нещо\nD1;Без мерна единица\n");
        var mapping = new Dictionary<string, int> { [ImportKinds.Code] = 0, [ImportKinds.Name] = 1 };
        var request = new ImportRequest(ImportKind.Products, data, mapping, new ImportOptions { SkipInvalidRows = true });

        // Act
        ImportCheckResult check = await scenario.Host.Get<IImportService>().ValidateAsync(request, Ct);

        // Assert
        Assert.True(check.HasCriticalErrors);
        Assert.False(check.CanImport);
        Assert.Contains(check.Errors, e => e.IsCritical && e.Message.Contains("Мерна единица", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Partners_FromExcel_AreCreatedWithRoles()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        using var stream = new MemoryStream();
        using (var workbook = new XLWorkbook())
        {
            IXLWorksheet sheet = workbook.AddWorksheet("Контрагенти");
            sheet.Cell(1, 1).Value = "Код";
            sheet.Cell(1, 2).Value = "Наименование";
            sheet.Cell(1, 3).Value = "Роля";
            sheet.Cell(1, 4).Value = "ЕИК";
            sheet.Cell(2, 1).Value = "E01";
            sheet.Cell(2, 2).Value = "Нов доставчик ООД";
            sheet.Cell(2, 3).Value = "доставчик";
            sheet.Cell(2, 4).Value = "123456789";
            sheet.Cell(3, 1).Value = "E02";
            sheet.Cell(3, 2).Value = "Иван Иванов";
            sheet.Cell(3, 3).Value = "клиент";
            workbook.SaveAs(stream);
        }

        stream.Position = 0;
        TabularData data = scenario.Host.Get<ITabularFileReader>().Read(stream, "partners.xlsx");
        var request = new ImportRequest(ImportKind.Partners, data, ImportKinds.SuggestMapping(ImportKind.Partners, data.Headers), new ImportOptions());

        // Act
        ImportResult result = await scenario.Host.Get<IImportService>().ImportAsync(request, Ct);

        // Assert
        Assert.True(result.Imported, result.Summary);
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        var supplier = await context.BusinessPartners.SingleAsync(p => p.Code == "E01", Ct);
        var customer = await context.BusinessPartners.SingleAsync(p => p.Code == "E02", Ct);
        Assert.True(supplier.IsSupplier);
        Assert.False(supplier.IsCustomer);
        Assert.Equal("123456789", supplier.Eik);
        Assert.True(customer.IsCustomer);
        Assert.False(customer.IsSupplier);
    }

    [Fact]
    public async Task OpeningStock_PostsOneInternalReceiptIntoChosenWarehouse()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long first = await scenario.CreateProductAsync(Ct, code: "S1");
        long second = await scenario.CreateProductAsync(Ct, kilograms: true, code: "S2");
        ImportRequest request = Csv(scenario, ImportKind.OpeningStock, "Код на артикул;Количество;Единична цена\nS1;5;3\nS2;2,5;\n",
            warehouseId: scenario.MainWarehouseId);

        // Act
        ImportResult result = await scenario.Host.Get<IImportService>().ImportAsync(request, Ct);

        // Assert
        Assert.True(result.Imported, result.Summary);
        Assert.NotNull(result.DocumentNumber);
        (decimal quantity, decimal value, _) = await scenario.TotalsAsync(first, Ct);
        Assert.Equal(5m, quantity);
        Assert.Equal(15m, value);
        (decimal secondQuantity, decimal secondValue, _) = await scenario.TotalsAsync(second, Ct);
        Assert.Equal(2.5m, secondQuantity);
        Assert.Equal(25m, secondValue);
    }

    [Fact]
    public async Task OpeningStock_FractionalQuantityForPieces_IsRowError()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        await scenario.CreateProductAsync(Ct, code: "S1");
        ImportRequest request = Csv(scenario, ImportKind.OpeningStock, "Код на артикул;Количество\nS1;2,5\n", warehouseId: scenario.MainWarehouseId);

        // Act
        ImportCheckResult check = await scenario.Host.Get<IImportService>().ValidateAsync(request, Ct);

        // Assert
        Assert.False(check.CanImport);
        Assert.Contains(check.Errors, e => e.RowNumber == 2 && e.Field == "Количество");
    }

    [Fact]
    public async Task OpeningStock_WithoutWarehouse_IsCritical()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        await scenario.CreateProductAsync(Ct, code: "S1");
        ImportRequest request = Csv(scenario, ImportKind.OpeningStock, "Код на артикул;Количество\nS1;5\n");

        // Act
        ImportResult result = await scenario.Host.Get<IImportService>().ImportAsync(request, Ct);

        // Assert
        Assert.False(result.Imported);
        Assert.Contains(result.Errors, e => e.IsCritical);
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        Assert.False(await context.StockDocuments.AnyAsync(Ct));
    }

    [Fact]
    public async Task Prices_UpdateExistingProducts_AndWriteHistory()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct, code: "PR1");
        ImportRequest request = Csv(scenario, ImportKind.Prices, "Код на артикул;Продажна цена;Причина\nPR1;19,90;Нова ценова листа\n");

        // Act
        ImportResult result = await scenario.Host.Get<IImportService>().ImportAsync(request, Ct);

        // Assert
        Assert.True(result.Imported, result.Summary);
        Assert.Equal(1, result.Updated);
        ProductDetailsDto details = await scenario.Products.GetAsync(productId, Ct);
        Assert.Equal(19.90m, details.SalePrice);
        Assert.Equal(10m, details.PurchasePrice);
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        Assert.True(await context.PriceHistory.AnyAsync(h => h.ProductId == productId && h.NewPrice == 19.90m && h.Reason == "Нова ценова листа", Ct));
    }

    [Fact]
    public async Task Barcodes_AddToExistingProducts_RejectsBarcodeUsedElsewhere()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long first = await scenario.CreateProductAsync(Ct, code: "BC1");
        long second = await scenario.CreateProductAsync(Ct, code: "BC2");
        await scenario.Products.AddBarcodeAsync(second, "3800000000007", null, isPrimary: true, Ct);
        ImportRequest request = Csv(scenario, ImportKind.Barcodes, "Код на артикул;Баркод;Основен\nBC1;3800000000014;да\nBC1;3800000000007;не\n",
            skipInvalidRows: true);

        // Act
        ImportResult result = await scenario.Host.Get<IImportService>().ImportAsync(request, Ct);

        // Assert
        Assert.True(result.Imported, result.Summary);
        Assert.Equal(1, result.Created);
        Assert.Contains(result.Errors, e => e.RowNumber == 3 && e.Message.Contains("BC2", StringComparison.Ordinal));
        BarcodeLookupDto? found = await scenario.Products.FindByBarcodeAsync("3800000000014", Ct);
        Assert.Equal(first, found?.ProductId);
    }

    [Theory]
    [InlineData("1 234,56", 1234.56)]
    [InlineData("1,234.56", 1234.56)]
    [InlineData("2,5", 2.5)]
    [InlineData("-3.75", -3.75)]
    public void Values_ParseDecimalsWithCommaOrDot(string text, double expected)
    {
        // Act
        bool parsed = ImportValues.TryDecimal(text, out decimal value);

        // Assert
        Assert.True(parsed);
        Assert.Equal((decimal)expected, value);
    }

    [Fact]
    public void Reader_CsvWithCommaDelimiterAndQuotes_IsDetected()
    {
        // Arrange
        using var host = new TestHostScope();
        byte[] bytes = Encoding.UTF8.GetBytes("Код,Наименование\nX1,\"Мляко, прясно\"\n\n");

        // Act
        TabularData data = host.Reader.Read(new MemoryStream(bytes), "data.csv");

        // Assert
        Assert.Equal(ExpectedHeaders, data.Headers);
        IReadOnlyList<string?> row = Assert.Single(data.Rows);
        Assert.Equal("Мляко, прясно", row[1]);
    }

    private static TabularData Read(StockScenario scenario, string csv) =>
        scenario.Host.Get<ITabularFileReader>().Read(new MemoryStream(Encoding.UTF8.GetBytes(csv)), "import.csv");

    private static ImportRequest Csv(StockScenario scenario, ImportKind kind, string csv, bool skipInvalidRows = false, long? warehouseId = null)
    {
        TabularData data = Read(scenario, csv);
        return new ImportRequest(kind, data, ImportKinds.SuggestMapping(kind, data.Headers),
            new ImportOptions { SkipInvalidRows = skipInvalidRows, WarehouseId = warehouseId });
    }

    /// <summary>Четецът без база данни (за проверки само на файловия формат).</summary>
    private sealed class TestHostScope : IDisposable
    {
        private readonly TestHost _host = new();

        public ITabularFileReader Reader => _host.Get<ITabularFileReader>();

        public void Dispose() => _host.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}
