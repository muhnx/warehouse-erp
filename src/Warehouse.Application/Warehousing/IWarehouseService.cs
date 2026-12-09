using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Warehouse.Application.Warehousing;

/// <summary>Складове, йерархия на складовите места (зона → ред → стелаж → ниво → клетка) и разрешени потребители.</summary>
public interface IWarehouseService
{
    /// <summary>Само складовете, до които потребителят има достъп.</summary>
    Task<IReadOnlyList<WarehouseDto>> GetWarehousesAsync(bool includeInactive, CancellationToken cancellationToken = default);

    Task<long> CreateWarehouseAsync(WarehouseEditModel model, CancellationToken cancellationToken = default);

    Task UpdateWarehouseAsync(long warehouseId, long expectedVersion, WarehouseEditModel model, CancellationToken cancellationToken = default);

    Task SetWarehouseActiveAsync(long warehouseId, long expectedVersion, bool isActive, CancellationToken cancellationToken = default);

    /// <summary>
    /// Изтрива склад без документи, движения, наличности, резервации и инвентаризации, заедно с неизползваните му места.
    /// Основният склад и използваните складове не се изтриват, за да се запази историята.
    /// </summary>
    Task DeleteWarehouseAsync(long warehouseId, long expectedVersion, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StorageLocationDto>> GetLocationsAsync(long warehouseId, bool includeInactive, CancellationToken cancellationToken = default);

    /// <summary>Без <paramref name="parentId"/> създава зона; иначе място на следващото ниво.</summary>
    Task<long> CreateLocationAsync(long warehouseId, long? parentId, string code, string? name, CancellationToken cancellationToken = default);

    Task RenameLocationAsync(long locationId, long expectedVersion, string? name, CancellationToken cancellationToken = default);

    Task SetLocationActiveAsync(long locationId, long expectedVersion, bool isActive, CancellationToken cancellationToken = default);

    /// <summary>Изтрива складово място без подчинени места и без складова история.</summary>
    Task DeleteLocationAsync(long locationId, long expectedVersion, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<long>> GetAllowedUsersAsync(long warehouseId, CancellationToken cancellationToken = default);

    Task SetAllowedUsersAsync(long warehouseId, IReadOnlyCollection<long> userIds, CancellationToken cancellationToken = default);
}
