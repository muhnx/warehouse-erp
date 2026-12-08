using System;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;

namespace Warehouse.Domain.Stock;

/// <summary>
/// Текущ остатък по склад × място × артикул × партида × сериен номер × статус.
/// Променя се само от приключването на документ; потребителският интерфейс не го редактира.
/// </summary>
public sealed class StockBalance : Entity, IVersioned
{
    private StockBalance()
    {
    }

    public StockBalance(StockKey key)
    {
        WarehouseId = Guard.Id(key.WarehouseId, "Склад");
        LocationId = key.LocationId;
        ProductId = Guard.Id(key.ProductId, "Артикул");
        BatchId = key.BatchId;
        SerialNumberId = key.SerialNumberId;
        Status = key.Status;
    }

    public long WarehouseId { get; private set; }

    public long? LocationId { get; private set; }

    public long ProductId { get; private set; }

    public long? BatchId { get; private set; }

    public long? SerialNumberId { get; private set; }

    public StockStatus Status { get; private set; }

    public decimal Quantity { get; private set; }

    public decimal ReservedQuantity { get; private set; }

    /// <summary>Стойност на остатъка по себестойност.</summary>
    public decimal TotalCost { get; private set; }

    public long Version { get; private set; } = 1;

    public StockKey Key => new(WarehouseId, LocationId, ProductId, BatchId, SerialNumberId, Status);

    /// <summary>Свободно количество: само налична стока минус резервираното (правило П02).</summary>
    public decimal AvailableQuantity => Status == StockStatus.Available ? Quantity - ReservedQuantity : 0m;

    public void Increase(decimal quantity, decimal value)
    {
        Guard.Positive(quantity, "Количество");
        decimal newQuantity = DecimalPrecision.Quantity(Quantity + quantity);
        if (SerialNumberId is not null && newQuantity > 1)
        {
            throw new DomainException("Сериен номер може да има количество най-много 1.");
        }

        Quantity = newQuantity;
        TotalCost = DecimalPrecision.Amount(TotalCost + value);
    }

    /// <summary>
    /// Намалява наличността. Без разрешение за отрицателна наличност не може да се изпише повече от свободното
    /// (или от наличното, ако <paramref name="consumesReservation"/> е true – изписване срещу собствена резервация).
    /// </summary>
    public void Decrease(decimal quantity, decimal value, bool allowNegative, bool consumesReservation)
    {
        Guard.Positive(quantity, "Количество");
        decimal limit = consumesReservation ? Quantity : Quantity - ReservedQuantity;
        if (!allowNegative && quantity > limit)
        {
            throw new DomainException($"Недостатъчна наличност. Налично за изписване: {limit:0.####}, искано: {quantity:0.####}.");
        }

        if (consumesReservation)
        {
            ReservedQuantity = DecimalPrecision.Quantity(Math.Max(0m, ReservedQuantity - quantity));
        }

        Quantity = DecimalPrecision.Quantity(Quantity - quantity);
        TotalCost = Quantity == 0 ? 0m : DecimalPrecision.Amount(TotalCost - value);
    }

    public void Reserve(decimal quantity)
    {
        Guard.Positive(quantity, "Количество");
        if (Status != StockStatus.Available)
        {
            throw new DomainException("Може да се резервира само налична стока.");
        }

        if (quantity > AvailableQuantity)
        {
            throw new DomainException($"Недостатъчно свободно количество за резервиране. Свободно: {AvailableQuantity:0.####}.");
        }

        ReservedQuantity = DecimalPrecision.Quantity(ReservedQuantity + quantity);
    }

    public void ReleaseReservation(decimal quantity)
    {
        Guard.Positive(quantity, "Количество");
        if (quantity > ReservedQuantity)
        {
            throw new DomainException("Не може да се освободи повече от резервираното количество.");
        }

        ReservedQuantity = DecimalPrecision.Quantity(ReservedQuantity - quantity);
    }
}
