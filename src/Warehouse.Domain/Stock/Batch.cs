using System;
using Warehouse.Domain.Common;

namespace Warehouse.Domain.Stock;

/// <summary>Партида на артикул. Номерът е уникален в рамките на артикула.</summary>
public sealed class Batch : Entity
{
    public const int MaxNumberLength = 50;

    private Batch()
    {
        BatchNumber = string.Empty;
    }

    public Batch(long productId, string batchNumber, DateOnly? expiryDate, DateOnly? productionDate, long? supplierId, DateTime receivedAtUtc)
    {
        ProductId = Guard.Id(productId, "Артикул");
        BatchNumber = Guard.Required(batchNumber, "Партида", MaxNumberLength);
        if (expiryDate is DateOnly expiry && productionDate is DateOnly production && expiry < production)
        {
            throw new DomainException("Срокът на годност не може да е преди датата на производство.");
        }

        ExpiryDate = expiryDate;
        ProductionDate = productionDate;
        SupplierId = supplierId;
        ReceivedAtUtc = Guard.Utc(receivedAtUtc, nameof(receivedAtUtc));
    }

    public long ProductId { get; private set; }

    public string BatchNumber { get; private set; }

    public DateOnly? ExpiryDate { get; private set; }

    public DateOnly? ProductionDate { get; private set; }

    public long? SupplierId { get; private set; }

    /// <summary>Момент на първото заприхождаване; използва се за FIFO.</summary>
    public DateTime ReceivedAtUtc { get; private set; }

    public bool IsExpired(DateOnly today) => ExpiryDate is DateOnly expiry && expiry < today;

    public bool ExpiresWithin(DateOnly today, int days) =>
        ExpiryDate is DateOnly expiry && expiry >= today && expiry <= today.AddDays(days);
}
