using System.Collections.Generic;
using System.Linq;
using Warehouse.Domain.Common;

namespace Warehouse.Domain.Security;

/// <summary>Роля с набор от права. Системните роли не се изтриват и не се преименуват.</summary>
public sealed class Role : AuditableEntity
{
    public const int MaxNameLength = 100;

    private readonly List<RolePermission> _permissions = new();

    private Role()
    {
        Name = string.Empty;
    }

    public Role(string name, string? description, bool grantsAllWarehouses, bool isSystem = false)
    {
        Name = Guard.Required(name, "Наименование", MaxNameLength);
        Description = Guard.Optional(description, "Описание", 500);
        GrantsAllWarehouses = grantsAllWarehouses;
        IsSystem = isSystem;
    }

    public string Name { get; private set; }

    public string? Description { get; private set; }

    public bool IsSystem { get; private set; }

    /// <summary>Достъп до всички складове без изрични записи в UserWarehouses.</summary>
    public bool GrantsAllWarehouses { get; private set; }

    public IReadOnlyList<RolePermission> Permissions => _permissions.AsReadOnly();

    public void UpdateDetails(string name, string? description, bool grantsAllWarehouses)
    {
        string newName = Guard.Required(name, "Наименование", MaxNameLength);
        if (IsSystem && newName != Name)
        {
            throw new DomainException("Системна роля не може да се преименува.");
        }

        Name = newName;
        Description = Guard.Optional(description, "Описание", 500);
        GrantsAllWarehouses = grantsAllWarehouses;
    }

    public void Grant(long permissionId)
    {
        Guard.Id(permissionId, "Право");
        if (_permissions.All(p => p.PermissionId != permissionId))
        {
            _permissions.Add(new RolePermission(permissionId));
        }
    }

    public void Revoke(long permissionId)
    {
        RolePermission? item = _permissions.FirstOrDefault(p => p.PermissionId == permissionId);
        if (item is not null)
        {
            _permissions.Remove(item);
        }
    }

    public void EnsureCanDelete()
    {
        if (IsSystem)
        {
            throw new DomainException("Системна роля не може да се изтрие.");
        }
    }
}
