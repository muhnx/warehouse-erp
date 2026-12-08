using System;
using System.Collections.Generic;
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Xunit;

namespace Warehouse.Tests.Domain;

public sealed class ProductTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Constructor_CodeWithSpacesAndLowercase_StoresNormalizedCode()
    {
        // Arrange
        // Act
        var product = new Product(" ab 12 ", "Болт М8", baseUnitId: 1, categoryId: null);

        // Assert
        Assert.Equal("ab 12", product.Code);
        Assert.Equal("AB12", product.NormalizedCode);
        Assert.True(product.IsActive);
    }

    [Fact]
    public void ConfigureTracking_ExpiryWithoutBatches_ThrowsDomainException()
    {
        // Arrange
        var product = new Product("P1", "Мляко", 1, null);

        // Act
        Action act = () => product.ConfigureTracking(tracksBatches: false, tracksSerialNumbers: false, tracksExpiry: true, hasMovements: false, baseUnitDecimalPlaces: 0);

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void ConfigureTracking_SerialsWithFractionalBaseUnit_ThrowsDomainException()
    {
        // Arrange
        var product = new Product("P1", "Кабел", 1, null);

        // Act
        Action act = () => product.ConfigureTracking(false, tracksSerialNumbers: true, false, hasMovements: false, baseUnitDecimalPlaces: 2);

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void ConfigureTracking_ChangeAfterMovements_ThrowsDomainException()
    {
        // Arrange
        var product = new Product("P1", "Лаптоп", 1, null);

        // Act
        Action act = () => product.ConfigureTracking(false, true, false, hasMovements: true, baseUnitDecimalPlaces: 0);

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void AddBarcode_FirstBarcode_BecomesPrimaryAndDuplicateIsRejected()
    {
        // Arrange
        var product = new Product("P1", "Вода", 1, null);

        // Act
        product.AddBarcode("3800123456789", null, isPrimary: false);
        Action duplicate = () => product.AddBarcode("3800123456789", null, isPrimary: false);

        // Assert
        Assert.Equal("3800123456789", product.PrimaryBarcode);
        Assert.Throws<DomainException>(duplicate);
    }

    [Fact]
    public void ChangePrices_BothPricesChanged_ReturnsTwoHistoryRecords()
    {
        // Arrange
        var product = new Product("P1", "Вода", 1, null);

        // Act
        IReadOnlyList<PriceHistory> history = product.ChangePrices(1.2345m, 2.5m, Now, userId: 1, reason: "Нов ценоразпис");

        // Assert
        Assert.Equal(2, history.Count);
        Assert.Contains(history, h => h.Kind == PriceKind.Purchase && h.NewPrice == 1.2345m && h.OldPrice == 0m);
        Assert.Contains(history, h => h.Kind == PriceKind.Sale && h.NewPrice == 2.5m);
    }

    [Fact]
    public void ChangePrices_NegativePrice_ThrowsDomainException()
    {
        // Arrange
        var product = new Product("P1", "Вода", 1, null);

        // Act
        Action act = () => product.ChangePrices(-1m, 2m, Now, 1, null);

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void SetStockLimits_MinGreaterThanMax_ThrowsDomainException()
    {
        // Arrange
        var product = new Product("P1", "Вода", 1, null);

        // Act
        Action act = () => product.SetStockLimits(10m, 5m, 0m);

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void EnsureNoCycle_ParentIsDescendant_ThrowsDomainException()
    {
        // Arrange
        var parents = new Dictionary<long, long?> { [1] = null, [2] = 1, [3] = 2 };

        // Act
        Action act = () => CategoryHierarchy.EnsureNoCycle(categoryId: 1, newParentId: 3, parents);

        // Assert
        Assert.Throws<DomainException>(act);
    }
}
