using Warehouse.Domain.Common;

namespace Warehouse.Domain.Catalog;

/// <summary>Допълнителна мерна единица на артикул и коефициентът ѝ спрямо основната.</summary>
public sealed class ProductUnit : Entity
{
    private ProductUnit()
    {
    }

    internal ProductUnit(long productId, long unitId, decimal factor, bool isDefaultForPurchase, bool isDefaultForSale)
    {
        ProductId = productId;
        UnitId = Guard.Id(unitId, "Мерна единица");
        Factor = Guard.Positive(factor, "Коефициент");
        IsDefaultForPurchase = isDefaultForPurchase;
        IsDefaultForSale = isDefaultForSale;
    }

    public long ProductId { get; private set; }

    public long UnitId { get; private set; }

    /// <summary>Колко основни единици съдържа една допълнителна (напр. кашон = 12 бр.).</summary>
    public decimal Factor { get; private set; }

    public bool IsDefaultForPurchase { get; private set; }

    public bool IsDefaultForSale { get; private set; }

    /// <summary>Преобразува количество в основна мерна единица.</summary>
    public decimal ToBaseQuantity(decimal quantity, int baseUnitDecimalPlaces) =>
        DecimalPrecision.Quantity(quantity * Factor, baseUnitDecimalPlaces);
}
