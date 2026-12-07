using System;
using System.Collections.Generic;
using System.Linq;
using Warehouse.Domain.Common;

namespace Warehouse.Domain.Inventory;

/// <summary>Ред на инвентаризация: отчетно количество, преброявания и разлика.</summary>
public sealed class InventoryLine : Entity
{
    private readonly List<InventoryCount> _counts = new();

    private InventoryLine()
    {
    }

    internal InventoryLine(InventorySnapshotItem item)
    {
        ProductId = Guard.Id(item.ProductId, "Артикул");
        LocationId = item.LocationId;
        BatchId = item.BatchId;
        SerialNumberId = item.SerialNumberId;
        BookQuantity = DecimalPrecision.Quantity(item.BookQuantity);
        BookUnitCost = DecimalPrecision.UnitCost(Guard.NotNegative(item.BookUnitCost, "Себестойност"));
    }

    public long InventoryDocumentId { get; private set; }

    public long ProductId { get; private set; }

    public long? LocationId { get; private set; }

    public long? BatchId { get; private set; }

    public long? SerialNumberId { get; private set; }

    public decimal BookQuantity { get; private set; }

    public decimal BookUnitCost { get; private set; }

    /// <summary>Първо преброяване.</summary>
    public decimal? CountedQuantity { get; private set; }

    /// <summary>Последно повторно преброяване.</summary>
    public decimal? RecountQuantity { get; private set; }

    /// <summary>Количеството, което се приема за фактическо (последното преброяване).</summary>
    public decimal? FinalQuantity { get; private set; }

    /// <summary>Фактическо минус отчетно: положително = излишък, отрицателно = липса.</summary>
    public decimal? Difference { get; private set; }

    public decimal? DifferenceValue { get; private set; }

    public IReadOnlyList<InventoryCount> Counts => _counts.AsReadOnly();

    internal InventoryCount RecordCount(decimal quantity, long userId, DateTime countedAtUtc)
    {
        Guard.NotNegative(quantity, "Преброено количество");
        if (SerialNumberId is not null && quantity > 1)
        {
            throw new DomainException("За сериен номер преброеното количество е 0 или 1.");
        }

        int round = _counts.Count == 0 ? 1 : _counts.Max(c => c.CountRound) + 1;
        var count = new InventoryCount(round, DecimalPrecision.Quantity(quantity), userId, countedAtUtc);
        _counts.Add(count);

        if (round == 1)
        {
            CountedQuantity = count.Quantity;
        }
        else
        {
            RecountQuantity = count.Quantity;
        }

        FinalQuantity = count.Quantity;
        Difference = DecimalPrecision.Quantity(FinalQuantity.Value - BookQuantity);
        DifferenceValue = DecimalPrecision.Amount(Difference.Value * BookUnitCost);
        return count;
    }
}
