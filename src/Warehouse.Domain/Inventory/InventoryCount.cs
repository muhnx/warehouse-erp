using System;
using Warehouse.Domain.Common;

namespace Warehouse.Domain.Inventory;

/// <summary>Едно преброяване на ред; пазят се всички опити за пълна проследимост.</summary>
public sealed class InventoryCount : Entity
{
    private InventoryCount()
    {
    }

    internal InventoryCount(int countRound, decimal quantity, long countedByUserId, DateTime countedAtUtc)
    {
        CountRound = countRound;
        Quantity = quantity;
        CountedByUserId = Guard.Id(countedByUserId, "Преброил");
        CountedAtUtc = Guard.Utc(countedAtUtc, nameof(countedAtUtc));
    }

    public long InventoryLineId { get; private set; }

    public int CountRound { get; private set; }

    public decimal Quantity { get; private set; }

    public long CountedByUserId { get; private set; }

    public DateTime CountedAtUtc { get; private set; }
}
