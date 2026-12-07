using Warehouse.Domain.Enums;

namespace Warehouse.Domain.Stock;

/// <summary>Измеренията, по които се води наличността.</summary>
public readonly record struct StockKey(
    long WarehouseId,
    long? LocationId,
    long ProductId,
    long? BatchId,
    long? SerialNumberId,
    StockStatus Status);
