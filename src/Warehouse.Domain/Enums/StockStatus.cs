namespace Warehouse.Domain.Enums;

/// <summary>Статус на стоката в наличност.</summary>
public enum StockStatus
{
    Available = 1,
    Reserved = 2,
    Blocked = 3,
    Damaged = 4,
    UnderInspection = 5,
    Scrapped = 6,
}
