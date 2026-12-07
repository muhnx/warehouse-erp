using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;

namespace Warehouse.Domain.Stock;

/// <summary>
/// Сериен номер. Може да е в най-много една активна наличност (правило П04),
/// затова текущото му местоположение се пази тук.
/// </summary>
public sealed class SerialNumber : Entity, IVersioned
{
    public const int MaxSerialLength = 100;

    private SerialNumber()
    {
        Serial = string.Empty;
    }

    public SerialNumber(long productId, string serial, long? batchId)
    {
        ProductId = Guard.Id(productId, "Артикул");
        Serial = Guard.Required(serial, "Сериен номер", MaxSerialLength);
        BatchId = batchId;
        Status = SerialNumberStatus.Issued;
    }

    public long ProductId { get; private set; }

    public string Serial { get; private set; }

    public long? BatchId { get; private set; }

    public SerialNumberStatus Status { get; private set; }

    public long? CurrentWarehouseId { get; private set; }

    public long? CurrentLocationId { get; private set; }

    public long Version { get; private set; } = 1;

    /// <summary>Заприхождаване. Номер, който вече е в наличност, не може да бъде заприходен повторно.</summary>
    public void Receive(long warehouseId, long? locationId)
    {
        if (Status == SerialNumberStatus.InStock)
        {
            throw new DomainException($"Серийният номер {Serial} вече е в наличност.");
        }

        if (Status == SerialNumberStatus.Scrapped)
        {
            throw new DomainException($"Серийният номер {Serial} е бракуван.");
        }

        Status = SerialNumberStatus.InStock;
        CurrentWarehouseId = Guard.Id(warehouseId, "Склад");
        CurrentLocationId = locationId;
    }

    public void MoveTo(long warehouseId, long? locationId)
    {
        EnsureInStock();
        CurrentWarehouseId = Guard.Id(warehouseId, "Склад");
        CurrentLocationId = locationId;
    }

    public void Issue()
    {
        EnsureInStock();
        Status = SerialNumberStatus.Issued;
        CurrentWarehouseId = null;
        CurrentLocationId = null;
    }

    public void Scrap()
    {
        EnsureInStock();
        Status = SerialNumberStatus.Scrapped;
        CurrentWarehouseId = null;
        CurrentLocationId = null;
    }

    /// <summary>Връща в наличност номер, изписан или бракуван с документ, който се сторнира.</summary>
    public void RestoreByReversal(long warehouseId, long? locationId)
    {
        if (Status == SerialNumberStatus.InStock)
        {
            throw new DomainException($"Серийният номер {Serial} вече е в наличност.");
        }

        Status = SerialNumberStatus.InStock;
        CurrentWarehouseId = Guard.Id(warehouseId, "Склад");
        CurrentLocationId = locationId;
    }

    private void EnsureInStock()
    {
        if (Status != SerialNumberStatus.InStock)
        {
            throw new DomainException($"Серийният номер {Serial} не е в наличност.");
        }
    }
}
