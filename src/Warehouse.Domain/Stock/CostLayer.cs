using System;
using Warehouse.Domain.Common;

namespace Warehouse.Domain.Stock;

/// <summary>Слой себестойност за FIFO: един слой за всеки вход по артикул и склад.</summary>
public sealed class CostLayer : Entity, IVersioned
{
    private CostLayer()
    {
    }

    public CostLayer(long productId, long warehouseId, long movementId, DateTime receivedAtUtc, decimal quantity, decimal totalValue)
    {
        ProductId = Guard.Id(productId, "Артикул");
        WarehouseId = Guard.Id(warehouseId, "Склад");
        MovementId = Guard.Id(movementId, "Движение");
        ReceivedAtUtc = Guard.Utc(receivedAtUtc, nameof(receivedAtUtc));
        OriginalQuantity = DecimalPrecision.Quantity(Guard.Positive(quantity, "Количество"));
        RemainingQuantity = OriginalQuantity;
        OriginalValue = DecimalPrecision.Amount(Guard.NotNegative(totalValue, "Стойност"));
        RemainingValue = OriginalValue;
        UnitCost = DecimalPrecision.UnitCost(OriginalValue / OriginalQuantity);
    }

    public long ProductId { get; private set; }

    public long WarehouseId { get; private set; }

    public long MovementId { get; private set; }

    public DateTime ReceivedAtUtc { get; private set; }

    public decimal OriginalQuantity { get; private set; }

    public decimal RemainingQuantity { get; private set; }

    public decimal OriginalValue { get; private set; }

    public decimal RemainingValue { get; private set; }

    public decimal UnitCost { get; private set; }

    public long Version { get; private set; } = 1;

    public bool IsExhausted => RemainingQuantity == 0;

    /// <summary>
    /// Изразходва количество от слоя и връща стойността му. Последната единица взема цялата остатъчна стойност,
    /// за да не остане стойност без количество.
    /// </summary>
    public decimal Consume(decimal quantity)
    {
        Guard.Positive(quantity, "Количество");
        if (quantity > RemainingQuantity)
        {
            throw new DomainException("Слоят себестойност няма достатъчно количество.");
        }

        decimal value = quantity == RemainingQuantity
            ? RemainingValue
            : Math.Min(RemainingValue, DecimalPrecision.Amount(quantity * UnitCost));

        RemainingQuantity = DecimalPrecision.Quantity(RemainingQuantity - quantity);
        RemainingValue = DecimalPrecision.Amount(RemainingValue - value);
        return value;
    }

    /// <summary>Връща количество в слоя при сторниране на изход, консумирал от него.</summary>
    public void Restore(decimal quantity, decimal value)
    {
        Guard.Positive(quantity, "Количество");
        Guard.NotNegative(value, "Стойност");
        if (RemainingQuantity + quantity > OriginalQuantity)
        {
            throw new DomainException("Не може да се върне повече от първоначалното количество на слоя.");
        }

        RemainingQuantity = DecimalPrecision.Quantity(RemainingQuantity + quantity);
        RemainingValue = DecimalPrecision.Amount(RemainingValue + value);
    }
}
