using System;
using System.Collections.Generic;

namespace Warehouse.Application.Security;

/// <summary>Правата на влезлия потребител, заредени от базата.</summary>
public sealed record UserAccess(
    long UserId,
    string UserName,
    IReadOnlySet<string> Permissions,
    bool AllWarehouses,
    IReadOnlySet<long> WarehouseIds,
    bool AllowNegativeStock)
{
    public bool Has(string permissionCode) => Permissions.Contains(permissionCode);

    public bool CanAccessWarehouse(long warehouseId) => AllWarehouses || WarehouseIds.Contains(warehouseId);
}
