using System.Collections.Generic;
using System.Linq;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Domain.Security;

/// <summary>Определение на системна роля с началния ѝ набор от права.</summary>
public sealed record SystemRoleDefinition(string Name, string Description, bool GrantsAllWarehouses, IReadOnlyList<string> PermissionCodes);

/// <summary>Четирите системни роли от матрицата в Етап 1.</summary>
public static class SystemRoles
{
    public const string Administrator = "Администратор";
    public const string Manager = "Управител";
    public const string Storekeeper = "Складов служител";
    public const string Viewer = "Наблюдател";

    public static IReadOnlyList<SystemRoleDefinition> All { get; } = new[]
    {
        new SystemRoleDefinition(
            Administrator,
            "Пълен достъп, включително потребители, настройки, архиви и журнал.",
            true,
            PermissionCatalog.All.Select(p => p.Code).ToList()),
        new SystemRoleDefinition(
            Manager,
            "Всички складови операции и номенклатури без администрация и сторниране.",
            true,
            ManagerPermissions()),
        new SystemRoleDefinition(
            Storekeeper,
            "Въвеждане на доставки, изписвания, трансфери, резервации и преброявания в разрешените складове.",
            false,
            StorekeeperPermissions()),
        new SystemRoleDefinition(
            Viewer,
            "Само преглед и експорт в разрешените складове.",
            false,
            ViewerPermissions()),
    };

    private static List<string> ManagerPermissions()
    {
        var excluded = new HashSet<string>
        {
            Code(Resources.Users, Operations.Manage),
            Code(Resources.Roles, Operations.Manage),
            Code(Resources.Settings, Operations.Manage),
            Code(Resources.Backups, Operations.Manage),
            Code(Resources.AuditLog, Operations.View),
            Code(Resources.Documents, Operations.Reverse),
            Code(Resources.Stock, Operations.AllowNegative),
            Code(Resources.Stock, Operations.IssueExpired),
        };

        return PermissionCatalog.All.Select(p => p.Code).Where(c => !excluded.Contains(c)).ToList();
    }

    private static List<string> StorekeeperPermissions()
    {
        string[] operational = { Resources.Receipts, Resources.Issues, Resources.Transfers, Resources.Reservations };
        return Codes(
                Code(Resources.Products, Operations.View),
                Code(Resources.Products, Operations.ManageBarcodes),
                Code(Resources.Partners, Operations.View),
                Code(Resources.Warehouses, Operations.View),
                Code(Resources.Corrections, Operations.View),
                Code(Resources.Inventory, Operations.View),
                Code(Resources.Inventory, Operations.Count),
                Code(Resources.Reports, Operations.View),
                Code(Resources.Reports, Operations.Export),
                Code(Resources.Reports, Operations.ViewSalePrice))
            .Concat(ForResources(operational, Operations.View, Operations.Edit, Operations.DeleteOwnDraft))
            .ToList();
    }

    private static List<string> ViewerPermissions() =>
        Codes(
                Code(Resources.Products, Operations.View),
                Code(Resources.Partners, Operations.View),
                Code(Resources.Warehouses, Operations.View),
                Code(Resources.Inventory, Operations.View),
                Code(Resources.Reports, Operations.View),
                Code(Resources.Reports, Operations.Export),
                Code(Resources.Reports, Operations.ViewSalePrice))
            .Concat(ForResources(DocumentResources, Operations.View))
            .ToList();
}
