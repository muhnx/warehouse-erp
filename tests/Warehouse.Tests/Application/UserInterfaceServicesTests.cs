using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Warehouse.Application.Dashboard;
using Warehouse.Application.Documents;
using Warehouse.Application.Inventory;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Application;

/// <summary>Услугите, добавени за екраните от етап 5: табло, промяна на количество при сканиране и списък на инвентаризациите.</summary>
public sealed class UserInterfaceServicesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Dashboard_AfterDeliveryAndIssue_ShowsStockValueMovementsAndRecentDocuments()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long stocked = await scenario.CreateProductAsync(Ct);
        await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(stocked, 10m, 2m, Ct);
        await scenario.IssueAsync(stocked, 3m, Ct);
        await scenario.DraftAsync(scenario.Delivery(), Ct, new DocumentLineModel { ProductId = stocked, Quantity = 1m, UnitPrice = 2m });

        // Act
        DashboardDto dashboard = await scenario.Host.Get<IDashboardService>().GetAsync(Ct);

        // Assert
        Assert.Equal(2, dashboard.ActiveProducts);
        Assert.Equal(14m, dashboard.StockValue);
        Assert.Equal(1, dashboard.ProductsWithoutStock);
        Assert.Equal(2, dashboard.MovementsToday);
        Assert.Equal(1, dashboard.OpenDocuments);
        // В последните документи влизат само приключените; черновата се брои в OpenDocuments.
        Assert.Equal(2, dashboard.RecentDocuments.Count);
        Assert.Equal(stocked, dashboard.TopMovedProducts[0].ProductId);
    }

    [Fact]
    public async Task ChangeLineQuantity_DraftLine_RecalculatesAmountAndIncrementsVersion()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        (long id, long version) = await scenario.DraftAsync(scenario.Delivery(), Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 2m, UnitPrice = 5m });

        // Act
        await scenario.Documents.ChangeLineQuantityAsync(id, version, 1, 5m, Ct);

        // Assert
        DocumentDto document = await scenario.Documents.GetAsync(id, Ct);
        DocumentLineDto line = Assert.Single(document.Lines);
        Assert.Equal(5m, line.Quantity);
        Assert.Equal(5m, line.BaseQuantity);
        Assert.Equal(25m, line.LineNetAmount);
        Assert.True(document.Version > version);
    }

    [Fact]
    public async Task ChangeLineQuantity_StaleVersion_IsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        (long id, long version) = await scenario.DraftAsync(scenario.Delivery(), Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 2m, UnitPrice = 5m });
        await scenario.Documents.ChangeLineQuantityAsync(id, version, 1, 3m, Ct);

        // Act
        Task Act() => scenario.Documents.ChangeLineQuantityAsync(id, version, 1, 4m, Ct);

        // Assert
        await Assert.ThrowsAnyAsync<System.Exception>(Act);
        Assert.Equal(3m, (await scenario.Documents.GetAsync(id, Ct)).Lines.Single().Quantity);
    }

    [Fact]
    public async Task ChangeLineQuantity_SerialNumberLine_AllowsOnlyOne()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct, serials: true);
        (long id, long version) = await scenario.DraftAsync(scenario.Delivery(), Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 1m, UnitPrice = 5m, Serial = "SN-1" });

        // Act
        Task Act() => scenario.Documents.ChangeLineQuantityAsync(id, version, 1, 2m, Ct);

        // Assert
        await Assert.ThrowsAsync<DomainException>(Act);
    }

    [Fact]
    public async Task ChangeLineQuantity_PostedDocument_IsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        long id = await scenario.ReceiveAsync(productId, 2m, 5m, Ct);
        long version = (await scenario.Documents.GetAsync(id, Ct)).Version;

        // Act
        Task Act() => scenario.Documents.ChangeLineQuantityAsync(id, version, 1, 5m, Ct);

        // Assert
        await Assert.ThrowsAsync<DomainException>(Act);
    }

    [Fact]
    public async Task InventorySearch_HidesCancelledUnlessFinishedAreIncluded()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 4m, 1m, Ct);
        long open = await scenario.Inventory.CreateAsync(
            new InventoryCreateModel(scenario.MainWarehouseId, StockScenario.Today, InventoryScopeType.Warehouse, new InventoryScope(), IsBlindCount: true, null), Ct);
        long cancelled = await scenario.Inventory.CreateAsync(
            new InventoryCreateModel(scenario.MainWarehouseId, StockScenario.Today, InventoryScopeType.Products, new InventoryScope(ProductIds: new[] { productId }), false, null), Ct);
        await scenario.Inventory.CancelAsync(cancelled, (await scenario.Inventory.GetAsync(cancelled, Ct)).Version, "Грешно създадена", Ct);

        // Act
        var active = await scenario.Inventory.SearchAsync(scenario.MainWarehouseId, includeFinished: false, Ct);
        var all = await scenario.Inventory.SearchAsync(null, includeFinished: true, Ct);

        // Assert
        InventoryListItemDto item = Assert.Single(active);
        Assert.Equal(open, item.Id);
        Assert.True(item.IsBlindCount);
        Assert.Equal(InventoryStage.Preparation, item.Stage);
        Assert.Equal(2, all.Count);
        Assert.Contains(all, i => i.Id == cancelled && i.Stage == InventoryStage.Cancelled);
    }
}
