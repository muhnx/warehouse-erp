namespace Warehouse.Application.Catalog;

public sealed record CategoryDto(long Id, long? ParentId, string Name, string? Description, bool IsActive, long Version);

public sealed record UnitOfMeasureDto(long Id, string Code, string Name, int DecimalPlaces, bool IsSystem, bool IsActive);

public sealed record TaxGroupDto(long Id, string Code, string Name, decimal RatePercent, bool IsActive);
