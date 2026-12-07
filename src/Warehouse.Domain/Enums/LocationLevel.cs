namespace Warehouse.Domain.Enums;

/// <summary>Ниво в йерархията на складовите места: зона → ред → стелаж → ниво → клетка.</summary>
public enum LocationLevel
{
    Zone = 1,
    Row = 2,
    Rack = 3,
    Shelf = 4,
    Bin = 5,
}
