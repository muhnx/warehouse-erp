using Warehouse.Domain.Common;

namespace Warehouse.Domain.Catalog;

/// <summary>Мерна единица. Системните единици не могат да се изтриват.</summary>
public sealed class UnitOfMeasure : Entity
{
    public const int MaxCodeLength = 10;
    public const int MaxNameLength = 50;

    private UnitOfMeasure()
    {
        Code = string.Empty;
        Name = string.Empty;
    }

    public UnitOfMeasure(string code, string name, int decimalPlaces, bool isSystem)
    {
        Code = Guard.Required(code, "Код", MaxCodeLength);
        Name = Guard.Required(name, "Наименование", MaxNameLength);
        DecimalPlaces = ValidateDecimals(decimalPlaces);
        IsSystem = isSystem;
        IsActive = true;
    }

    public string Code { get; private set; }

    public string Name { get; private set; }

    /// <summary>Брой знаци след десетичната запетая за количества в тази единица (0–4).</summary>
    public int DecimalPlaces { get; private set; }

    public bool IsSystem { get; private set; }

    public bool IsActive { get; private set; }

    public void Rename(string name) => Name = Guard.Required(name, "Наименование", MaxNameLength);

    public void SetActive(bool isActive)
    {
        if (!isActive && IsSystem)
        {
            throw new DomainException("Системна мерна единица не може да бъде деактивирана.");
        }

        IsActive = isActive;
    }

    private static int ValidateDecimals(int decimalPlaces)
    {
        if (decimalPlaces < 0 || decimalPlaces > DecimalPrecision.QuantityScale)
        {
            throw new DomainException($"Знаците след запетаята трябва да са между 0 и {DecimalPrecision.QuantityScale}.");
        }

        return decimalPlaces;
    }
}
