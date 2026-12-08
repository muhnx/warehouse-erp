using System;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;

namespace Warehouse.Domain.Catalog;

/// <summary>Запис за промяна на цена. Само се добавя, никога не се променя.</summary>
public sealed class PriceHistory : Entity
{
    private PriceHistory()
    {
    }

    public PriceHistory(long productId, PriceKind kind, decimal oldPrice, decimal newPrice, DateTime changedAtUtc, long? changedByUserId, string? reason)
    {
        ProductId = productId;
        Kind = kind;
        OldPrice = oldPrice;
        NewPrice = newPrice;
        ChangedAtUtc = Guard.Utc(changedAtUtc, nameof(changedAtUtc));
        ChangedByUserId = changedByUserId;
        Reason = Guard.Optional(reason, "Причина", 500);
    }

    public long ProductId { get; private set; }

    public PriceKind Kind { get; private set; }

    public decimal OldPrice { get; private set; }

    public decimal NewPrice { get; private set; }

    public DateTime ChangedAtUtc { get; private set; }

    public long? ChangedByUserId { get; private set; }

    public string? Reason { get; private set; }
}
