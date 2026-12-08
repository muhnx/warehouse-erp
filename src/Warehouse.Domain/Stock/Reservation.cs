using System;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;

namespace Warehouse.Domain.Stock;

/// <summary>Резервация на количество за клиент или документ.</summary>
public sealed class Reservation : AuditableEntity
{
    private Reservation()
    {
    }

    public Reservation(long warehouseId, long productId, long? batchId, long? locationId, long? customerId, long? sourceDocumentId, decimal quantity, DateTime? expiresAtUtc)
    {
        WarehouseId = Guard.Id(warehouseId, "Склад");
        ProductId = Guard.Id(productId, "Артикул");
        BatchId = batchId;
        LocationId = locationId;
        CustomerId = customerId;
        SourceDocumentId = sourceDocumentId;
        Quantity = DecimalPrecision.Quantity(Guard.Positive(quantity, "Количество"));
        ExpiresAtUtc = expiresAtUtc is null ? null : Guard.Utc(expiresAtUtc.Value, nameof(expiresAtUtc));
        Status = ReservationStatus.Active;
    }

    public long WarehouseId { get; private set; }

    public long ProductId { get; private set; }

    public long? BatchId { get; private set; }

    public long? LocationId { get; private set; }

    public long? CustomerId { get; private set; }

    public long? SourceDocumentId { get; private set; }

    public decimal Quantity { get; private set; }

    public decimal FulfilledQuantity { get; private set; }

    public ReservationStatus Status { get; private set; }

    public DateTime? ExpiresAtUtc { get; private set; }

    public decimal OpenQuantity => Status == ReservationStatus.Active ? Quantity - FulfilledQuantity : 0m;

    /// <summary>Отчита изписано количество срещу резервацията. При пълно изпълнение статусът става „Изпълнена“.</summary>
    public void Fulfill(decimal quantity)
    {
        EnsureActive();
        Guard.Positive(quantity, "Количество");
        if (quantity > OpenQuantity)
        {
            throw new DomainException("Изписаното количество надвишава отвореното количество по резервацията.");
        }

        FulfilledQuantity = DecimalPrecision.Quantity(FulfilledQuantity + quantity);
        if (FulfilledQuantity == Quantity)
        {
            Status = ReservationStatus.Fulfilled;
        }
    }

    /// <summary>Освобождава остатъка. Връща освободеното количество.</summary>
    public decimal Release()
    {
        EnsureActive();
        decimal released = OpenQuantity;
        Status = ReservationStatus.Released;
        return released;
    }

    /// <summary>Маркира резервацията като изтекла, ако срокът ѝ е минал. Връща освободеното количество.</summary>
    public decimal ExpireIfDue(DateTime nowUtc)
    {
        if (Status != ReservationStatus.Active || ExpiresAtUtc is null || ExpiresAtUtc > nowUtc)
        {
            return 0m;
        }

        decimal released = OpenQuantity;
        Status = ReservationStatus.Expired;
        return released;
    }

    private void EnsureActive()
    {
        if (Status != ReservationStatus.Active)
        {
            throw new DomainException("Резервацията не е активна.");
        }
    }
}
