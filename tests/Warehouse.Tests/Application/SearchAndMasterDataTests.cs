using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Catalog;
using Warehouse.Application.Common;
using Warehouse.Application.Documents;
using Warehouse.Application.Inventory;
using Warehouse.Application.Partners;
using Warehouse.Application.Security;
using Warehouse.Application.Stock;
using Warehouse.Application.Warehousing;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Security;
using Warehouse.Domain.Stock;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Application;

/// <summary>Етап 8: търсене по част от дума, филтри на списъците, номенклатури, складове и предложение за изписване.</summary>
public sealed class SearchAndMasterDataTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("мляко")]
    [InlineData("МЛЯКО")]
    [InlineData("прясно")]
    [InlineData("milk-01")]
    [InlineData("3800")]
    [InlineData("LOT-77")]
    [InlineData("Верея")]
    public async Task ProductSearch_ByPartOfNameCodeBarcodeBatchOrManufacturer_IgnoresCase(string text)
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long milk = await scenario.Products.CreateAsync(
            new ProductEditModel
            {
                Code = "MILK-01",
                Name = "Прясно мляко 3%",
                BaseUnitId = scenario.PieceUnitId,
                Manufacturer = "Верея",
                TracksBatches = true,
            },
            1.2m, 2.5m, Ct);
        await scenario.Products.AddBarcodeAsync(milk, "3800123456789", null, isPrimary: true, Ct);
        await scenario.ReceiveAsync(milk, 5m, 1.2m, Ct, batch: "LOT-77");
        await scenario.CreateProductAsync(Ct, code: "OTHER");

        // Act
        PagedResult<ProductListItemDto> result = await scenario.Products.SearchAsync(new ProductSearch { Text = text }, new PageRequest(), Ct);

        // Assert
        Assert.Equal(milk, Assert.Single(result.Items).Id);
    }

    [Fact]
    public async Task ProductSearch_BySerialNumberCategoryAndSupplier_FindsProduct()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        ICatalogReferenceService references = scenario.Host.Get<ICatalogReferenceService>();
        long category = await references.CreateCategoryAsync("Електроника", null, null, Ct);
        long laptop = await scenario.Products.CreateAsync(
            new ProductEditModel { Code = "NB-1", Name = "Лаптоп", BaseUnitId = scenario.PieceUnitId, CategoryId = category, DefaultSupplierId = scenario.SupplierId, TracksSerialNumbers = true },
            900m, 1200m, Ct);
        await scenario.ReceiveAsync(laptop, 1m, 900m, Ct, serial: "SN-ABC-123");
        await scenario.CreateProductAsync(Ct);

        // Act
        var bySerial = await scenario.Products.SearchAsync(new ProductSearch { Text = "abc-12" }, new PageRequest(), Ct);
        var byCategory = await scenario.Products.SearchAsync(new ProductSearch { CategoryId = category }, new PageRequest(), Ct);
        var bySupplier = await scenario.Products.SearchAsync(new ProductSearch { SupplierId = scenario.SupplierId }, new PageRequest(), Ct);

        // Assert
        Assert.Equal(laptop, Assert.Single(bySerial.Items).Id);
        Assert.Equal(laptop, Assert.Single(byCategory.Items).Id);
        Assert.Equal(laptop, Assert.Single(bySupplier.Items).Id);
    }

    [Fact]
    public async Task ProductSearch_Paging_ReturnsTotalAndRequestedPage()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        for (int i = 0; i < 7; i++)
        {
            await scenario.CreateProductAsync(Ct);
        }

        // Act
        var first = await scenario.Products.SearchAsync(new ProductSearch(), new PageRequest(0, 3), Ct);
        var last = await scenario.Products.SearchAsync(new ProductSearch(), new PageRequest(2, 3), Ct);

        // Assert
        Assert.Equal(7, first.TotalCount);
        Assert.Equal(3, first.Items.Count);
        Assert.Single(last.Items);
        Assert.Empty(first.Items.Select(p => p.Id).Intersect(last.Items.Select(p => p.Id)));
    }

    [Fact]
    public async Task Products_ShowStockAndAvailableQuantity_AfterDeliveryAndIssue()
    {
        // Arrange: доставка 20 и изписване 7 (контролният пример от заданието), плюс 5 броя във втори склад
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long moved = await scenario.CreateProductAsync(Ct, code: "MOVED");
        long untouched = await scenario.CreateProductAsync(Ct, code: "NEW");
        long second = await scenario.CreateWarehouseAsync("S2", Ct);
        await scenario.ReceiveAsync(moved, 20m, 2m, Ct);
        await scenario.IssueAsync(moved, 7m, Ct);

        // Act
        var afterIssue = await scenario.Products.SearchAsync(new ProductSearch(), new PageRequest(), Ct);
        await scenario.ReceiveAsync(moved, 5m, 2m, Ct, warehouseId: second);
        var twoWarehouses = await scenario.Products.SearchAsync(new ProductSearch(), new PageRequest(), Ct);
        ProductDetailsDto details = await scenario.Products.GetAsync(moved, Ct);

        // Assert
        Assert.Equal(13m, afterIssue.Items.Single(p => p.Id == moved).StockQuantity);
        Assert.Equal(13m, afterIssue.Items.Single(p => p.Id == moved).AvailableQuantity);
        Assert.Equal(0m, afterIssue.Items.Single(p => p.Id == untouched).StockQuantity);
        Assert.Equal(18m, twoWarehouses.Items.Single(p => p.Id == moved).StockQuantity);
        Assert.Equal(18m, details.StockQuantity);
        Assert.Equal(18m, details.AvailableQuantity);
    }

    [Fact]
    public async Task ProductSearch_BlockedAndReservedStock_IsNotAvailable()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long product = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(product, 10m, 1m, Ct);
        await using (WarehouseDbContext context = await scenario.OpenContextAsync(Ct))
        {
            StockBalance balance = await context.StockBalances.SingleAsync(b => b.ProductId == product, Ct);
            balance.Reserve(4m);
            var blocked = new StockBalance(balance.Key with { Status = StockStatus.Blocked });
            blocked.Increase(3m, 3m);
            context.StockBalances.Add(blocked);
            await context.SaveChangesAsync(Ct);
        }

        // Act
        ProductListItemDto item = Assert.Single((await scenario.Products.SearchAsync(new ProductSearch(), new PageRequest(), Ct)).Items);

        // Assert
        Assert.Equal(13m, item.StockQuantity);
        Assert.Equal(6m, item.AvailableQuantity);
    }

    [Fact]
    public async Task ProductSearch_UserWithOneWarehouse_SeesOnlyItsStock()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long product = await scenario.CreateProductAsync(Ct);
        long second = await scenario.CreateWarehouseAsync("S2", Ct);
        await scenario.ReceiveAsync(product, 13m, 1m, Ct);
        await scenario.ReceiveAsync(product, 5m, 1m, Ct, warehouseId: second);
        long viewerRole;
        await using (WarehouseDbContext context = await scenario.OpenContextAsync(Ct))
        {
            viewerRole = await context.Roles.Where(r => r.Name == SystemRoles.Viewer).Select(r => r.Id).SingleAsync(Ct);
        }

        long viewer = await scenario.Host.Get<IUserAdministrationService>().CreateAsync(
            new UserEditModel { UserName = "viewer", FullName = "Наблюдател", RoleIds = new[] { viewerRole }, WarehouseIds = new[] { second } },
            "Viewer-Pass-2026", Ct);
        scenario.Host.SignInAs(viewer, "viewer");

        // Act
        ProductListItemDto item = Assert.Single((await scenario.Products.SearchAsync(new ProductSearch(), new PageRequest(), Ct)).Items);

        // Assert
        Assert.Equal(5m, item.StockQuantity);
        Assert.Equal(5m, (await scenario.Products.GetAsync(product, Ct)).StockQuantity);
    }

    [Fact]
    public async Task PartnerSearch_ByRoleTextAndActivity()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IPartnerService partners = scenario.Host.Get<IPartnerService>();
        long both = await partners.CreateAsync(
            new PartnerEditModel { Code = "P-BOTH", Type = PartnerType.LegalEntity, Name = "Търговия и доставки АД", City = "Пловдив", IsSupplier = true, IsCustomer = true }, Ct);
        PartnerDetailsDto details = await partners.GetAsync(both, Ct);

        // Act
        var suppliers = await partners.SearchAsync(new PartnerSearch(IsSupplier: true), new PageRequest(), Ct);
        var customers = await partners.SearchAsync(new PartnerSearch(IsCustomer: true), new PageRequest(), Ct);
        var byCity = await partners.SearchAsync(new PartnerSearch("пловдив"), new PageRequest(), Ct);
        await partners.SetActiveAsync(both, details.Version, isActive: false, Ct);
        var activeOnly = await partners.SearchAsync(new PartnerSearch("Търговия"), new PageRequest(), Ct);
        var withInactive = await partners.SearchAsync(new PartnerSearch("Търговия", IncludeInactive: true), new PageRequest(), Ct);

        // Assert
        Assert.Equal(2, suppliers.TotalCount);
        Assert.Equal(2, customers.TotalCount);
        Assert.Equal(both, Assert.Single(byCity.Items).Id);
        Assert.Empty(activeOnly.Items);
        Assert.False(Assert.Single(withInactive.Items).IsActive);
    }

    [Fact]
    public async Task InactivePartner_CannotBeUsedInNewDocument()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IPartnerService partners = scenario.Host.Get<IPartnerService>();
        await partners.SetActiveAsync(scenario.SupplierId, (await partners.GetAsync(scenario.SupplierId, Ct)).Version, isActive: false, Ct);

        // Act
        Task Create() => scenario.Documents.CreateDraftAsync(scenario.Delivery(), Ct);

        // Assert
        await Assert.ThrowsAsync<DomainException>(Create);
    }

    [Fact]
    public async Task DocumentSearch_FiltersByTypeStatusPeriodAndText()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.PostAsync(scenario.Delivery() with { ExternalNumber = "INV-2026-555" }, Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 5m, UnitPrice = 1m });
        await scenario.DraftAsync(scenario.Sale(), Ct, new DocumentLineModel { ProductId = productId, Quantity = 1m });

        // Act
        var deliveries = await scenario.Documents.SearchAsync(new DocumentSearch { Types = new[] { DocumentType.SupplierDelivery } }, new PageRequest(), Ct);
        var drafts = await scenario.Documents.SearchAsync(new DocumentSearch { Status = DocumentStatus.Draft }, new PageRequest(), Ct);
        var byExternal = await scenario.Documents.SearchAsync(new DocumentSearch { Text = "2026-555" }, new PageRequest(), Ct);
        var future = await scenario.Documents.SearchAsync(new DocumentSearch { From = StockScenario.Today.AddDays(1) }, new PageRequest(), Ct);

        // Assert
        Assert.Equal(DocumentType.SupplierDelivery, Assert.Single(deliveries.Items).Type);
        Assert.Equal(DocumentType.Sale, Assert.Single(drafts.Items).Type);
        Assert.Single(byExternal.Items);
        Assert.Empty(future.Items);
    }

    [Fact]
    public async Task UpdateProduct_ChangesDetailsAndRejectsDuplicateCode()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long first = await scenario.CreateProductAsync(Ct, code: "A-1");
        await scenario.CreateProductAsync(Ct, code: "A-2");
        ProductDetailsDto details = await scenario.Products.GetAsync(first, Ct);

        // Act
        await scenario.Products.UpdateAsync(first, details.Version, details.Data with { Name = "Ново име", MinQuantity = 3m }, Ct);
        ProductDetailsDto updated = await scenario.Products.GetAsync(first, Ct);
        Task Duplicate() => scenario.Products.UpdateAsync(first, updated.Version, updated.Data with { Code = "a-2" }, Ct);
        Task Stale() => scenario.Products.UpdateAsync(first, details.Version, details.Data with { Name = "Старо" }, Ct);

        // Assert
        Assert.Equal("Ново име", updated.Data.Name);
        Assert.Equal(3m, updated.Data.MinQuantity);
        await Assert.ThrowsAsync<DomainException>(Duplicate);
        await Assert.ThrowsAsync<ConcurrencyConflictException>(Stale);
    }

    [Fact]
    public async Task Warehouse_UpdateDeactivateAndAllowedUsers()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IWarehouseService warehouses = scenario.Warehouses;
        long emptyId = await scenario.CreateWarehouseAsync("W2", Ct);
        long stockedId = await scenario.CreateWarehouseAsync("W3", Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 1m, 1m, Ct, warehouseId: stockedId);
        WarehouseDto empty = (await warehouses.GetWarehousesAsync(includeInactive: true, Ct)).Single(w => w.Id == emptyId);
        WarehouseDto stocked = (await warehouses.GetWarehousesAsync(includeInactive: true, Ct)).Single(w => w.Id == stockedId);

        // Act
        await warehouses.UpdateWarehouseAsync(emptyId, empty.Version, new WarehouseEditModel("W2", "Склад Варна", "Варна", "Иван"), Ct);
        WarehouseDto renamed = (await warehouses.GetWarehousesAsync(includeInactive: true, Ct)).Single(w => w.Id == emptyId);
        await warehouses.SetWarehouseActiveAsync(emptyId, renamed.Version, isActive: false, Ct);
        Task DeactivateStocked() => warehouses.SetWarehouseActiveAsync(stockedId, stocked.Version, isActive: false, Ct);
        await warehouses.SetAllowedUsersAsync(stockedId, new long[] { 1 }, Ct);

        // Assert
        Assert.Equal("Склад Варна", renamed.Name);
        Assert.DoesNotContain(await warehouses.GetWarehousesAsync(includeInactive: false, Ct), w => w.Id == emptyId);
        await Assert.ThrowsAsync<DomainException>(DeactivateStocked);
        Assert.Equal(new long[] { 1 }, await warehouses.GetAllowedUsersAsync(stockedId, Ct));
    }

    [Fact]
    public async Task Location_WithStock_CannotBeDeactivated_EmptyOneCan()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long used = await scenario.Warehouses.CreateLocationAsync(scenario.MainWarehouseId, null, "A", null, Ct);
        long free = await scenario.Warehouses.CreateLocationAsync(scenario.MainWarehouseId, null, "B", null, Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 2m, 1m, Ct, locationId: used);
        var locations = await scenario.Warehouses.GetLocationsAsync(scenario.MainWarehouseId, includeInactive: true, Ct);

        // Act
        Task DeactivateUsed() => scenario.Warehouses.SetLocationActiveAsync(used, locations.Single(l => l.Id == used).Version, isActive: false, Ct);
        await scenario.Warehouses.SetLocationActiveAsync(free, locations.Single(l => l.Id == free).Version, isActive: false, Ct);
        Task DuplicateCode() => scenario.Warehouses.CreateLocationAsync(scenario.MainWarehouseId, null, "a", null, Ct);

        // Assert
        await Assert.ThrowsAsync<DomainException>(DeactivateUsed);
        Assert.DoesNotContain(await scenario.Warehouses.GetLocationsAsync(scenario.MainWarehouseId, includeInactive: false, Ct), l => l.Id == free);
        await Assert.ThrowsAsync<DomainException>(DuplicateCode);
    }

    [Fact]
    public async Task SuggestAllocation_ProposesFefoAndReportsShortage()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct, batches: true, expiry: true);
        await scenario.ReceiveAsync(productId, 5m, 1m, Ct, batch: "LATE", expiry: StockScenario.Today.AddDays(90));
        await scenario.ReceiveAsync(productId, 3m, 1m, Ct, batch: "SOON", expiry: StockScenario.Today.AddDays(5));

        // Act
        AllocationProposalDto proposal = await scenario.Stock.SuggestAllocationAsync(scenario.MainWarehouseId, productId, 10m, StockScenario.Today, Ct);
        var batches = await scenario.Stock.GetBatchesAsync(productId, Ct);

        // Assert
        Assert.Equal("SOON", proposal.Suggestions[0].BatchNumber);
        Assert.Equal(3m, proposal.Suggestions[0].Quantity);
        Assert.Equal("LATE", proposal.Suggestions[1].BatchNumber);
        Assert.Equal(5m, proposal.Suggestions[1].Quantity);
        Assert.Equal(2m, proposal.Shortage);
        Assert.Equal(2, batches.Count);
        Assert.Equal(8m, batches.Sum(b => b.Quantity));
    }

    [Fact]
    public async Task Reservation_WithoutValiditySetting_NeverExpires()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 10m, 1m, Ct);
        await scenario.PostAsync(
            new DocumentHeaderModel { Type = DocumentType.Reservation, DocumentDate = StockScenario.Today, SourceWarehouseId = scenario.MainWarehouseId, PartnerId = scenario.CustomerId },
            Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 6m });

        // Act
        scenario.Host.Clock.Advance(TimeSpan.FromDays(400));
        int expired = await scenario.Stock.ExpireReservationsAsync(Ct);

        // Assert
        Assert.Equal(0, expired);
        Assert.Null(Assert.Single(await scenario.Stock.GetReservationsAsync(scenario.MainWarehouseId, productId, activeOnly: true, Ct)).ExpiresAtUtc);
    }

    [Fact]
    public async Task ExpireReservations_AfterValidity_FreesReservedQuantity()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        await scenario.SetSettingAsync(Warehouse.Domain.Settings.SettingKeys.ReservationValidityDays, "30", Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 10m, 1m, Ct);
        await scenario.PostAsync(
            new DocumentHeaderModel { Type = DocumentType.Reservation, DocumentDate = StockScenario.Today, SourceWarehouseId = scenario.MainWarehouseId, PartnerId = scenario.CustomerId },
            Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 6m });
        Assert.Equal(6m, (await scenario.TotalsAsync(productId, Ct)).Reserved);

        // Act
        scenario.Host.Clock.Advance(TimeSpan.FromDays(29));
        int none = await scenario.Stock.ExpireReservationsAsync(Ct);
        scenario.Host.Clock.Advance(TimeSpan.FromDays(2));
        int expired = await scenario.Stock.ExpireReservationsAsync(Ct);

        // Assert
        Assert.Equal(0, none);
        Assert.Equal(1, expired);
        Assert.Equal(0m, (await scenario.TotalsAsync(productId, Ct)).Reserved);
        Assert.Empty(await scenario.Stock.GetReservationsAsync(scenario.MainWarehouseId, productId, activeOnly: true, Ct));
    }

    [Fact]
    public async Task Inventory_UnexpectedItemFound_IsPostedAsSurplus()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long counted = await scenario.CreateProductAsync(Ct);
        long found = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(counted, 2m, 5m, Ct);
        long inventoryId = await scenario.Inventory.CreateAsync(
            new InventoryCreateModel(scenario.MainWarehouseId, StockScenario.Today, InventoryScopeType.Warehouse, new InventoryScope(), IsBlindCount: true, null), Ct);
        await scenario.Inventory.FreezeAsync(inventoryId, (await scenario.Inventory.GetAsync(inventoryId, Ct)).Version, Ct);
        InventoryDto frozen = await scenario.Inventory.GetAsync(inventoryId, Ct);

        // Act
        await scenario.Inventory.RecordCountAsync(inventoryId, frozen.Lines.Single(l => l.ProductId == counted).Id, 2m, Ct);
        long lineId = await scenario.Inventory.AddUnexpectedItemAsync(inventoryId, found, null, null, null, Ct);
        await scenario.Inventory.RecordCountAsync(inventoryId, lineId, 3m, Ct);
        await scenario.Inventory.FinishCountingAsync(inventoryId, (await scenario.Inventory.GetAsync(inventoryId, Ct)).Version, Ct);
        InventoryApprovalResult result = await scenario.Inventory.ApproveAsync(inventoryId, (await scenario.Inventory.GetAsync(inventoryId, Ct)).Version, Ct);

        // Assert
        Assert.Equal(0m, result.ShortageValue);
        Assert.Equal(3m, (await scenario.TotalsAsync(found, Ct)).Quantity);
        Assert.Equal(2m, (await scenario.TotalsAsync(counted, Ct)).Quantity);
    }
}
