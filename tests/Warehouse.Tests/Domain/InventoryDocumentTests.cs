using System;
using System.Linq;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Inventory;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Domain;

public sealed class InventoryDocumentTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void RecordCount_RecountAfterFirstCount_UsesLastCountForDifference()
    {
        // Arrange
        InventoryDocument inventory = NewFrozenInventory();
        InventoryLine line = inventory.Lines.Single().WithId(1);

        // Act
        inventory.RecordCount(1, 8m, userId: 2, Now);
        inventory.RecordCount(1, 9m, userId: 3, Now.AddMinutes(10));

        // Assert
        Assert.Equal(8m, line.CountedQuantity);
        Assert.Equal(9m, line.RecountQuantity);
        Assert.Equal(9m, line.FinalQuantity);
        Assert.Equal(-1m, line.Difference);
        Assert.Equal(-2.5m, line.DifferenceValue);
        Assert.Equal(2, line.Counts.Count);
    }

    [Fact]
    public void FinishCounting_UncountedLine_ThrowsDomainException()
    {
        // Arrange
        InventoryDocument inventory = NewFrozenInventory();

        // Act
        Action act = inventory.FinishCounting;

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void Approve_AfterReview_MovesToApprovedAndThenClosed()
    {
        // Arrange
        InventoryDocument inventory = NewFrozenInventory();
        inventory.Lines.Single().WithId(1);
        inventory.RecordCount(1, 10m, 2, Now);
        inventory.FinishCounting();

        // Act
        inventory.Approve(userId: 1, Now);
        inventory.Close();

        // Assert
        Assert.Equal(InventoryStage.Closed, inventory.Stage);
        Assert.Equal(1, inventory.ApprovedByUserId);
    }

    [Fact]
    public void AddUnexpectedItem_DuplicateKey_ThrowsDomainException()
    {
        // Arrange
        InventoryDocument inventory = NewFrozenInventory();

        // Act
        Action act = () => inventory.AddUnexpectedItem(productId: 7, locationId: null, batchId: null, serialNumberId: null);

        // Assert
        Assert.Throws<DomainException>(act);
    }

    private static InventoryDocument NewFrozenInventory()
    {
        var inventory = new InventoryDocument(stockDocumentId: 1, warehouseId: 1, InventoryScopeType.Warehouse, "{}", isBlindCount: true);
        inventory.Freeze(new[] { new InventorySnapshotItem(7, null, null, null, BookQuantity: 10m, BookUnitCost: 2.5m) }, Now);
        return inventory;
    }
}
