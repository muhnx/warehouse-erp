using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Warehouse.Application.Catalog;
using Warehouse.Application.Documents;
using Warehouse.Application.Inventory;
using Warehouse.Application.Reports;
using Warehouse.Domain.Enums;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Application;

/// <summary>
/// Етап 8: всяка от 25-те справки се изпълнява върху база с доставки, продажба, трансфер, бракуване, резервация,
/// партиди със срок, сериен номер и инвентаризация. Част от справките проверяват и конкретни стойности.
/// </summary>
public sealed class ReportCatalogTests
{
    private static readonly DateOnly Today = StockScenario.Today;

    public static TheoryData<string> AllReportCodes => new()
    {
        "current-stock", "stock-as-of", "stock-by-warehouse", "stock-by-location", "stock-by-batch", "stock-by-serial",
        "product-movements", "stock-card", "turnover-sheet", "deliveries", "issues", "transfers", "shortages-surpluses",
        "scrapped", "reservations", "below-minimum", "reorder-proposal", "expiring", "slow-moving", "warehouse-value",
        "by-supplier", "by-customer", "user-actions", "document-register", "product-catalog",
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Catalog_AdministratorSeesExactlyTheTwentyFiveReports()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);

        // Act
        IReadOnlyList<ReportDescriptor> available = await scenario.Host.Get<IReportService>().GetAvailableAsync(Ct);

        // Assert
        Assert.Equal(AllReportCodes.Select(r => r.Data).OrderBy(c => c, StringComparer.Ordinal), available.Select(r => r.Code).OrderBy(c => c, StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(AllReportCodes))]
    public async Task Run_EveryReportOnRichData_ReturnsConsistentTable(string code)
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        RichData data = await RichData.CreateAsync(scenario);
        ReportParameters parameters = data.ParametersFor(code);

        // Act
        ReportTable table = await scenario.Host.Get<IReportService>().RunAsync(code, parameters, Ct);
        ReportView view = ReportLayout.Build(table, new ReportLayoutOptions(null, null));

