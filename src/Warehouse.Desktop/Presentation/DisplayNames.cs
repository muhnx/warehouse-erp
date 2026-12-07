using System;
using Warehouse.Domain.Documents;
using Warehouse.Domain.Enums;

namespace Warehouse.Desktop.Presentation;

/// <summary>Наименования на български за изброимите типове, показвани в интерфейса.</summary>
public static class DisplayNames
{
    public static string Of(object? value) => value switch
    {
        null => string.Empty,
        DocumentStatus status => Of(status),
        DocumentType type => DocumentTypeRules.For(type).DisplayName,
        StockStatus status => Of(status),
        InventoryStage stage => Of(stage),
        InventoryScopeType scope => Of(scope),
        PartnerType type => type == PartnerType.Individual ? "Физическо лице" : "Юридическо лице",
        SerialNumberStatus status => Of(status),
        ReservationStatus status => Of(status),
        LocationLevel level => Of(level),
        MovementDirection direction => direction == MovementDirection.In ? "Увеличение" : "Намаление",
        bool flag => flag ? "Да" : "Не",
        Enum other => other.ToString(),
        _ => value.ToString() ?? string.Empty,
    };

    public static string Of(DocumentStatus status) => status switch
    {
        DocumentStatus.Draft => "Чернова",
        DocumentStatus.Confirmed => "Потвърден",
        DocumentStatus.Posted => "Приключен",
        DocumentStatus.Cancelled => "Анулиран",
        DocumentStatus.Reversed => "Сторниран",
        _ => status.ToString(),
    };

    public static string Of(StockStatus status) => status switch
    {
        StockStatus.Available => "Налична",
        StockStatus.Reserved => "Резервирана",
        StockStatus.Blocked => "Блокирана",
        StockStatus.Damaged => "Повредена",
        StockStatus.UnderInspection => "За проверка",
        StockStatus.Scrapped => "Бракувана",
        _ => status.ToString(),
    };

    public static string Of(InventoryStage stage) => stage switch
    {
        InventoryStage.Preparation => "Подготовка",
        InventoryStage.Counting => "Броене",
        InventoryStage.Review => "Преглед",
        InventoryStage.Approved => "Одобрена",
        InventoryStage.Closed => "Приключена",
        InventoryStage.Cancelled => "Анулирана",
        _ => stage.ToString(),
    };

    public static string Of(InventoryScopeType scope) => scope switch
    {
        InventoryScopeType.Warehouse => "Целият склад",
        InventoryScopeType.Zone => "Зона",
        InventoryScopeType.Category => "Категория",
        InventoryScopeType.Products => "Избрани артикули",
        _ => scope.ToString(),
    };

    public static string Of(SerialNumberStatus status) => status switch
    {
        SerialNumberStatus.InStock => "В наличност",
        SerialNumberStatus.Issued => "Изписан",
        SerialNumberStatus.Scrapped => "Бракуван",
        _ => status.ToString(),
    };

    public static string Of(ReservationStatus status) => status switch
    {
        ReservationStatus.Active => "Активна",
        ReservationStatus.Fulfilled => "Изпълнена",
        ReservationStatus.Released => "Освободена",
        ReservationStatus.Expired => "Изтекла",
        _ => status.ToString(),
    };

    public static string Of(LocationLevel level) => level switch
    {
        LocationLevel.Zone => "Зона",
        LocationLevel.Row => "Ред",
        LocationLevel.Rack => "Стелаж",
        LocationLevel.Shelf => "Ниво",
        LocationLevel.Bin => "Клетка",
        _ => level.ToString(),
    };
}

/// <summary>Елемент за падащо меню: стойност и наименование.</summary>
public sealed record ChoiceItem<T>(T Value, string Name)
{
    public override string ToString() => Name;
}
