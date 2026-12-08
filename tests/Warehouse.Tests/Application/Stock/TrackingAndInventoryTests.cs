using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Common;
using Warehouse.Application.Documents;
using Warehouse.Application.Inventory;
using Warehouse.Application.Stock;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Security;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Application.Stock;

/// <summary>Партиди, срокове на годност, серийни номера, инвентаризации, права и уникалност.</summary>
public sealed class TrackingAndInventoryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Issue_ProductWithExpiry_TakesBatchThatExpiresFirst()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct, batches: true, expiry: true);
        await scenario.ReceiveAsync(productId, 10m, 10m, Ct, batch: "LATE", expiry: new DateOnly(2027, 6, 30));
        await scenario.ReceiveAsync(productId, 10m, 10m, Ct, batch: "EARLY", expiry: new DateOnly(2027, 1, 31));

        // Act
        await scenario.IssueAsync(productId, 4m, Ct);

        // Assert
        var balances = await scenario.Stock.GetBalancesAsync(new StockSearch { ProductId = productId }, Ct);
        Assert.Equal(6m, balances.Single(b => b.BatchNumber == "EARLY").Quantity);
        Assert.Equal(10m, balances.Single(b => b.BatchNumber == "LATE").Quantity);
    }

    [Fact]
    public async Task Issue_ProductWithoutExpiry_TakesOldestBatchFirst()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct, batches: true);
        await scenario.ReceiveAsync(productId, 5m, 10m, Ct, batch: "B1");
        scenario.Host.Clock.Advance(TimeSpan.FromHours(1));
        await scenario.ReceiveAsync(productId, 5m, 10m, Ct, batch: "B2");

        // Act
        await scenario.IssueAsync(productId, 7m, Ct);

        // Assert
        var balances = await scenario.Stock.GetBalancesAsync(new StockSearch { ProductId = productId, IncludeZero = true }, Ct);
        Assert.Equal(0m, balances.Single(b => b.BatchNumber == "B1").Quantity);
        Assert.Equal(3m, balances.Single(b => b.BatchNumber == "B2").Quantity);
    }

    [Fact]
    public async Task Issue_AutomaticAllocation_SkipsExpiredBatch()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct, batches: true, expiry: true);
        await scenario.ReceiveAsync(productId, 5m, 10m, Ct, batch: "OLD", expiry: new DateOnly(2026, 11, 30));
        await scenario.ReceiveAsync(productId, 5m, 10m, Ct, batch: "NEW", expiry: new DateOnly(2027, 3, 31));

        // Act
        await scenario.IssueAsync(productId, 5m, Ct);
        DomainException shortage = await Assert.ThrowsAsync<DomainException>(() => scenario.IssueAsync(productId, 1m, Ct));

        // Assert
        var balances = await scenario.Stock.GetBalancesAsync(new StockSearch { ProductId = productId, IncludeZero = true }, Ct);
        Assert.Equal(5m, balances.Single(b => b.BatchNumber == "OLD").Quantity);
        Assert.Equal(0m, balances.Single(b => b.BatchNumber == "NEW").Quantity);
        Assert.Contains("Недостатъчна наличност", shortage.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Issue_ExplicitExpiredBatchWithoutPermission_IsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct, batches: true, expiry: true);
        await scenario.ReceiveAsync(productId, 5m, 10m, Ct, batch: "OLD", expiry: new DateOnly(2026, 11, 30));
        long userId = await CreateUserAsync(scenario, "upravitel", SystemRoles.Manager, scenario.MainWarehouseId);
        scenario.Host.SignInAs(userId, "upravitel");

        // Act
        DomainException error = await Assert.ThrowsAsync<DomainException>(() => scenario.PostAsync(
            scenario.InternalIssue(), Ct, new DocumentLineModel { ProductId = productId, Quantity = 1m, BatchNumber = "OLD" }));

        // Assert
        Assert.Contains("изтекъл срок", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Delivery_BatchProductWithoutBatch_IsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct, batches: true);

        // Act & Assert
        await Assert.ThrowsAsync<DomainException>(() => scenario.ReceiveAsync(productId, 1m, 1m, Ct));
    }

    [Fact]
    public async Task SerialNumber_ReceivedAndIssued_TracksStatusAndForbidsDuplicates()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct, serials: true);
        await scenario.ReceiveAsync(productId, 1m, 500m, Ct, serial: "SN-001");

        // Act
        DomainException duplicate = await Assert.ThrowsAsync<DomainException>(() => scenario.ReceiveAsync(productId, 1m, 500m, Ct, serial: "SN-001"));
        await scenario.PostAsync(scenario.Sale(), Ct, new DocumentLineModel { ProductId = productId, Quantity = 1m, Serial = "SN-001" });

        // Assert
        Assert.NotNull(duplicate);
        SerialNumberDto serial = Assert.Single(await scenario.Stock.GetSerialNumbersAsync(productId, inStockOnly: false, Ct));
        Assert.Equal(SerialNumberStatus.Issued, serial.Status);
        Assert.Empty(await scenario.Stock.GetSerialNumbersAsync(productId, inStockOnly: true, Ct));
        await Assert.ThrowsAsync<DomainException>(() => scenario.PostAsync(
            scenario.Sale(), Ct, new DocumentLineModel { ProductId = productId, Quantity = 1m, Serial = "SN-001" }));
    }

    [Fact]
    public async Task SerialNumber_LineWithQuantityAboveOne_IsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct, serials: true);

        // Act & Assert
        await Assert.ThrowsAsync<DomainException>(() => scenario.ReceiveAsync(productId, 2m, 500m, Ct, serial: "SN-002"));
    }

    [Fact]
    public async Task Inventory_Approved_PostsCorrectionsForShortageAndSurplus()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long shortProduct = await scenario.CreateProductAsync(Ct);
        long surplusProduct = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(shortProduct, 10m, 10m, Ct);
        await scenario.ReceiveAsync(surplusProduct, 5m, 4m, Ct);
        long inventoryId = await scenario.Inventory.CreateAsync(
            new InventoryCreateModel(scenario.MainWarehouseId, StockScenario.Today, InventoryScopeType.Warehouse, new InventoryScope(), IsBlindCount: false, null), Ct);
        await scenario.Inventory.FreezeAsync(inventoryId, (await scenario.Inventory.GetAsync(inventoryId, Ct)).Version, Ct);
        InventoryDto frozen = await scenario.Inventory.GetAsync(inventoryId, Ct);
        await scenario.Inventory.RecordCountAsync(inventoryId, frozen.Lines.Single(l => l.ProductId == shortProduct).Id, 8m, Ct);
        await scenario.Inventory.RecordCountAsync(inventoryId, frozen.Lines.Single(l => l.ProductId == surplusProduct).Id, 6m, Ct);
        await scenario.Inventory.FinishCountingAsync(inventoryId, (await scenario.Inventory.GetAsync(inventoryId, Ct)).Version, Ct);

        // Act
        InventoryApprovalResult result = await scenario.Inventory.ApproveAsync(inventoryId, (await scenario.Inventory.GetAsync(inventoryId, Ct)).Version, Ct);

        // Assert
        Assert.Single(result.CorrectionNumbers);
        Assert.StartsWith("KOR", result.CorrectionNumbers[0], StringComparison.Ordinal);
        Assert.Equal(20.00m, result.ShortageValue);
        Assert.Equal(4.00m, result.SurplusValue);
        Assert.Equal((8m, 80.00m, 0m), await scenario.TotalsAsync(shortProduct, Ct));
        Assert.Equal((6m, 24.00m, 0m), await scenario.TotalsAsync(surplusProduct, Ct));
        InventoryDto closed = await scenario.Inventory.GetAsync(inventoryId, Ct);
        Assert.Equal(InventoryStage.Closed, closed.Stage);
        Assert.NotNull(closed.Number);
    }

    [Fact]
    public async Task Inventory_WhileCounting_BlocksMovementsOfCountedProducts()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long counted = await scenario.CreateProductAsync(Ct);
        long other = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(counted, 10m, 10m, Ct);
        await scenario.ReceiveAsync(other, 10m, 10m, Ct);
        long inventoryId = await scenario.Inventory.CreateAsync(
            new InventoryCreateModel(scenario.MainWarehouseId, StockScenario.Today, InventoryScopeType.Products, new InventoryScope(ProductIds: new[] { counted }), false, null), Ct);
        await scenario.Inventory.FreezeAsync(inventoryId, (await scenario.Inventory.GetAsync(inventoryId, Ct)).Version, Ct);

        // Act
        await Assert.ThrowsAsync<DomainException>(() => scenario.IssueAsync(counted, 1m, Ct));
        await scenario.IssueAsync(other, 1m, Ct);
        await scenario.Inventory.CancelAsync(inventoryId, (await scenario.Inventory.GetAsync(inventoryId, Ct)).Version, "Отложена", Ct);
        await scenario.IssueAsync(counted, 1m, Ct);

        // Assert
        Assert.Equal(9m, (await scenario.TotalsAsync(counted, Ct)).Quantity);
        Assert.Equal(9m, (await scenario.TotalsAsync(other, Ct)).Quantity);
    }

    [Fact]
    public async Task Inventory_BlindCount_HidesBookQuantityFromCounter()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 10m, 10m, Ct);
        long inventoryId = await scenario.Inventory.CreateAsync(
            new InventoryCreateModel(scenario.MainWarehouseId, StockScenario.Today, InventoryScopeType.Warehouse, new InventoryScope(), IsBlindCount: true, null), Ct);
        await scenario.Inventory.FreezeAsync(inventoryId, (await scenario.Inventory.GetAsync(inventoryId, Ct)).Version, Ct);
        long userId = await CreateUserAsync(scenario, "brojach", SystemRoles.Storekeeper, scenario.MainWarehouseId);

        // Act
        scenario.Host.SignInAs(userId, "brojach");
        InventoryDto asCounter = await scenario.Inventory.GetAsync(inventoryId, Ct);
        scenario.Host.SignInAs(1, "tester");
        InventoryDto asAdmin = await scenario.Inventory.GetAsync(inventoryId, Ct);

        // Assert
        Assert.Null(Assert.Single(asCounter.Lines).BookQuantity);
        Assert.Equal(10m, Assert.Single(asAdmin.Lines).BookQuantity);
    }

    [Fact]
    public async Task Storekeeper_EntersDocumentsOnlyInAllowedWarehouseAndCannotPost()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        long secondWarehouse = await scenario.CreateWarehouseAsync("S2", Ct);
        long userId = await CreateUserAsync(scenario, "sklad", SystemRoles.Storekeeper, scenario.MainWarehouseId);
        var line = new DocumentLineModel { ProductId = productId, Quantity = 1m, UnitPrice = 1m };
        scenario.Host.SignInAs(userId, "sklad");

        // Act
        (long draftId, long version) = await scenario.DraftAsync(scenario.Delivery(), Ct, line);

        // Assert
        await Assert.ThrowsAsync<AccessDeniedException>(() => scenario.DraftAsync(scenario.Delivery(secondWarehouse), Ct, line));
        await Assert.ThrowsAsync<AccessDeniedException>(() => scenario.Posting.PostAsync(draftId, version, Ct));
        scenario.Host.SignInAs(1, "tester");
        await scenario.Posting.PostAsync(draftId, version, Ct);
        Assert.Equal(1m, (await scenario.TotalsAsync(productId, Ct)).Quantity);
    }

    [Fact]
    public async Task Storekeeper_CannotReverseOrCreateProducts()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        long deliveryId = await scenario.ReceiveAsync(productId, 1m, 1m, Ct);
        long userId = await CreateUserAsync(scenario, "sklad", SystemRoles.Storekeeper, scenario.MainWarehouseId);
        long version = (await scenario.Documents.GetAsync(deliveryId, Ct)).Version;
        scenario.Host.SignInAs(userId, "sklad");

        // Act & Assert
        await Assert.ThrowsAsync<AccessDeniedException>(() => scenario.Posting.ReverseAsync(deliveryId, version, "Опит", Ct));
        await Assert.ThrowsAsync<AccessDeniedException>(() => scenario.CreateProductAsync(Ct));
    }

    [Fact]
    public async Task Product_DuplicateCodeOrBarcode_IsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long first = await scenario.CreateProductAsync(Ct, code: "ABC-1");
        long second = await scenario.CreateProductAsync(Ct);
        await scenario.Products.AddBarcodeAsync(first, "4006381333931", null, isPrimary: true, Ct);

        // Act
        DomainException code = await Assert.ThrowsAsync<DomainException>(() => scenario.CreateProductAsync(Ct, code: "abc-1"));
        DomainException barcode = await Assert.ThrowsAsync<DomainException>(() => scenario.Products.AddBarcodeAsync(second, "4006381333931", null, false, Ct));

        // Assert
        Assert.Contains("ABC-1", code.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("4006381333931", barcode.Message, StringComparison.Ordinal);
        Assert.Equal(first, (await scenario.Products.FindByBarcodeAsync("4006381333931", Ct))!.ProductId);
    }

    private static async Task<long> CreateUserAsync(StockScenario scenario, string userName, string roleName, long warehouseId)
    {
        IPasswordHasher hasher = scenario.Host.Get<IPasswordHasher>();
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        long roleId = await context.Roles.Where(r => r.Name == roleName).Select(r => r.Id).SingleAsync(Ct);
        var user = new User(userName, userName, hasher.Hash("Parola-2026!"), mustChangePassword: false);
        user.AssignRole(roleId);
        user.AllowWarehouse(warehouseId);
        context.Users.Add(user);
        await context.SaveChangesAsync(Ct);
        return user.Id;
    }
}
