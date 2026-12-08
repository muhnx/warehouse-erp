namespace Warehouse.Domain.Security;

/// <summary>Склад, до който потребителят има достъп.</summary>
public sealed class UserWarehouse
{
    private UserWarehouse()
    {
    }

    internal UserWarehouse(long warehouseId)
    {
        WarehouseId = warehouseId;
    }

    public long UserId { get; private set; }

    public long WarehouseId { get; private set; }
}