        // Assert
        Assert.NotEmpty(table.Columns);
        Assert.All(table.Rows, row => Assert.Equal(table.Columns.Count, row.Length));
        Assert.NotNull(view);
        if (code is not ("slow-moving" or "stock-as-of"))
        {
            Assert.NotEmpty(table.Rows);
        }
    }

    [Fact]
    public async Task StockReports_ReturnExpectedQuantities()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        RichData data = await RichData.CreateAsync(scenario);
        IReportService reports = scenario.Host.Get<IReportService>();

        // Act
        ReportTable yesterday = await reports.RunAsync("stock-as-of", new ReportParameters { AsOfDate = Today.AddDays(-1) }, Ct);
        ReportTable today = await reports.RunAsync("stock-as-of", new ReportParameters { AsOfDate = Today }, Ct);
        ReportTable byWarehouse = await reports.RunAsync("stock-by-warehouse", new ReportParameters(), Ct);
        ReportTable belowMinimum = await reports.RunAsync("below-minimum", new ReportParameters(), Ct);
        ReportTable scrapped = await reports.RunAsync("scrapped", Period(), Ct);
        ReportTable transfers = await reports.RunAsync("transfers", Period(), Ct);
        ReportTable serials = await reports.RunAsync("stock-by-serial", new ReportParameters(), Ct);

        // Assert
        Assert.Empty(yesterday.Rows);
        Assert.Equal(await data.TotalQuantityAsync(), Sum(today, "quantity"));
        Assert.Equal(await data.TotalQuantityAsync(), Sum(byWarehouse, "quantity"));
        object?[] minRow = Assert.Single(belowMinimum.Rows, r => Equals(r[belowMinimum.IndexOf("code")], "MIN"));
        // Доставени 5, при инвентаризацията са преброени 4: до минимума от 20 липсват 16.
        Assert.Equal(16m, minRow[belowMinimum.IndexOf("missing")]);
        Assert.Equal(1m, Sum(scrapped, "quantity"));
        Assert.Equal(4m, Sum(transfers, "quantity"));
        Assert.Single(serials.Rows);
    }

    [Fact]
    public async Task ExpiringReport_ShowsExpiredAndExpiringBatches()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        await RichData.CreateAsync(scenario);

        // Act
        ReportTable table = await scenario.Host.Get<IReportService>().RunAsync("expiring", new ReportParameters { Days = 30 }, Ct);

        // Assert
        var batches = table.Rows.Select(r => r[table.IndexOf("batch")]).ToList();
        Assert.Contains("OLD-1", batches);
        Assert.Contains("NEW-1", batches);
        Assert.DoesNotContain("FAR-1", batches);
    }

    private static ReportParameters Period() => new() { FromDate = Today.AddDays(-30), ToDate = Today };

    private static decimal Sum(ReportTable table, string key) =>
        table.Rows.Sum(r => r[table.IndexOf(key)] is decimal value ? value : 0m);

    /// <summary>Данни, които засягат всички справки.</summary>
    private sealed class RichData
    {
        private readonly StockScenario _scenario;

        private RichData(StockScenario scenario, long plainId, long minId, long secondWarehouseId)
        {
            _scenario = scenario;
            PlainId = plainId;
            MinId = minId;
            SecondWarehouseId = secondWarehouseId;
        }

        public long PlainId { get; }

        public long MinId { get; }

        public long SecondWarehouseId { get; }

        public static async Task<RichData> CreateAsync(StockScenario scenario)
        {
            CancellationToken ct = Ct;
            long secondId = await scenario.CreateWarehouseAsync("W2", ct);
            long zone = await scenario.Warehouses.CreateLocationAsync(scenario.MainWarehouseId, null, "A", "Зона А", ct);
            long plain = await scenario.CreateProductAsync(ct, code: "PLAIN");
            long batched = await scenario.CreateProductAsync(ct, batches: true, expiry: true, code: "MILK");
            long serial = await scenario.CreateProductAsync(ct, serials: true, code: "LAPTOP");
            long min = await scenario.Products.CreateAsync(
                new ProductEditModel
                {
                    Code = "MIN",
                    Name = "Артикул с минимум",
                    BaseUnitId = scenario.PieceUnitId,
                    MinQuantity = 20m,
                    ReorderPoint = 25m,
                    MaxQuantity = 50m,
                    DefaultSupplierId = scenario.SupplierId,
                },
                purchasePrice: 3m,
                salePrice: 5m,
                ct);

            await scenario.ReceiveAsync(plain, 20m, 10m, ct, locationId: zone);
            await scenario.ReceiveAsync(min, 5m, 3m, ct);
            await scenario.ReceiveAsync(batched, 6m, 2m, ct, batch: "OLD-1", expiry: Today.AddDays(-3));
            await scenario.ReceiveAsync(batched, 6m, 2m, ct, batch: "NEW-1", expiry: Today.AddDays(10));
            await scenario.ReceiveAsync(batched, 6m, 2m, ct, batch: "FAR-1", expiry: Today.AddDays(200));
            await scenario.ReceiveAsync(serial, 1m, 800m, ct, serial: "SN-RPT-1");

            await scenario.PostAsync(scenario.Sale(), ct, new DocumentLineModel { ProductId = plain, Quantity = 3m, UnitPrice = 15m });
            await scenario.PostAsync(
                new DocumentHeaderModel { Type = DocumentType.Transfer, DocumentDate = Today, SourceWarehouseId = scenario.MainWarehouseId, TargetWarehouseId = secondId },
                ct,
                new DocumentLineModel { ProductId = plain, Quantity = 4m });
            await scenario.PostAsync(
                new DocumentHeaderModel { Type = DocumentType.Scrap, DocumentDate = Today, SourceWarehouseId = scenario.MainWarehouseId, Notes = "Повреда" },
                ct,
                new DocumentLineModel { ProductId = plain, Quantity = 1m });
            await scenario.PostAsync(
                new DocumentHeaderModel { Type = DocumentType.Reservation, DocumentDate = Today, SourceWarehouseId = scenario.MainWarehouseId, PartnerId = scenario.CustomerId },
                ct,
                new DocumentLineModel { ProductId = plain, Quantity = 2m });

            long inventoryId = await scenario.Inventory.CreateAsync(
                new InventoryCreateModel(scenario.MainWarehouseId, Today, InventoryScopeType.Products, new InventoryScope(ProductIds: new[] { min }), IsBlindCount: false, null), ct);
            await scenario.Inventory.FreezeAsync(inventoryId, (await scenario.Inventory.GetAsync(inventoryId, ct)).Version, ct);
            InventoryDto frozen = await scenario.Inventory.GetAsync(inventoryId, ct);
            await scenario.Inventory.RecordCountAsync(inventoryId, frozen.Lines.Single().Id, 4m, ct);
            await scenario.Inventory.FinishCountingAsync(inventoryId, (await scenario.Inventory.GetAsync(inventoryId, ct)).Version, ct);
            await scenario.Inventory.ApproveAsync(inventoryId, (await scenario.Inventory.GetAsync(inventoryId, ct)).Version, ct);

            return new RichData(scenario, plain, min, secondId);
        }

        public ReportParameters ParametersFor(string code) => code switch
        {
            "stock-card" or "product-movements" => new ReportParameters { ProductId = PlainId, FromDate = Today.AddDays(-30), ToDate = Today },
            "stock-as-of" => new ReportParameters { AsOfDate = Today.AddDays(-1) },
            "expiring" or "slow-moving" => new ReportParameters { Days = 30 },
            "user-actions" => new ReportParameters { FromDate = Today.AddDays(-30), ToDate = Today.AddDays(1) },
            _ => new ReportParameters { FromDate = Today.AddDays(-30), ToDate = Today },
        };

        public async Task<decimal> TotalQuantityAsync()
        {
            decimal total = 0m;
            foreach (long warehouse in new[] { _scenario.MainWarehouseId, SecondWarehouseId })
            {
                foreach (string code in new[] { "PLAIN", "MILK", "LAPTOP", "MIN" })
                {
                    var page = await _scenario.Products.SearchAsync(new ProductSearch { Text = code }, new Warehouse.Application.Common.PageRequest(), Ct);
                    long id = page.Items.Single(p => p.Code == code).Id;
                    total += (await _scenario.TotalsAsync(id, Ct, warehouse)).Quantity;
                }
            }

            return total;
        }
    }
}
