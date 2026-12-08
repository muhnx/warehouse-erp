using System;
using Warehouse.Domain.Enums;

namespace Warehouse.Domain.Documents;

/// <summary>Входни данни за ред на документ.</summary>
public sealed record StockDocumentLineData
{
    public required long ProductId { get; init; }

    public required decimal Quantity { get; init; }

    /// <summary>Мерната единица, в която е въведено количеството.</summary>
    public required long UnitId { get; init; }

    /// <summary>Допълнителна мерна единица на артикула; празно, ако е въведено в основната.</summary>
    public long? ProductUnitId { get; init; }

    /// <summary>Коефициент към основната мерна единица (1 за основната).</summary>
    public decimal Factor { get; init; } = 1m;

    public decimal UnitPrice { get; init; }

    public decimal DiscountPercent { get; init; }

    public decimal TaxRatePercent { get; init; }

    public long? BatchId { get; init; }

    public string? BatchNumber { get; init; }

    public long? SerialNumberId { get; init; }

    public string? Serial { get; init; }

    public DateOnly? ExpiryDate { get; init; }

    public long? SourceLocationId { get; init; }

    public long? TargetLocationId { get; init; }

    public StockStatus StockStatus { get; init; } = StockStatus.Available;

    /// <summary>Нов статус при смяна на статус чрез преместване (PRM).</summary>
    public StockStatus? TargetStockStatus { get; init; }

    public string? Note { get; init; }

    /// <summary>Само за корекция на наличност: увеличение (In) или намаление (Out).</summary>
    public MovementDirection? Direction { get; init; }
}
