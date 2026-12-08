namespace Warehouse.Domain.Security;

/// <summary>Връзка потребител–роля.</summary>
public sealed class UserRole
{
    private UserRole()
    {
    }

    internal UserRole(long roleId)
    {
        RoleId = roleId;
    }

    public long UserId { get; private set; }

    public long RoleId { get; private set; }
}
