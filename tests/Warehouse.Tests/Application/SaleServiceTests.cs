using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Catalog;
using Warehouse.Application.Common;
using Warehouse.Application.Documents;
using Warehouse.Application.Sales;
using Warehouse.Application.Security;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Security;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Application;

/// <summary>Бърза продажба: намиране на артикул с едно поле и запис на цялата продажба наведнъж.</summary>
public sealed class SaleServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sell_WithoutCustomer_PostsSaleToRetailCustomerAndDecreasesStock()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        ISaleService sales = scenario.Host.Get<ISaleService>();
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 20m, 10m, Ct);

        // Act
        SaleResultDto first = await sales.SellAsync(Sale(scenario, null, Line(scenario, productId, 7m)), Ct);
        SaleResultDto second = await sales.SellAsync(Sale(scenario, null, Line(scenario, productId, 1m)), Ct);

        // Assert
        Assert.True(first.IsPosted);
        Assert.StartsWith("PRD-2026-", first.Number, StringComparison.Ordinal);
        Assert.Equal(12m, (await scenario.TotalsAsync(productId, Ct)).Quantity);
        DocumentDto document = await scenario.Documents.GetAsync(first.DocumentId, Ct);
        Assert.Equal((DocumentType.Sale, DocumentStatus.Posted, 105m), (document.Header.Type, document.Status, document.TotalNetAmount));
        Assert.Equal(StockScenario.Today, document.Header.DocumentDate);
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        var retail = await context.BusinessPartners.SingleAsync(p => p.Code == ISaleService.RetailCustomerCode, Ct);
        Assert.Equal(retail.Id, document.Header.PartnerId);
        Assert.Equal(retail.Id, (await scenario.Documents.GetAsync(second.DocumentId, Ct)).Header.PartnerId);
    }

    [Fact]
    public async Task Sell_MoreThanAvailable_SavesNothing()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long enough = await scenario.CreateProductAsync(Ct);
        long scarce = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(enough, 10m, 1m, Ct);
        await scenario.ReceiveAsync(scarce, 2m, 1m, Ct);

        // Act
        DomainException error = await Assert.ThrowsAsync<DomainException>(() => scenario.Host.Get<ISaleService>().SellAsync(
            Sale(scenario, null, Line(scenario, enough, 1m), Line(scenario, scarce, 3m)), Ct));

        // Assert: няма документ, няма служебен клиент и наличностите са същите
        Assert.Contains("Недостатъчна наличност", error.Message, StringComparison.Ordinal);
        Assert.Equal(10m, (await scenario.TotalsAsync(enough, Ct)).Quantity);
        Assert.Equal(2m, (await scenario.TotalsAsync(scarce, Ct)).Quantity);
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        Assert.False(await context.StockDocuments.AnyAsync(d => d.Type == DocumentType.Sale, Ct));
        Assert.False(await context.BusinessPartners.AnyAsync(p => p.Code == ISaleService.RetailCustomerCode, Ct));
    }

    [Fact]
    public async Task Sell_KeepsPriceShownToCustomerAndSelectedCustomer()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 5m, 1m, Ct);

        // Act
        SaleResultDto result = await scenario.Host.Get<ISaleService>().SellAsync(
            Sale(scenario, scenario.CustomerId, Line(scenario, productId, 2m) with { UnitPrice = 14m }), Ct);

        // Assert
        DocumentDto document = await scenario.Documents.GetAsync(result.DocumentId, Ct);
        Assert.Equal(scenario.CustomerId, document.Header.PartnerId);
        Assert.Equal(28m, document.TotalNetAmount);
    }

    [Fact]
    public async Task Sell_WithoutPostPermission_LeavesDraftAndStockUnchanged()
    {
        // Arrange: складовият служител въвежда изписвания, но не ги приключва
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 5m, 1m, Ct);
        await SignInWithRoleAsync(scenario, SystemRoles.Storekeeper, scenario.MainWarehouseId);

        // Act
        SaleResultDto result = await scenario.Host.Get<ISaleService>().SellAsync(Sale(scenario, null, Line(scenario, productId, 2m)), Ct);

        // Assert
        Assert.False(result.IsPosted);
        Assert.Null(result.Number);
        Assert.Equal(DocumentStatus.Draft, (await scenario.Documents.GetAsync(result.DocumentId, Ct)).Status);
        Assert.Equal(5m, (await scenario.TotalsAsync(productId, Ct)).Quantity);
    }

    [Fact]
    public async Task Sell_WithoutEditPermissionOrWarehouseAccess_IsDenied()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        ISaleService sales = scenario.Host.Get<ISaleService>();
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 5m, 1m, Ct);
        long otherWarehouse = await scenario.CreateWarehouseAsync("W2", Ct);

        // Act, Assert
        await SignInWithRoleAsync(scenario, SystemRoles.Viewer, scenario.MainWarehouseId);
        await Assert.ThrowsAsync<AccessDeniedException>(() => sales.SellAsync(Sale(scenario, null, Line(scenario, productId, 1m)), Ct));
        await SignInWithRoleAsync(scenario, SystemRoles.Storekeeper, otherWarehouse);
        await Assert.ThrowsAsync<AccessDeniedException>(() => sales.SellAsync(Sale(scenario, null, Line(scenario, productId, 1m)), Ct));
        await Assert.ThrowsAsync<AccessDeniedException>(() => sales.FindItemsAsync("Артикул", scenario.MainWarehouseId, Ct));
    }

    [Fact]
    public async Task FindItems_ByBarcodeCodeAndPartOfName()
    {
        // Arrange: баркодът на кашона е с единица „кашон“ = 12 бр
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        ISaleService sales = scenario.Host.Get<ISaleService>();
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.CreateProductAsync(Ct);
        ICatalogReferenceService references = scenario.Host.Get<ICatalogReferenceService>();
        long boxId = (await references.GetUnitsAsync(false, Ct)).First(u => u.Id != scenario.PieceUnitId && u.Id != scenario.KilogramUnitId).Id;
        await scenario.Products.AddUnitAsync(productId, boxId, 12m, false, false, Ct);
        ProductUnitDto box = Assert.Single((await scenario.Products.GetAsync(productId, Ct)).Units);
        await scenario.Products.AddBarcodeAsync(productId, "3800000000017", null, true, Ct);
        await scenario.Products.AddBarcodeAsync(productId, "3800000000024", box.ProductUnitId, false, Ct);
        await scenario.ReceiveAsync(productId, 30m, 10m, Ct);

        // Act
        SaleItemDto piece = Assert.Single(await sales.FindItemsAsync(" 3800000000017 ", scenario.MainWarehouseId, Ct));
        SaleItemDto carton = Assert.Single(await sales.FindItemsAsync("3800000000024", scenario.MainWarehouseId, Ct));
        SaleItemDto byCode = Assert.Single(await sales.FindItemsAsync("p001", scenario.MainWarehouseId, Ct));
        IReadOnlyList<SaleItemDto> byName = await sales.FindItemsAsync("АРТИК", scenario.MainWarehouseId, Ct);
        IReadOnlyList<SaleItemDto> unknown = await sales.FindItemsAsync("9999", scenario.MainWarehouseId, Ct);

        // Assert
        Assert.Equal((productId, 15m, 30m), (piece.ProductId, piece.UnitPrice, piece.Available));
        Assert.Equal((boxId, 180m, 2.5m), (carton.UnitId, carton.UnitPrice, carton.Available));
        Assert.Equal(productId, byCode.ProductId);
        Assert.Equal(2, byName.Count);
        Assert.Empty(unknown);
    }

    [Fact]
    public async Task FindItems_AvailableExcludesExpiredReservedAndOtherWarehouses()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        ISaleService sales = scenario.Host.Get<ISaleService>();
        long productId = await scenario.CreateProductAsync(Ct, batches: true, expiry: true);
        long otherWarehouse = await scenario.CreateWarehouseAsync("W2", Ct);
        await scenario.ReceiveAsync(productId, 4m, 1m, Ct, batch: "OLD", expiry: StockScenario.Today.AddDays(-1));
        await scenario.ReceiveAsync(productId, 6m, 1m, Ct, batch: "NEW", expiry: StockScenario.Today.AddDays(30));
        await scenario.ReceiveAsync(productId, 50m, 1m, Ct, warehouseId: otherWarehouse, batch: "NEW", expiry: StockScenario.Today.AddDays(30));
        await scenario.PostAsync(
            new DocumentHeaderModel { Type = DocumentType.Reservation, DocumentDate = StockScenario.Today, SourceWarehouseId = scenario.MainWarehouseId, PartnerId = scenario.CustomerId },
            Ct, new DocumentLineModel { ProductId = productId, Quantity = 1m });

        // Act
        SaleItemDto item = Assert.Single(await sales.FindItemsAsync("P001", scenario.MainWarehouseId, Ct));
        await sales.SellAsync(Sale(scenario, null, Line(scenario, productId, item.Available)), Ct);

        // Assert: показаното като свободно наистина може да се продаде, а изтеклата партида остава
        Assert.Equal(5m, item.Available);
        Assert.Equal((5m, 1m), ((await scenario.TotalsAsync(productId, Ct)).Quantity, (await scenario.TotalsAsync(productId, Ct)).Reserved));
    }

    [Fact]
    public async Task SerialProduct_IsFoundPerSerialAndSoldByIt()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        ISaleService sales = scenario.Host.Get<ISaleService>();
        long productId = await scenario.CreateProductAsync(Ct, serials: true);
        SaleItemDto withoutStock = Assert.Single(await sales.FindItemsAsync("P001", scenario.MainWarehouseId, Ct));
        await scenario.ReceiveAsync(productId, 1m, 1m, Ct, serial: "SN-1");
        await scenario.ReceiveAsync(productId, 1m, 1m, Ct, serial: "SN-2");

        // Act
        IReadOnlyList<SaleItemDto> byName = await sales.FindItemsAsync("P001", scenario.MainWarehouseId, Ct);
        SaleItemDto scanned = Assert.Single(await sales.FindItemsAsync("SN-2", scenario.MainWarehouseId, Ct));
        await sales.SellAsync(Sale(scenario, null, Line(scenario, productId, 1m) with { SerialNumberId = scanned.SerialNumberId }), Ct);
        SaleItemDto left = Assert.Single(await sales.FindItemsAsync("P001", scenario.MainWarehouseId, Ct));

        // Assert
        Assert.True(withoutStock is { TracksSerialNumbers: true, SerialNumberId: null, Available: 0m });
        Assert.Collection(byName, i => Assert.Equal("SN-1", i.Serial), i => Assert.Equal("SN-2", i.Serial));
        Assert.Equal("SN-1", left.Serial);
    }

    private static SaleModel Sale(StockScenario scenario, long? customerId, params SaleLineModel[] lines) => new(scenario.MainWarehouseId, customerId, lines);

    private static SaleLineModel Line(StockScenario scenario, long productId, decimal quantity) => new(productId, scenario.PieceUnitId, quantity, null, null);

    private static async Task SignInWithRoleAsync(StockScenario scenario, string role, long warehouseId)
    {
        scenario.Host.SignInAs(1, "admin");
        long roleId;
        await using (WarehouseDbContext context = await scenario.OpenContextAsync(Ct))
        {
            roleId = await context.Roles.Where(r => r.Name == role).Select(r => r.Id).SingleAsync(Ct);
        }

        string userName = $"user{Guid.NewGuid():N}"[..12];
        long userId = await scenario.Host.Get<IUserAdministrationService>().CreateAsync(
            new UserEditModel { UserName = userName, FullName = role, RoleIds = new[] { roleId }, WarehouseIds = new[] { warehouseId } }, "Parola-2026-x", Ct);
        scenario.Host.SignInAs(userId, userName);
    }
}
