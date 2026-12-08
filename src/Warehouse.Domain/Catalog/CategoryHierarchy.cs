using System;
using System.Collections.Generic;
using Warehouse.Domain.Common;

namespace Warehouse.Domain.Catalog;

/// <summary>Правило: категория не може да бъде собствен родител, пряк или непряк.</summary>
public static class CategoryHierarchy
{
    public static void EnsureNoCycle(long categoryId, long? newParentId, IReadOnlyDictionary<long, long?> parentMap)
    {
        ArgumentNullException.ThrowIfNull(parentMap);

        if (newParentId is null)
        {
            return;
        }

        var visited = new HashSet<long>();
        long? current = newParentId;
        while (current is long id)
        {
            if (id == categoryId)
            {
                throw new DomainException("Категорията не може да бъде подкатегория на себе си или на своя подкатегория.");
            }

            if (!visited.Add(id))
            {
                throw new DomainException("В йерархията на категориите има циклична зависимост.");
            }

            current = parentMap.TryGetValue(id, out long? parent) ? parent : null;
        }
    }
}
