using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Catalog;
using Warehouse.Application.Common;
using Warehouse.Application.Documents;
using Warehouse.Application.Stock;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Security;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Application.Stock;

/// <summary>
/// Етап 8: допълнителни интеграционни сценарии – закръгляне при остойностяване, статуси на стоката, връщания,
/// корекции, мерни единици, сторниране на трансфер, едновременно приключване и права на наблюдател.
/// </summary>
public sealed class StockScenarioTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WeightedAverage_IssuingWholeStockInParts_LeavesNoValueAndLosesNoCent()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 1m, 10.00m, Ct);
        await scenario.ReceiveAsync(productId, 2m, 10.01m, Ct);

        // Act
        await scenario.IssueAsync(productId, 1m, Ct);
        await scenario.IssueAsync(productId, 1m, Ct);
        await scenario.IssueAsync(productId, 1m, Ct);

        // Assert
        Assert.Equal((0m, 0m, 0m), await scenario.TotalsAsync(productId, Ct));
        var movements = await scenario.Stock.GetMovementsAsync(productId, null, null, null, Ct);
        Assert.Equal(30.02m, movements.Sum(m => m.InValue));
        Assert.Equal(30.02m, movements.Sum(m => m.OutValue));
        Assert.All(movements.Where(m => m.Direction == MovementDirection.Out), m => Assert.Equal(decimal.Round(m.OutValue ?? 0m, 2), m.OutValue));
    }

    [Fact]
    public async Task Fifo_IssuingLayerWithRoundedPriceInParts_LeavesNoValue()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        await scenario.UseFifoAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 3m, 3.3333m, Ct);
        decimal received = (await scenario.TotalsAsync(productId, Ct)).Value;

        // Act
        await scenario.IssueAsync(productId, 1m, Ct);
        await scenario.IssueAsync(productId, 2m, Ct);

        // Assert
        Assert.Equal((0m, 0m, 0m), await scenario.TotalsAsync(productId, Ct));
        var movements = await scenario.Stock.GetMovementsAsync(productId, null, null, null, Ct);
        Assert.Equal(received, movements.Sum(m => m.OutValue));
    }

    [Fact]
    public async Task DamagedStock_CannotBeIssuedNormally_ButCanBeScrapped()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 5m, 4m, Ct);
        await scenario.PostAsync(
            new DocumentHeaderModel { Type = DocumentType.LocationMove, DocumentDate = StockScenario.Today, SourceWarehouseId = scenario.MainWarehouseId },
            Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 2m, TargetStockStatus = StockStatus.Damaged });

        // Act
        Task IssueDamaged() => scenario.PostAsync(scenario.InternalIssue(), Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 1m, StockStatus = StockStatus.Damaged });
        Task IssueMoreThanAvailable() => scenario.IssueAsync(productId, 4m, Ct);
        await scenario.PostAsync(
            new DocumentHeaderModel
            {
                Type = DocumentType.Scrap,
                DocumentDate = StockScenario.Today,
                SourceWarehouseId = scenario.MainWarehouseId,
                Notes = "Счупени при разтоварване",
            },
            Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 2m, StockStatus = StockStatus.Damaged });

        // Assert
        await Assert.ThrowsAsync<DomainException>(IssueDamaged);
        await Assert.ThrowsAsync<DomainException>(IssueMoreThanAvailable);
        Assert.Equal((3m, 12.00m, 0m), await scenario.TotalsAsync(productId, Ct));
        var balances = await scenario.Stock.GetBalancesAsync(new StockSearch { ProductId = productId }, Ct);
        Assert.All(balances, b => Assert.Equal(StockStatus.Available, b.Status));
    }

    [Fact]
    public async Task Scrap_WithoutReason_IsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 5m, 4m, Ct);
        (long id, long version) = await scenario.DraftAsync(
            new DocumentHeaderModel { Type = DocumentType.Scrap, DocumentDate = StockScenario.Today, SourceWarehouseId = scenario.MainWarehouseId },
            Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 1m });

        // Act
        Task Post() => scenario.Posting.PostAsync(id, version, Ct);

        // Assert
        await Assert.ThrowsAsync<DomainException>(Post);
        Assert.Equal(5m, (await scenario.TotalsAsync(productId, Ct)).Quantity);
    }

    [Fact]
    public async Task CustomerAndSupplierReturns_ChangeStockAtCost()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 10m, 5m, Ct);
        await scenario.PostAsync(scenario.Sale(), Ct, new DocumentLineModel { ProductId = productId, Quantity = 4m, UnitPrice = 9m });

        // Act
        await scenario.PostAsync(
            new DocumentHeaderModel { Type = DocumentType.CustomerReturn, DocumentDate = StockScenario.Today, TargetWarehouseId = scenario.MainWarehouseId, PartnerId = scenario.CustomerId },
            Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 1m, UnitPrice = 9m });
        await scenario.PostAsync(
            new DocumentHeaderModel { Type = DocumentType.SupplierReturn, DocumentDate = StockScenario.Today, SourceWarehouseId = scenario.MainWarehouseId, PartnerId = scenario.SupplierId },
            Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 2m });

        // Assert
        // 10 − 4 + 1 − 2 = 5 бр. по себестойност 5,00 (продажната цена 9,00 не влияе на стойността на склада).
        Assert.Equal((5m, 25.00m, 0m), await scenario.TotalsAsync(productId, Ct));
    }

    [Fact]
    public async Task StockCorrection_RequiresReasonAndChangesStockInBothDirections()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 10m, 2m, Ct);
        DocumentHeaderModel Correction(string? notes) => new()
        {
            Type = DocumentType.StockCorrection,
            DocumentDate = StockScenario.Today,
            SourceWarehouseId = scenario.MainWarehouseId,
            Notes = notes,
        };

        // Act
        Task WithoutReason() => scenario.PostAsync(Correction(null), Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 1m, Direction = MovementDirection.Out });
        await scenario.PostAsync(Correction("Намерени при подреждане"), Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 3m, Direction = MovementDirection.In });
        await scenario.PostAsync(Correction("Грешно отчетени"), Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 1m, Direction = MovementDirection.Out });

        // Assert
        await Assert.ThrowsAsync<DomainException>(WithoutReason);
        Assert.Equal((12m, 24.00m, 0m), await scenario.TotalsAsync(productId, Ct));
    }

    [Fact]
    public async Task AdditionalUnit_LineInCartons_IsConvertedToBaseQuantity()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        long cartonId;
        await using (WarehouseDbContext context = await scenario.OpenContextAsync(Ct))
        {
            cartonId = await context.UnitsOfMeasure.Where(u => u.Name == "Кашон").Select(u => u.Id).SingleAsync(Ct);
        }

        await scenario.Products.AddUnitAsync(productId, cartonId, 12m, isDefaultForPurchase: true, isDefaultForSale: false, Ct);

        // Act
        await scenario.PostAsync(scenario.Delivery(), Ct, new DocumentLineModel { ProductId = productId, Quantity = 2m, UnitId = cartonId, UnitPrice = 60m });

        // Assert
        // 2 кашона × 12 бр. = 24 бр.; цената 60,00 е за кашон, т.е. 5,00 за брой.
        Assert.Equal((24m, 120.00m, 0m), await scenario.TotalsAsync(productId, Ct));
    }

    [Fact]
    public async Task CustomUnit_CanBeCreatedAndUsedAsBaseUnit_ButDuplicateCodeIsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        ICatalogReferenceService references = scenario.Host.Get<ICatalogReferenceService>();

        // Act
        long rollId = await references.CreateUnitAsync("рол", "Ролка", 0, Ct);
        Task Duplicate() => references.CreateUnitAsync("РОЛ", "Друга ролка", 0, Ct);
        long productId = await scenario.Products.CreateAsync(
            new ProductEditModel { Code = "TAPE", Name = "Тиксо", BaseUnitId = rollId }, 1m, 2m, Ct);
        await scenario.ReceiveAsync(productId, 6m, 1m, Ct);

        // Assert
        await Assert.ThrowsAsync<DomainException>(Duplicate);
        Assert.Equal(6m, (await scenario.TotalsAsync(productId, Ct)).Quantity);
        Assert.Contains(await references.GetUnitsAsync(includeInactive: false, Ct), u => u.Id == rollId);
    }

    [Fact]
    public async Task Transfer_Reversed_ReturnsStockToSourceWarehouse()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long secondId = await scenario.CreateWarehouseAsync("W2", Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 10m, 3m, Ct);
        long transferId = await scenario.PostAsync(
            new DocumentHeaderModel { Type = DocumentType.Transfer, DocumentDate = StockScenario.Today, SourceWarehouseId = scenario.MainWarehouseId, TargetWarehouseId = secondId },
            Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 4m });
        long version = (await scenario.Documents.GetAsync(transferId, Ct)).Version;

        // Act
        await scenario.Posting.ReverseAsync(transferId, version, "Грешен склад получател", Ct);

        // Assert
        Assert.Equal((10m, 30.00m, 0m), await scenario.TotalsAsync(productId, Ct));
        Assert.Equal((0m, 0m, 0m), await scenario.TotalsAsync(productId, Ct, secondId));
        Assert.Equal(DocumentStatus.Reversed, (await scenario.Documents.GetAsync(transferId, Ct)).Status);
    }

    [Fact]
    public async Task Transfer_SerialNumber_MovesToTargetWarehouseAndStaysUnique()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long secondId = await scenario.CreateWarehouseAsync("W2", Ct);
        long productId = await scenario.CreateProductAsync(Ct, serials: true);
        await scenario.ReceiveAsync(productId, 1m, 500m, Ct, serial: "SN-001");
        long serialId = Assert.Single(await scenario.Stock.GetSerialNumbersAsync(productId, inStockOnly: true, Ct)).Id;

        // Act
        await scenario.PostAsync(
            new DocumentHeaderModel { Type = DocumentType.Transfer, DocumentDate = StockScenario.Today, SourceWarehouseId = scenario.MainWarehouseId, TargetWarehouseId = secondId },
            Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 1m, SerialNumberId = serialId });
        Task ReceiveSameSerialAgain() => scenario.ReceiveAsync(productId, 1m, 500m, Ct, serial: "SN-001");

        // Assert
        SerialNumberDto serial = Assert.Single(await scenario.Stock.GetSerialNumbersAsync(productId, inStockOnly: true, Ct));
        Assert.Equal(secondId, serial.WarehouseId);
        Assert.Equal((1m, 500.00m, 0m), await scenario.TotalsAsync(productId, Ct, secondId));
        await Assert.ThrowsAsync<DomainException>(ReceiveSameSerialAgain);
    }

    [Fact]
    public async Task Post_SameDocumentInParallel_ChangesStockOnlyOnce()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        (long id, long version) = await scenario.DraftAsync(scenario.Delivery(), Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 5m, UnitPrice = 2m });

        // Act
        Task<string>[] attempts =
        {
            Task.Run(() => scenario.Posting.PostAsync(id, version, Ct), Ct),
            Task.Run(() => scenario.Posting.PostAsync(id, version, Ct), Ct),
        };
        try
        {
            await Task.WhenAll(attempts);
        }
        catch (Exception ex) when (ex is DomainException or ConcurrencyConflictException or DbUpdateException or Microsoft.Data.Sqlite.SqliteException)
        {
            // Очаквано: второто приключване трябва да бъде отказано.
        }

        // Assert
        Assert.Equal(1, attempts.Count(t => t.IsCompletedSuccessfully));
        Assert.Equal((5m, 10.00m, 0m), await scenario.TotalsAsync(productId, Ct));
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        Assert.Equal(1, await context.StockMovements.CountAsync(m => m.ProductId == productId, Ct));
    }

    [Fact]
    public async Task ConfirmedDocument_CanBeCancelledWithReason_WithoutStockChange()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        (long id, long version) = await scenario.DraftAsync(scenario.Delivery(), Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 5m, UnitPrice = 2m });
        await scenario.Documents.ConfirmAsync(id, version, Ct);
        long confirmedVersion = (await scenario.Documents.GetAsync(id, Ct)).Version;

        // Act
        Task WithoutReason() => scenario.Documents.CancelAsync(id, confirmedVersion, " ", Ct);
        await Assert.ThrowsAsync<DomainException>(WithoutReason);
        await scenario.Documents.CancelAsync(id, confirmedVersion, "Доставката е отказана", Ct);
        DocumentDto cancelled = await scenario.Documents.GetAsync(id, Ct);
        Task PostCancelled() => scenario.Posting.PostAsync(id, cancelled.Version, Ct);

        // Assert
        Assert.Equal(DocumentStatus.Cancelled, cancelled.Status);
        Assert.Equal("Доставката е отказана", cancelled.CancelReason);
        Assert.NotNull(cancelled.CancelledAtUtc);
        await Assert.ThrowsAsync<DomainException>(PostCancelled);
        Assert.Equal((0m, 0m, 0m), await scenario.TotalsAsync(productId, Ct));
    }

    [Fact]
    public async Task PostedDocument_CannotBeDeletedOrEdited()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        long id = await scenario.ReceiveAsync(productId, 5m, 2m, Ct);
        long version = (await scenario.Documents.GetAsync(id, Ct)).Version;

        // Act
        Task Delete() => scenario.Documents.DeleteDraftAsync(id, version, Ct);
        Task AddLine() => scenario.Documents.AddLineAsync(id, version, new DocumentLineModel { ProductId = productId, Quantity = 1m, UnitPrice = 2m }, Ct);
        Task EditHeader() => scenario.Documents.UpdateHeaderAsync(id, version, scenario.Delivery() with { Notes = "промяна" }, Ct);

        // Assert
        await Assert.ThrowsAsync<DomainException>(Delete);
        await Assert.ThrowsAsync<DomainException>(AddLine);
        await Assert.ThrowsAsync<DomainException>(EditHeader);
        Assert.Equal(5m, (await scenario.TotalsAsync(productId, Ct)).Quantity);
    }

    [Fact]
    public async Task Product_InOpenDocument_CannotBeDeactivated()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.DraftAsync(scenario.Delivery(), Ct, new DocumentLineModel { ProductId = productId, Quantity = 1m, UnitPrice = 1m });
        long version = (await scenario.Products.GetAsync(productId, Ct)).Version;

        // Act
        Task Deactivate() => scenario.Products.SetActiveAsync(productId, version, isActive: false, Ct);

        // Assert
        await Assert.ThrowsAsync<DomainException>(Deactivate);
    }

    [Fact]
    public async Task Category_MovedUnderItsOwnDescendant_IsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        ICatalogReferenceService references = scenario.Host.Get<ICatalogReferenceService>();
        long parent = await references.CreateCategoryAsync("Напитки", null, null, Ct);
        long child = await references.CreateCategoryAsync("Безалкохолни", parent, null, Ct);
        long grandChild = await references.CreateCategoryAsync("Води", child, null, Ct);
        CategoryDto parentDto = (await references.GetCategoriesAsync(includeInactive: true, Ct)).Single(c => c.Id == parent);

        // Act
        Task MakeCycle() => references.UpdateCategoryAsync(parent, parentDto.Version, parentDto.Name, null, grandChild, Ct);

        // Assert
        await Assert.ThrowsAsync<DomainException>(MakeCycle);
    }

    [Fact]
    public async Task Viewer_CanReadStockButCannotChangeAnything()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 5m, 2m, Ct);
        long viewerId;
        await using (WarehouseDbContext context = await scenario.OpenContextAsync(Ct))
        {
            long viewerRole = await context.Roles.Where(r => r.Name == SystemRoles.Viewer).Select(r => r.Id).SingleAsync(Ct);
            var user = new User("observer", "Наблюдател", scenario.Host.Get<IPasswordHasher>().Hash("Observer-2026"), mustChangePassword: false);
            user.AssignRole(viewerRole);
            user.AllowWarehouse(scenario.MainWarehouseId);
            context.Users.Add(user);
            await context.SaveChangesAsync(Ct);
            viewerId = user.Id;
        }

        scenario.Host.SignInAs(viewerId, "observer");

        // Act
        var balances = await scenario.Stock.GetBalancesAsync(new StockSearch { ProductId = productId }, Ct);
        Task CreateProduct() => scenario.CreateProductAsync(Ct);
        Task CreateDocument() => scenario.Documents.CreateDraftAsync(scenario.Delivery(), Ct);
        Task ChangePrices() => scenario.Products.ChangePricesAsync(productId, 1, 1m, 1m, null, Ct);

        // Assert
        Assert.Equal(5m, balances.Sum(b => b.Quantity));
        await Assert.ThrowsAsync<AccessDeniedException>(CreateProduct);
        await Assert.ThrowsAsync<AccessDeniedException>(CreateDocument);
        await Assert.ThrowsAsync<AccessDeniedException>(ChangePrices);
    }
}
