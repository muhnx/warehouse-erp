using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;

namespace Warehouse.Domain.Warehousing;

/// <summary>
/// Складово място в йерархията зона → ред → стелаж → ниво → клетка.
/// Пълният код (напр. A-01-03-2-05) е уникален в рамките на склада.
/// </summary>
public sealed class StorageLocation : AuditableEntity
{
    public const int MaxCodeLength = 20;
    public const int MaxFullCodeLength = 120;
    public const char Separator = '-';

    private StorageLocation()
    {
        Code = string.Empty;
        FullCode = string.Empty;
    }

    private StorageLocation(long warehouseId, long? parentId, LocationLevel level, string code, string fullCode, string? name)
    {
        WarehouseId = Guard.Id(warehouseId, "Склад");
        ParentId = parentId;
        Level = level;
        Code = code;
        FullCode = Codes.Normalize(fullCode);
        Name = Guard.Optional(name, "Наименование", 100);
        IsActive = true;
    }

    public long WarehouseId { get; private set; }

    public long? ParentId { get; private set; }

    public LocationLevel Level { get; private set; }

    public string Code { get; private set; }

    public string FullCode { get; private set; }

    public string? Name { get; private set; }

    public bool IsActive { get; private set; }

    /// <summary>Създава зона (най-горно ниво).</summary>
    public static StorageLocation CreateZone(long warehouseId, string code, string? name = null)
    {
        string validated = ValidateCode(code);
        return new StorageLocation(warehouseId, null, LocationLevel.Zone, validated, validated, name);
    }

    /// <summary>Създава подчинено място на следващото ниво спрямо <paramref name="parent"/>.</summary>
    public static StorageLocation CreateChild(StorageLocation parent, string code, string? name = null)
    {
        System.ArgumentNullException.ThrowIfNull(parent);

        if (parent.Level == LocationLevel.Bin)
        {
            throw new DomainException("Клетката е най-ниското ниво и не може да има подчинени места.");
        }

        if (parent.Id == 0)
        {
            throw new DomainException("Родителското място трябва да бъде записано преди добавяне на подчинени места.");
        }

        string validated = ValidateCode(code);
        string fullCode = $"{parent.FullCode}{Separator}{validated}";
        if (fullCode.Length > MaxFullCodeLength)
        {
            throw new DomainException("Пълният код на складовото място е твърде дълъг.");
        }

        return new StorageLocation(parent.WarehouseId, parent.Id, parent.Level + 1, validated, fullCode, name);
    }

    public void Rename(string? name) => Name = Guard.Optional(name, "Наименование", 100);

    public void Deactivate(bool hasStock)
    {
        if (hasStock)
        {
            throw new DomainException("Складовото място има наличност и не може да бъде деактивирано.");
        }

        IsActive = false;
    }

    public void Activate() => IsActive = true;

    private static string ValidateCode(string code)
    {
        string validated = Guard.Required(code, "Код", MaxCodeLength);
        if (validated.Contains(Separator, System.StringComparison.Ordinal))
        {
            throw new DomainException($"Кодът на мястото не може да съдържа „{Separator}“.");
        }

        return validated;
    }
}
