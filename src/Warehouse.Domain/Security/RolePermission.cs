namespace Warehouse.Domain.Security;

/// <summary>Връзка роля–право.</summary>
public sealed class RolePermission
{
    private RolePermission()
    {
    }

    internal RolePermission(long permissionId)
    {
        PermissionId = permissionId;
    }

    public long RoleId { get; private set; }

    public long PermissionId { get; private set; }
}
