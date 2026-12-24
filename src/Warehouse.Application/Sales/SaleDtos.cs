using System.Collections.Generic;
using Warehouse.Domain.Common;

namespace Warehouse.Application.Sales;

/// <summary>Артикул, който може да се добави в продажбата. Цената и количеството са за посочената мерна единица.</summary>
/// <param name="Factor">Колко основни единици има в мерната единица.</param>
/// <param name="BaseDecimalPlaces">Знаци след запетаята на основната единица (0 – само цели бройки).</param>
/// <param name="UnitPrice">Продажна цена без ДДС; null без право за преглед на продажни цени.</param>
/// <param name="Available">Свободно количество в склада, без резервираното и без стоката с изтекъл срок.</param>
/// <param name="TracksSerialNumbers">Продава се само с конкретен сериен номер.</param>
/// <param name="SerialNumberId">Конкретен сериен номер, ако артикулът се следи по серийни номера.</param>
public sealed record SaleItemDto(
    long ProductId,
    string Code,
    string Name,
    long UnitId,
    string UnitCode,
    decimal Factor,
    int BaseDecimalPlaces,
    decimal? UnitPrice,
    decimal TaxRatePercent,
    decimal Available,
    bool TracksSerialNumbers,
    long? SerialNumberId,
    string? Serial)
{
    /// <summary>Единичната цена с ДДС – така се показва на касата.</summary>
    public decimal? GrossUnitPrice => UnitPrice is decimal price ? WithTax(price) : null;

    /// <summary>Сума с ДДС, закръглена до стотинка.</summary>
    public decimal WithTax(decimal netAmount) => DecimalPrecision.Amount(netAmount * (1m + (TaxRatePercent / 100m)));
}

/// <summary>Продажба за записване. Без клиент се използва „Клиент на дребно“.</summary>
public sealed record SaleModel(long WarehouseId, long? CustomerId, IReadOnlyList<SaleLineModel> Lines);

/// <summary>Ред от продажбата. Без цена се взема текущата продажна цена на артикула.</summary>
public sealed record SaleLineModel(long ProductId, long UnitId, decimal Quantity, decimal? UnitPrice, long? SerialNumberId);

/// <summary>Записаната продажба. Номерът е null, когато е останала чернова.</summary>
public sealed record SaleResultDto(long DocumentId, string? Number, bool IsPosted);
