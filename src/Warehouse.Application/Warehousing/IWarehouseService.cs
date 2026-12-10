using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Warehouse.Application.Warehousing;

/// <summary>Складове, йерархия на складовите места (зона → ред → стелаж → ниво → клетка) и разрешени потребители.</summary>
public interface IWarehouseService
{
    /// <summary>Само складовете, до които потребителят има достъп.</summary>
    Task<IReadOnlyList<WarehouseDto>> GetWarehousesAsync(bool includeInactive, CancellationToken cancellationToken = default);

    /// <summary>Кодът, който ще получи нов склад, ако полето „Код“ остане празно (само за показване).</summary>
    Task<string> SuggestWarehouseCodeAsync(CancellationToken cancellationToken = default);

    /// <summary>Създава склад. Ако кодът е празен, се генерира автоматично.</summary>
    Task<long> CreateWarehouseAsync(WarehouseEditModel model, CancellationToken cancellationToken = default);

    Task UpdateWarehouseAsync(long warehouseId, long expectedVersion, WarehouseEditModel model, CancellationToken cancellationToken = default);

    Task SetWarehouseActiveAsync(long warehouseId, long expectedVersion, bool isActive, CancellationToken cancellationToken = default);

    /// <summary>
    /// Изтрива склад без документи, движения, наличности, резервации и инвентаризации, заедно с неизползваните му места.
    /// Основният склад и използваните складове не се изтриват, за да се запази историята.
    /// </summary>
    Task DeleteWarehouseAsync(long warehouseId, long expectedVersion, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StorageLocationDto>> GetLocationsAsync(long warehouseId, bool includeInactive, CancellationToken cancellationToken = default);

    /// <summary>Следващият свободен код за място под <paramref name="parentId"/> (null – зона). Празен низ, ако под мястото не може да има други.</summary>
    Task<string> SuggestLocationCodeAsync(long warehouseId, long? parentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Без <paramref name="parentId"/> създава зона; иначе място на следващото ниво.
    /// Празен <paramref name="code"/> означава автоматичен код (зони A, B…; по-долните нива 01, 02…).
    /// </summary>
    Task<long> CreateLocationAsync(long warehouseId, long? parentId, string code, string? name, CancellationToken cancellationToken = default);

    Task RenameLocationAsync(long locationId, long expectedVersion, string? name, CancellationToken cancellationToken = default);

    Task SetLocationActiveAsync(long locationId, long expectedVersion, bool isActive, CancellationToken cancellationToken = default);

    /// <summary>Изтрива складово място без подчинени места и без складова история.</summary>
    Task DeleteLocationAsync(long locationId, long expectedVersion, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<long>> GetAllowedUsersAsync(long warehouseId, CancellationToken cancellationToken = default);

    Task SetAllowedUsersAsync(long warehouseId, IReadOnlyCollection<long> userIds, CancellationToken cancellationToken = default);
}
