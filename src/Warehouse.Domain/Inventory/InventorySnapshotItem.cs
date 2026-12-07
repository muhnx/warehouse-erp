namespace Warehouse.Domain.Inventory;

/// <summary>Отчетна наличност към момента на замразяване.</summary>
public sealed record InventorySnapshotItem(
    long ProductId,
    long? LocationId,
    long? BatchId,
    long? SerialNumberId,
    decimal BookQuantity,
    decimal BookUnitCost);
