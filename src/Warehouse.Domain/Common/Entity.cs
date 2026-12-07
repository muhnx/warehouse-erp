namespace Warehouse.Domain.Common;

/// <summary>Базов клас за обекти с изкуствен първичен ключ.</summary>
public abstract class Entity
{
    public long Id { get; protected set; }
}
