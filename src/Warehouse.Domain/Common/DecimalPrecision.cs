using System;

namespace Warehouse.Domain.Common;

/// <summary>
/// Точност на количествата, цените и стойностите. Всички закръгляния използват
/// <see cref="MidpointRounding.AwayFromZero"/>, за да съвпадат с ръчно изчисление.
/// </summary>
public static class DecimalPrecision
{
    public const int QuantityScale = 4;
    public const int PriceScale = 4;
    public const int AmountScale = 2;
    public const int UnitCostScale = 6;
    public const int PercentScale = 2;

    /// <summary>Общ брой значещи цифри за колоните в базата (18 за всички).</summary>
    public const int Precision = 18;

    public static decimal Quantity(decimal value) => Math.Round(value, QuantityScale, MidpointRounding.AwayFromZero);

    public static decimal Quantity(decimal value, int unitDecimalPlaces) =>
        Math.Round(value, Math.Min(unitDecimalPlaces, QuantityScale), MidpointRounding.AwayFromZero);

    public static decimal Price(decimal value) => Math.Round(value, PriceScale, MidpointRounding.AwayFromZero);

    public static decimal Amount(decimal value) => Math.Round(value, AmountScale, MidpointRounding.AwayFromZero);

    public static decimal UnitCost(decimal value) => Math.Round(value, UnitCostScale, MidpointRounding.AwayFromZero);
}
