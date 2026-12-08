using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Audit;
using Warehouse.Application.Common;
using Warehouse.Domain.Common;
using Warehouse.Domain.Security;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Application.Security;

/// <summary>Роли и правата им по операции. Ролята „Администратор“ винаги има всички права.</summary>
public interface IRoleService
{
    Task<IReadOnlyList<RoleListItemDto>> GetRolesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PermissionDto>> GetPermissionsAsync(CancellationToken cancellationToken = default);

    Task<RoleDetailsDto> GetAsync(long roleId, CancellationToken cancellationToken = default);

    Task<long> CreateAsync(RoleEditModel model, CancellationToken cancellationToken = default);

    Task UpdateAsync(long roleId, long expectedVersion, RoleEditModel model, CancellationToken cancellationToken = default);

    Task DeleteAsync(long roleId, long expectedVersion, CancellationToken cancellationToken = default);
}

internal sealed class RoleService : IRoleService
{
    private const string EntityType = "Роля";

    private static readonly Dictionary<string, string> ResourceNames = new(StringComparer.Ordinal)
    {
        [Resources.Products] = "Артикули",
        [Resources.Partners] = "Контрагенти",
        [Resources.Warehouses] = "Складове",
        [Resources.Receipts] = "Заприхождаване",
        [Resources.Issues] = "Изписване",
        [Resources.Transfers] = "Трансфери",
        [Resources.Reservations] = "Резервации",
        [Resources.Corrections] = "Корекции и брак",
        [Resources.Documents] = "Документи",
        [Resources.Inventory] = "Инвентаризации",
        [Resources.Reports] = "Справки и цени",
        [Resources.Stock] = "Наличности",
        [Resources.Import] = "Импорт",
        [Resources.Users] = "Потребители",
        [Resources.Roles] = "Роли",
        [Resources.Settings] = "Настройки",
        [Resources.Backups] = "Архивиране",
        [Resources.AuditLog] = "Журнал",
    };

    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly IPermissionService _permissions;
    private readonly IAuditWriter _audit;
    private readonly TimeProvider _timeProvider;

    public RoleService(IWarehouseDbContextFactory contextFactory, IPermissionService permissions, IAuditWriter audit, TimeProvider timeProvider)
    {
        _contextFactory = contextFactory;
        _permissions = permissions;
        _audit = audit;
        _timeProvider = timeProvider;
    }

    public static string ResourceName(string resource) => ResourceNames.GetValueOrDefault(resource, resource);

