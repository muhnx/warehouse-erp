using System;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;

namespace Warehouse.Domain.Stock;

/// <summary>
/// Складово движение – единственият източник на истина за наличностите.
/// Записите само се добавят; корекция се прави с обратно движение от сторниращ документ.
/// </summary>
public sealed class StockMovement : Entity
{
    private StockMovement()
    {
    }

    private StockMovement(
        long documentId,
        long documentLineId,
        DateTime movementDateUtc,
        DateOnly documentDate,
        StockKey key,
        MovementDirection direction,
        decimal quantity,
        decimal unitCost,
        decimal value,
        decimal balanceQuantityAfter,
        decimal balanceValueAfter,
        ValuationMethod valuationMethod,
        long? reversalOfMovementId)
    {
        DocumentId = Guard.Id(documentId, "Документ");
        DocumentLineId = Guard.Id(documentLineId, "Ред на документ");
        MovementDateUtc = Guard.Utc(movementDateUtc, nameof(movementDateUtc));
        DocumentDate = documentDate;
        WarehouseId = Guard.Id(key.WarehouseId, "Склад");
        LocationId = key.LocationId;
        ProductId = Guard.Id(key.ProductId, "Артикул");
        BatchId = key.BatchId;
        SerialNumberId = key.SerialNumberId;
        StockStatus = key.Status;
        Direction = direction;
        Quantity = DecimalPrecision.Quantity(Guard.Positive(quantity, "Количество"));
        UnitCost = DecimalPrecision.UnitCost(Guard.NotNegative(unitCost, "Единична себестойност"));
        decimal roundedValue = DecimalPrecision.Amount(Guard.NotNegative(value, "Стойност"));
        InValue = direction == MovementDirection.In ? roundedValue : 0m;
        OutValue = direction == MovementDirection.Out ? roundedValue : 0m;
        BalanceQuantityAfter = DecimalPrecision.Quantity(balanceQuantityAfter);
        BalanceValueAfter = DecimalPrecision.Amount(balanceValueAfter);
        ValuationMethod = valuationMethod;
        ReversalOfMovementId = reversalOfMovementId;
    }

    public long DocumentId { get; private set; }

    public long DocumentLineId { get; private set; }

    public DateTime MovementDateUtc { get; private set; }

    public DateOnly DocumentDate { get; private set; }

    public long WarehouseId { get; private set; }

    public long? LocationId { get; private set; }

    public long ProductId { get; private set; }

    public long? BatchId { get; private set; }

    public long? SerialNumberId { get; private set; }

    public StockStatus StockStatus { get; private set; }

    public MovementDirection Direction { get; private set; }

    public decimal Quantity { get; private set; }

    public decimal UnitCost { get; private set; }

    public decimal InValue { get; private set; }

    public decimal OutValue { get; private set; }

    /// <summary>Количество на артикула в склада след движението.</summary>
    public decimal BalanceQuantityAfter { get; private set; }

    /// <summary>Стойност на артикула в склада след движението.</summary>
    public decimal BalanceValueAfter { get; private set; }

    public ValuationMethod ValuationMethod { get; private set; }

    public long? ReversalOfMovementId { get; private set; }

    /// <summary>Знаково количество: положително за вход, отрицателно за изход.</summary>
    public decimal SignedQuantity => (int)Direction * Quantity;

    public static StockMovement Create(
        long documentId,
        long documentLineId,
        DateTime movementDateUtc,
        DateOnly documentDate,
        StockKey key,
        MovementDirection direction,
        decimal quantity,
        decimal unitCost,
        decimal value,
        decimal balanceQuantityAfter,
        decimal balanceValueAfter,
        ValuationMethod valuationMethod,
        long? reversalOfMovementId = null) =>
        new(documentId, documentLineId, movementDateUtc, documentDate, key, direction, quantity, unitCost, value,
            balanceQuantityAfter, balanceValueAfter, valuationMethod, reversalOfMovementId);
}
