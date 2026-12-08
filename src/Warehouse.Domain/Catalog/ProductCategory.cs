using System.Collections.Generic;
using Warehouse.Domain.Common;

namespace Warehouse.Domain.Catalog;

/// <summary>Категория на артикули с йерархична структура.</summary>
public sealed class ProductCategory : AuditableEntity
{
    public const int MaxNameLength = 100;

    private ProductCategory()
    {
        Name = string.Empty;
    }

    public ProductCategory(string name, long? parentId, string? description = null)
    {
        Name = Guard.Required(name, "Наименование", MaxNameLength);
        Description = Guard.Optional(description, "Описание", 500);
        ParentId = parentId;
        IsActive = true;
    }

    public long? ParentId { get; private set; }

    public string Name { get; private set; }

    public string? Description { get; private set; }

    public bool IsActive { get; private set; }

    public void Update(string name, string? description)
    {
        Name = Guard.Required(name, "Наименование", MaxNameLength);
        Description = Guard.Optional(description, "Описание", 500);
    }

    /// <summary>
    /// Сменя родителската категория. <paramref name="parentMap"/> съдържа родителя на всяка съществуваща категория
    /// и се използва за откриване на циклична зависимост.
    /// </summary>
    public void ChangeParent(long? newParentId, IReadOnlyDictionary<long, long?> parentMap)
    {
        CategoryHierarchy.EnsureNoCycle(Id, newParentId, parentMap);
        ParentId = newParentId;
    }

    public void SetActive(bool isActive) => IsActive = isActive;
}
