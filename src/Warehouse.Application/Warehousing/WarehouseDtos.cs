using System.Collections.Generic;
using Warehouse.Domain.Enums;

namespace Warehouse.Application.Warehousing;

public sealed record WarehouseEditModel(string Code, string Name, string? Address, string? ResponsiblePerson);

public sealed record WarehouseDto(long Id, string Code, string Name, string? Address, string? ResponsiblePerson, bool IsActive, long Version);

public sealed record StorageLocationDto(long Id, long WarehouseId, long? ParentId, LocationLevel Level, string Code, string FullCode, string? Name, bool IsActive, long Version);

public sealed record WarehouseUsersDto(long WarehouseId, IReadOnlyList<long> UserIds);
