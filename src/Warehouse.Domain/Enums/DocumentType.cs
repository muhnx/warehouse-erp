namespace Warehouse.Domain.Enums;

/// <summary>Видове складови документи. Стойностите се пазят в базата и не трябва да се преномерират.</summary>
public enum DocumentType
{
    /// <summary>Складова разписка.</summary>
    WarehouseReceipt = 1,

    /// <summary>Доставка от доставчик.</summary>
    SupplierDelivery = 2,

    /// <summary>Връщане към доставчик.</summary>
    SupplierReturn = 3,

    /// <summary>Продажба / експедиция.</summary>
    Sale = 4,

    /// <summary>Връщане от клиент.</summary>
    CustomerReturn = 5,

    /// <summary>Вътрешно изписване.</summary>
    InternalIssue = 6,

    /// <summary>Вътрешно заприхождаване.</summary>
    InternalReceipt = 7,

    /// <summary>Трансфер между складове.</summary>
    Transfer = 8,

    /// <summary>Преместване между складови места или смяна на статус.</summary>
    LocationMove = 9,

    /// <summary>Бракуване.</summary>
    Scrap = 10,

    /// <summary>Корекция на наличност.</summary>
    StockCorrection = 11,

    /// <summary>Инвентаризация.</summary>
    Inventory = 12,

    /// <summary>Резервиране.</summary>
    Reservation = 13,

    /// <summary>Освобождаване на резервация.</summary>
    ReservationRelease = 14,

    /// <summary>Сторниращ документ.</summary>
    Reversal = 15,
}
