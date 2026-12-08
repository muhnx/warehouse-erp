using System;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Stock;
using Xunit;

namespace Warehouse.Tests.Domain;

public sealed class StockTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Decrease_MoreThanAvailableWithoutPermission_ThrowsDomainException()
    {
        // Arrange
        StockBalance balance = NewBalance();
        balance.Increase(10m, 25m);
        balance.Reserve(4m);

        // Act
        Action act = () => balance.Decrease(7m, 0m, allowNegative: false, consumesReservation: false);

        // Assert
        Assert.Throws<DomainException>(act);
        Assert.Equal(6m, balance.AvailableQuantity);
    }

    [Fact]
    public void Decrease_AgainstOwnReservation_ReducesReservedQuantity()
    {
        // Arrange
        StockBalance balance = NewBalance();
        balance.Increase(10m, 25m);
        balance.Reserve(4m);

        // Act
        balance.Decrease(4m, 10m, allowNegative: false, consumesReservation: true);

        // Assert
        Assert.Equal(6m, balance.Quantity);
        Assert.Equal(0m, balance.ReservedQuantity);
        Assert.Equal(15m, balance.TotalCost);
    }

    [Fact]
    public void Increase_SerialNumberAboveOne_ThrowsDomainException()
    {
        // Arrange
        var balance = new StockBalance(new StockKey(1, null, 2, null, 9, StockStatus.Available));
        balance.Increase(1m, 100m);

        // Act
        Action act = () => balance.Increase(1m, 100m);

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void Reserve_BlockedStock_ThrowsDomainException()
    {
        // Arrange
        var balance = new StockBalance(new StockKey(1, null, 2, null, null, StockStatus.Blocked));
        balance.Increase(5m, 5m);

        // Act
        Action act = () => balance.Reserve(1m);

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void Consume_WholeLayerInParts_LastPartTakesRemainingValue()
    {
        // Arrange
        var layer = new CostLayer(productId: 1, warehouseId: 1, movementId: 1, Now, quantity: 3m, totalValue: 10m);

        // Act
        decimal first = layer.Consume(1m);
        decimal second = layer.Consume(1m);
        decimal third = layer.Consume(1m);

        // Assert
        Assert.Equal(3.33m, first);
        Assert.Equal(3.33m, second);
        Assert.Equal(3.34m, third);
        Assert.Equal(10m, first + second + third);
        Assert.True(layer.IsExhausted);
        Assert.Equal(0m, layer.RemainingValue);
    }

    [Fact]
    public void Consume_MoreThanRemaining_ThrowsDomainException()
    {
        // Arrange
        var layer = new CostLayer(1, 1, 1, Now, 2m, 4m);

        // Act
        Action act = () => layer.Consume(3m);

        // Assert
        Assert.Throws<DomainException>(act);
    }

    private static StockBalance NewBalance() => new(new StockKey(1, null, 2, null, null, StockStatus.Available));
}
