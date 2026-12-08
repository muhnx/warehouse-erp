using System.Reflection;
using Warehouse.Domain.Common;

namespace Warehouse.Tests.TestSupport;

/// <summary>Задава идентификатор на нов обект, както би го направила базата след запис.</summary>
internal static class EntityIds
{
    private static readonly PropertyInfo IdProperty = typeof(Entity).GetProperty(nameof(Entity.Id))!;

    public static T WithId<T>(this T entity, long id)
        where T : Entity
    {
        IdProperty.SetValue(entity, id);
        return entity;
    }
}
