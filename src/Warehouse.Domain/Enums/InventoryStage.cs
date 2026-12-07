namespace Warehouse.Domain.Enums;

public enum InventoryStage
{
    Preparation = 1,
    Counting = 2,
    Review = 3,
    Approved = 4,
    Closed = 5,

    /// <summary>Анулирана преди одобрение; не създава корекции и не блокира движенията.</summary>
    Cancelled = 6,
}