    public async Task<IReadOnlyList<RoleListItemDto>> GetRolesAsync(CancellationToken cancellationToken = default)
    {
        await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        return await context.Roles.AsNoTracking()
            .OrderByDescending(r => r.IsSystem).ThenBy(r => r.Id)
            .Select(r => new RoleListItemDto(
                r.Id,
                r.Version,
                r.Name,
                r.Description,
                r.IsSystem,
                r.GrantsAllWarehouses,
                r.Permissions.Count,
                context.UserRoles.Count(ur => ur.RoleId == r.Id)))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PermissionDto>> GetPermissionsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        List<Permission> permissions = await context.Permissions.AsNoTracking().OrderBy(p => p.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        return permissions
            .Select(p => new PermissionDto(p.Id, p.Code, p.Resource, ResourceName(p.Resource), p.Operation, p.Description))
            .ToList();
    }

    public async Task<RoleDetailsDto> GetAsync(long roleId, CancellationToken cancellationToken = default)
    {
        await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        Role role = (await context.Roles.AsNoTracking().Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == roleId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Ролята не е намерена.");
        return new RoleDetailsDto(role.Id, role.Version, role.Name, role.Description, role.IsSystem, role.GrantsAllWarehouses, IsLocked(role),
            role.Permissions.Select(p => p.PermissionId).ToList());
    }

    public async Task<long> CreateAsync(RoleEditModel model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        await EnsureNameFreeAsync(context, model.Name, null, cancellationToken).ConfigureAwait(false);
        long[] permissionIds = await ValidatePermissionsAsync(context, model.PermissionIds, cancellationToken).ConfigureAwait(false);

        var role = new Role(model.Name, model.Description, model.GrantsAllWarehouses);
        foreach (long permissionId in permissionIds)
        {
            role.Grant(permissionId);
        }

        context.Roles.Add(role);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        await _audit.AddAsync(context, AuditActions.Create, EntityType, Id(role.Id),
            newValues: await SnapshotAsync(context, role, cancellationToken).ConfigureAwait(false), cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        return role.Id;
    }

    public async Task UpdateAsync(long roleId, long expectedVersion, RoleEditModel model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        UserAccess access = await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        Role role = (await context.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == roleId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Ролята не е намерена.");
        context.ExpectVersion(role, expectedVersion);
        await EnsureNameFreeAsync(context, model.Name, role.Id, cancellationToken).ConfigureAwait(false);
        long[] permissionIds = await ValidatePermissionsAsync(context, model.PermissionIds, cancellationToken).ConfigureAwait(false);
        object before = await SnapshotAsync(context, role, cancellationToken).ConfigureAwait(false);

        if (role.IsSystem && !string.Equals(role.Name, model.Name.Trim(), StringComparison.Ordinal))
        {
            // Системните роли се разпознават по име (напр. при защитата на последния администратор).
            throw new DomainException("Системните роли не могат да се преименуват.");
        }

        if (IsLocked(role))
        {
            // Администраторът винаги има всички права и достъп до всички складове; променя се само описанието.
            if (!model.GrantsAllWarehouses || permissionIds.Length != await context.Permissions.CountAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new DomainException("Ролята „Администратор“ винаги има всички права и достъп до всички складове.");
            }
        }

        role.UpdateDetails(model.Name, model.Description, model.GrantsAllWarehouses);
        foreach (RolePermission permission in role.Permissions.Where(p => !permissionIds.Contains(p.PermissionId)).ToList())
        {
            role.Revoke(permission.PermissionId);
        }

        foreach (long permissionId in permissionIds)
        {
            role.Grant(permissionId);
        }

        context.MarkChanged(role, _timeProvider.GetUtcNow().UtcDateTime, access.UserId);
        await _audit.AddAsync(context, AuditActions.Update, EntityType, Id(role.Id), before,
            await SnapshotAsync(context, role, cancellationToken).ConfigureAwait(false), cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        _permissions.Invalidate();
    }

    public async Task DeleteAsync(long roleId, long expectedVersion, CancellationToken cancellationToken = default)
    {
        await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        Role role = (await context.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == roleId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Ролята не е намерена.");
        context.ExpectVersion(role, expectedVersion);
        role.EnsureCanDelete();
        int users = await context.UserRoles.CountAsync(ur => ur.RoleId == roleId, cancellationToken).ConfigureAwait(false);
        if (users > 0)
        {
            throw new DomainException($"Ролята е зададена на {users} потребител(и). Премахнете я от тях, преди да я изтриете.");
        }

        object before = await SnapshotAsync(context, role, cancellationToken).ConfigureAwait(false);
        context.Roles.Remove(role);
        await _audit.AddAsync(context, AuditActions.Delete, EntityType, Id(role.Id), before, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    private static bool IsLocked(Role role) => role.IsSystem && role.Name == SystemRoles.Administrator;

    private Task<UserAccess> EnsureManageAsync(CancellationToken cancellationToken) =>
        _permissions.EnsureAsync(Code(Resources.Roles, Operations.Manage), cancellationToken);

    private static async Task EnsureNameFreeAsync(IWarehouseDbContext context, string name, long? exceptId, CancellationToken cancellationToken)
    {
        string trimmed = Guard.Required(name, "Наименование", Role.MaxNameLength);
        List<string> names = await context.Roles.AsNoTracking().Where(r => r.Id != exceptId).Select(r => r.Name).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (names.Any(n => string.Equals(n, trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DomainException($"Вече има роля с име „{trimmed}“.");
        }
    }

    private static async Task<long[]> ValidatePermissionsAsync(IWarehouseDbContext context, IReadOnlyCollection<long> permissionIds, CancellationToken cancellationToken)
    {
        long[] ids = permissionIds.Distinct().ToArray();
        if (await context.Permissions.CountAsync(p => ids.Contains(p.Id), cancellationToken).ConfigureAwait(false) != ids.Length)
        {
            throw new DomainException("Едно от избраните права не съществува.");
        }

        return ids;
    }

    private static async Task<object> SnapshotAsync(IWarehouseDbContext context, Role role, CancellationToken cancellationToken)
    {
        long[] ids = role.Permissions.Select(p => p.PermissionId).ToArray();
        List<string> codes = await context.Permissions.AsNoTracking().Where(p => ids.Contains(p.Id)).OrderBy(p => p.Code).Select(p => p.Code)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new { role.Name, role.Description, role.GrantsAllWarehouses, Permissions = codes };
    }

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
}
