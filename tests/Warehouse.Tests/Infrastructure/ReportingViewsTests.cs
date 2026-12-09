using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.ReadModels;
using Warehouse.Application.Reports;
using Warehouse.Domain.Enums;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Infrastructure;

/// <summary>Изгледите vw_DocumentRegister, vw_ProductCatalog и vw_StockBalanceDetails и справките, които ги използват.</summary>
public sealed class ReportingViewsTests
{
    private static readonly string[] ExpectedViews = { "vw_DocumentRegister", "vw_ProductCatalog", "vw_StockBalanceDetails" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Migrations_CreateTheThreeViews()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        await using WarehouseDbContext context = await scenario.Host.Get<IDbContextFactory<WarehouseDbContext>>().CreateDbContextAsync(Ct);

        // Act
        List<string> views = await context.Database
            .SqlQueryRaw<string>("SELECT name AS \"Value\" FROM sqlite_master WHERE type = 'view' ORDER BY name")
            .ToListAsync(Ct);

        // Assert
        Assert.Equal(ExpectedViews, views);
    }

    [Fact]
    public async Task Views_ReturnJoinedDataWithExactDecimals()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct, kilograms: true, code: "VIEW-1");
        await scenario.Products.AddBarcodeAsync(productId, "3800000000024", null, isPrimary: true, Ct);
        await scenario.ReceiveAsync(productId, 2.125m, 10m, Ct);
        await scenario.ReceiveAsync(productId, 0.875m, 10m, Ct);

        // Act
        await using WarehouseDbContext context = await scenario.Host.Get<IDbContextFactory<WarehouseDbContext>>().CreateDbContextAsync(Ct);
        ProductCatalogRow product = await context.ProductCatalog.SingleAsync(p => p.ProductId == productId, Ct);
        List<StockBalanceDetailsRow> balances = await context.StockBalanceDetails.Where(b => b.ProductId == productId).ToListAsync(Ct);
        List<DocumentRegisterRow> documents = await context.DocumentRegister.Where(d => d.PartnerId == scenario.SupplierId).ToListAsync(Ct);

        // Assert
        Assert.Equal("VIEW-1", product.Code);
        Assert.Equal("кг", product.UnitCode);
        Assert.Equal("3800000000024", product.PrimaryBarcode);
        Assert.Equal(15m, product.SalePrice);
        Assert.Equal(3m, balances.Sum(b => b.Quantity));
        Assert.All(balances, b => Assert.Equal("MAIN", b.WarehouseCode));
        Assert.Equal(2, documents.Count);
        Assert.All(documents, d =>
        {
            Assert.Equal(DocumentType.SupplierDelivery, d.Type);
            Assert.Equal(DocumentStatus.Posted, d.Status);
            Assert.Equal("Доставчик ООД", d.PartnerName);
            Assert.Equal(1, d.LineCount);
            Assert.StartsWith("MAIN", d.TargetWarehouse, System.StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Reports_BasedOnViews_ShowDocumentsAndStock()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct, kilograms: true, code: "CAT-1");
        await scenario.ReceiveAsync(productId, 4m, 10m, Ct);
        await scenario.IssueAsync(productId, 1.5m, Ct);
        IReportService reports = scenario.Host.Get<IReportService>();
        var period = new ReportParameters { FromDate = StockScenario.Today.AddDays(-1), ToDate = StockScenario.Today };

        // Act
        ReportTable register = await reports.RunAsync("document-register", period, Ct);
        ReportTable catalog = await reports.RunAsync("product-catalog", new ReportParameters { ProductId = productId }, Ct);

        // Assert
        Assert.Equal(2, register.Rows.Count);
        object?[] row = Assert.Single(catalog.Rows);
        int quantity = catalog.Columns.ToList().FindIndex(c => c.Key == "quantity");
        Assert.Equal("CAT-1", row[0]);
        Assert.Equal(2.5m, row[quantity]);
    }
}
