using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Documents;
using Warehouse.Application.Stock;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Settings;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Application.Stock;

/// <summary>Интеграционни тестове на доставка, изписване, трансфер, преместване и резервации върху реална SQLite база.</summary>
public sealed class StockOperationsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Delivery_Posted_IncreasesQuantityValueAndWritesMovement()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);

        // Act
        long documentId = await scenario.ReceiveAsync(productId, 10m, 12.50m, Ct);

        // Assert
        (decimal quantity, decimal value, _) = await scenario.TotalsAsync(productId, Ct);
        Assert.Equal(10m, quantity);
        Assert.Equal(125.00m, value);
        DocumentDto document = await scenario.Documents.GetAsync(documentId, Ct);
        Assert.Equal(DocumentStatus.Posted, document.Status);
        Assert.StartsWith("DOS", document.Number, StringComparison.Ordinal);
        var movements = await scenario.Stock.GetMovementsAsync(productId, null, null, null, Ct);
        StockMovementDto movement = Assert.Single(movements);
        Assert.Equal(MovementDirection.In, movement.Direction);
        Assert.Equal(10m, movement.BalanceQuantityAfter);
    }

    [Fact]
    public async Task Issue_WeightedAverage_ValuesOutgoingAtAverageCost()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 10m, 10m, Ct);
        await scenario.ReceiveAsync(productId, 10m, 20m, Ct);

        // Act
        await scenario.IssueAsync(productId, 5m, Ct);

        // Assert
        (decimal quantity, decimal value, _) = await scenario.TotalsAsync(productId, Ct);
        Assert.Equal(15m, quantity);
        Assert.Equal(225.00m, value);
        StockMovementDto issue = (await scenario.Stock.GetMovementsAsync(productId, null, null, null, Ct)).Single(m => m.Direction == MovementDirection.Out);
        Assert.Equal(75.00m, issue.OutValue);
    }

    [Fact]
    public async Task Issue_Fifo_ConsumesOldestLayersFirst()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        await scenario.UseFifoAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 10m, 10m, Ct);
        await scenario.ReceiveAsync(productId, 10m, 20m, Ct);

        // Act
        await scenario.IssueAsync(productId, 15m, Ct);

        // Assert
        (decimal quantity, decimal value, _) = await scenario.TotalsAsync(productId, Ct);
        Assert.Equal(5m, quantity);
        Assert.Equal(100.00m, value);
        StockMovementDto issue = (await scenario.Stock.GetMovementsAsync(productId, null, null, null, Ct)).Single(m => m.Direction == MovementDirection.Out);
        Assert.Equal(200.00m, issue.OutValue);
    }

    [Fact]
    public async Task Issue_MoreThanAvailableWithNegativeStockForbidden_ThrowsAndChangesNothing()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 3m, 10m, Ct);
        (long documentId, long version) = await scenario.DraftAsync(scenario.InternalIssue(), Ct, new DocumentLineModel { ProductId = productId, Quantity = 5m });

        // Act
        DomainException error = await Assert.ThrowsAsync<DomainException>(() => scenario.Posting.PostAsync(documentId, version, Ct));

        // Assert
        Assert.Contains("Недостатъчна наличност", error.Message, StringComparison.Ordinal);
        (decimal quantity, decimal value, _) = await scenario.TotalsAsync(productId, Ct);
        Assert.Equal(3m, quantity);
        Assert.Equal(30.00m, value);
        Assert.NotEqual(DocumentStatus.Posted, (await scenario.Documents.GetAsync(documentId, Ct)).Status);
    }

    [Fact]
    public async Task Issue_NegativeStockAllowedBySettingAndPermission_GoesBelowZero()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        await scenario.SetSettingAsync(SettingKeys.AllowNegativeStock, "true", Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 2m, 10m, Ct);

        // Act
        await scenario.IssueAsync(productId, 5m, Ct);

        // Assert
        (decimal quantity, _, _) = await scenario.TotalsAsync(productId, Ct);
        Assert.Equal(-3m, quantity);
    }

    [Fact]
    public async Task Post_DocumentWithFailingSecondLine_RollsBackTheWholeDocument()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long first = await scenario.CreateProductAsync(Ct);
        long second = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(first, 10m, 10m, Ct);
        (long documentId, long version) = await scenario.DraftAsync(
            scenario.InternalIssue(),
            Ct,
            new DocumentLineModel { ProductId = first, Quantity = 4m },
            new DocumentLineModel { ProductId = second, Quantity = 1m });

        // Act
        await Assert.ThrowsAsync<DomainException>(() => scenario.Posting.PostAsync(documentId, version, Ct));

        // Assert
        (decimal quantity, decimal value, _) = await scenario.TotalsAsync(first, Ct);
        Assert.Equal(10m, quantity);
        Assert.Equal(100.00m, value);
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        Assert.False(await context.StockMovements.AnyAsync(m => m.DocumentId == documentId, Ct));
    }

    [Fact]
    public async Task Post_AlreadyPostedDocument_IsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        long documentId = await scenario.ReceiveAsync(productId, 10m, 10m, Ct);
        long version = (await scenario.Documents.GetAsync(documentId, Ct)).Version;

        // Act
        await Assert.ThrowsAsync<DomainException>(() => scenario.Posting.PostAsync(documentId, version, Ct));

        // Assert
        (decimal quantity, _, _) = await scenario.TotalsAsync(productId, Ct);
        Assert.Equal(10m, quantity);
    }

    [Fact]
    public async Task Post_WithStaleVersion_ThrowsConcurrencyConflict()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        (long documentId, long version) = await scenario.DraftAsync(scenario.Delivery(), Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 1m, UnitPrice = 1m });
        await scenario.Documents.AddLineAsync(documentId, version, new DocumentLineModel { ProductId = productId, Quantity = 2m, UnitPrice = 1m }, Ct);

        // Act & Assert
        await Assert.ThrowsAsync<Warehouse.Application.Common.ConcurrencyConflictException>(() => scenario.Posting.PostAsync(documentId, version, Ct));
    }

    [Fact]
    public async Task Transfer_MovesQuantityAndValueToTargetWarehouse()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long secondWarehouse = await scenario.CreateWarehouseAsync("S2", Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 10m, 10m, Ct);

        // Act
        await scenario.PostAsync(
            new DocumentHeaderModel
            {
                Type = DocumentType.Transfer,
                DocumentDate = StockScenario.Today,
                SourceWarehouseId = scenario.MainWarehouseId,
                TargetWarehouseId = secondWarehouse,
            },
            Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 4m });

        // Assert
        Assert.Equal((6m, 60.00m, 0m), await scenario.TotalsAsync(productId, Ct));
        Assert.Equal((4m, 40.00m, 0m), await scenario.TotalsAsync(productId, Ct, secondWarehouse));
    }

    [Fact]
    public async Task LocationMove_ChangesLocationAndKeepsWarehouseTotals()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long zone = await scenario.Warehouses.CreateLocationAsync(scenario.MainWarehouseId, null, "A", "Зона А", Ct);
        long shelf1 = await scenario.Warehouses.CreateLocationAsync(scenario.MainWarehouseId, zone, "01", null, Ct);
        long shelf2 = await scenario.Warehouses.CreateLocationAsync(scenario.MainWarehouseId, zone, "02", null, Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 10m, 10m, Ct, locationId: shelf1);

        // Act
        await scenario.PostAsync(
            new DocumentHeaderModel { Type = DocumentType.LocationMove, DocumentDate = StockScenario.Today, SourceWarehouseId = scenario.MainWarehouseId },
            Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 3m, SourceLocationId = shelf1, TargetLocationId = shelf2 });

        // Assert
        Assert.Equal((10m, 100.00m, 0m), await scenario.TotalsAsync(productId, Ct));
        var balances = await scenario.Stock.GetBalancesAsync(new StockSearch { ProductId = productId }, Ct);
        Assert.Equal(7m, balances.Single(b => b.LocationId == shelf1).Quantity);
        Assert.Equal(3m, balances.Single(b => b.LocationId == shelf2).Quantity);
        Assert.Equal(30.00m, balances.Single(b => b.LocationId == shelf2).TotalCost);
    }

    [Fact]
    public async Task Reservation_BlocksOtherIssuesUntilReleased()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 10m, 10m, Ct);
        long reservationId = await scenario.PostAsync(
            new DocumentHeaderModel
            {
                Type = DocumentType.Reservation,
                DocumentDate = StockScenario.Today,
                SourceWarehouseId = scenario.MainWarehouseId,
                PartnerId = scenario.CustomerId,
            },
            Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 8m });

        // Act
        DomainException blocked = await Assert.ThrowsAsync<DomainException>(() => scenario.IssueAsync(productId, 5m, Ct));
        await scenario.PostAsync(
            new DocumentHeaderModel
            {
                Type = DocumentType.ReservationRelease,
                DocumentDate = StockScenario.Today,
                SourceWarehouseId = scenario.MainWarehouseId,
                ReferenceDocumentId = reservationId,
            },
            Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 8m });
        await scenario.IssueAsync(productId, 5m, Ct);

        // Assert
        Assert.Contains("Налично за изписване: 2", blocked.Message, StringComparison.Ordinal);
        Assert.Equal((5m, 50.00m, 0m), await scenario.TotalsAsync(productId, Ct));
        var reservations = await scenario.Stock.GetReservationsAsync(scenario.MainWarehouseId, productId, activeOnly: false, Ct);
        Assert.All(reservations, r => Assert.Equal(ReservationStatus.Released, r.Status));
    }

    [Fact]
    public async Task Sale_ToReservingCustomer_ConsumesOwnReservation()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 10m, 10m, Ct);
        await scenario.PostAsync(
            new DocumentHeaderModel
            {
                Type = DocumentType.Reservation,
                DocumentDate = StockScenario.Today,
                SourceWarehouseId = scenario.MainWarehouseId,
                PartnerId = scenario.CustomerId,
            },
            Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 10m });

        // Act
        await scenario.PostAsync(scenario.Sale(), Ct, new DocumentLineModel { ProductId = productId, Quantity = 6m });

        // Assert
        Assert.Equal((4m, 40.00m, 4m), await scenario.TotalsAsync(productId, Ct));
        ReservationDto reservation = Assert.Single(await scenario.Stock.GetReservationsAsync(scenario.MainWarehouseId, productId, activeOnly: false, Ct));
        Assert.Equal(6m, reservation.FulfilledQuantity);
        Assert.Equal(ReservationStatus.Active, reservation.Status);
    }

    [Fact]
    public async Task Reversal_OfDelivery_RestoresStockAndMarksOriginalReversed()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        long deliveryId = await scenario.ReceiveAsync(productId, 10m, 10m, Ct);
        long version = (await scenario.Documents.GetAsync(deliveryId, Ct)).Version;

        // Act
        long reversalId = await scenario.Posting.ReverseAsync(deliveryId, version, "Грешно въведена доставка", Ct);

        // Assert
        Assert.Equal((0m, 0m, 0m), await scenario.TotalsAsync(productId, Ct));
        Assert.Equal(DocumentStatus.Reversed, (await scenario.Documents.GetAsync(deliveryId, Ct)).Status);
        DocumentDto reversal = await scenario.Documents.GetAsync(reversalId, Ct);
        Assert.Equal(DocumentType.Reversal, reversal.Header.Type);
        Assert.Equal(DocumentStatus.Posted, reversal.Status);
        long reversedVersion = (await scenario.Documents.GetAsync(deliveryId, Ct)).Version;
        await Assert.ThrowsAsync<DomainException>(() => scenario.Posting.ReverseAsync(deliveryId, reversedVersion, "Повторно", Ct));
    }

    [Fact]
    public async Task Reversal_OfDeliveryAlreadyIssued_IsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        long deliveryId = await scenario.ReceiveAsync(productId, 10m, 10m, Ct);
        await scenario.IssueAsync(productId, 8m, Ct);
        long version = (await scenario.Documents.GetAsync(deliveryId, Ct)).Version;

        // Act & Assert
        await Assert.ThrowsAsync<DomainException>(() => scenario.Posting.ReverseAsync(deliveryId, version, "Грешка", Ct));
        Assert.Equal((2m, 20.00m, 0m), await scenario.TotalsAsync(productId, Ct));
    }

    [Fact]
    public async Task Post_InLockedPeriod_IsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        await scenario.SetSettingAsync(SettingKeys.StockLockedUntil, "2026-12-31", Ct);
        long productId = await scenario.CreateProductAsync(Ct);

        // Act & Assert
        await Assert.ThrowsAsync<DomainException>(() => scenario.ReceiveAsync(productId, 1m, 1m, Ct));
    }

    [Fact]
    public async Task ChangeValuationMethod_AfterMovements_IsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 1m, 1m, Ct);

        // Act & Assert
        await Assert.ThrowsAsync<DomainException>(() => scenario.UseFifoAsync(Ct));
    }
}
