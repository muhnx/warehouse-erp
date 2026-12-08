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

/// <summary>
/// Управление на потребители: създаване с временна парола, роли, разрешени складове, активност,
/// нулиране на парола и отключване. Всяка промяна се записва в журнала.
/// </summary>
public interface IUserAdministrationService
{
    Task<IReadOnlyList<UserListItemDto>> GetUsersAsync(string? text, bool includeInactive, CancellationToken cancellationToken = default);

    Task<UserDetailsDto> GetAsync(long userId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RoleChoiceDto>> GetRoleChoicesAsync(CancellationToken cancellationToken = default);

    /// <summary>Всички складове (и неактивните) – за достъпа на потребителя по складове.</summary>
    Task<IReadOnlyList<WarehouseChoiceDto>> GetWarehouseChoicesAsync(CancellationToken cancellationToken = default);

    /// <summary>Създава потребител с временна парола, която трябва да смени при първия вход.</summary>
    Task<long> CreateAsync(UserEditModel model, string temporaryPassword, CancellationToken cancellationToken = default);

    Task UpdateAsync(long userId, long expectedVersion, UserEditModel model, CancellationToken cancellationToken = default);

    /// <summary>Задава нова временна парола и изисква смяна при следващия вход. Отключва потребителя.</summary>
    Task ResetPasswordAsync(long userId, string temporaryPassword, CancellationToken cancellationToken = default);

    Task UnlockAsync(long userId, CancellationToken cancellationToken = default);
}

internal sealed class UserAdministrationService : IUserAdministrationService
{
    private const string EntityType = "Потребител";

    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly IPermissionService _permissions;
    private readonly IAuditWriter _audit;
    private readonly IPasswordHasher _hasher;
    private readonly TimeProvider _timeProvider;

    public UserAdministrationService(
        IWarehouseDbContextFactory contextFactory,
        IPermissionService permissions,
        IAuditWriter audit,
        IPasswordHasher hasher,
        TimeProvider timeProvider)
    {
        _contextFactory = contextFactory;
        _permissions = permissions;
        _audit = audit;
        _hasher = hasher;
        _timeProvider = timeProvider;
    }

    public async Task<IReadOnlyList<UserListItemDto>> GetUsersAsync(string? text, bool includeInactive, CancellationToken cancellationToken = default)
    {
        await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        Dictionary<long, string> roleNames = await context.Roles.AsNoTracking().ToDictionaryAsync(r => r.Id, r => r.Name, cancellationToken).ConfigureAwait(false);
        List<User> users = await context.Users.AsNoTracking().Include(u => u.Roles)
            .Where(u => includeInactive || u.IsActive)
            .OrderBy(u => u.UserName)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        string? filter = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return users
            .Where(u => filter is null
                        || u.UserName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                        || u.FullName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                        || (u.Email?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false))
            .Select(u => new UserListItemDto(
                u.Id,
                u.UserName,
                u.FullName,
                u.Email,
                string.Join(", ", u.Roles.Select(r => roleNames.GetValueOrDefault(r.RoleId, "?")).Order(StringComparer.CurrentCulture)),
                u.IsActive,
                u.IsLockedOut(nowUtc),
                u.MustChangePassword,
                u.LastLoginUtc))
            .ToList();
    }

    public async Task<UserDetailsDto> GetAsync(long userId, CancellationToken cancellationToken = default)
    {
        await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        User user = (await context.Users.AsNoTracking().Include(u => u.Roles).Include(u => u.Warehouses)
                .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Потребителят не е намерен.");
        return new UserDetailsDto
        {
            Id = user.Id,
            Version = user.Version,
            UserName = user.UserName,
            FullName = user.FullName,
            Email = user.Email,
            IsActive = user.IsActive,
            IsLockedOut = user.IsLockedOut(_timeProvider.GetUtcNow().UtcDateTime),
            MustChangePassword = user.MustChangePassword,
            AllowNegativeStock = user.AllowNegativeStock,
            RoleIds = user.Roles.Select(r => r.RoleId).ToList(),
            WarehouseIds = user.Warehouses.Select(w => w.WarehouseId).ToList(),
            LastLoginUtc = user.LastLoginUtc,
            PasswordChangedAtUtc = user.PasswordChangedAtUtc,
            CreatedAtUtc = user.CreatedAtUtc,
            ModifiedAtUtc = user.ModifiedAtUtc,
        };
    }

    public async Task<IReadOnlyList<RoleChoiceDto>> GetRoleChoicesAsync(CancellationToken cancellationToken = default)
    {
        await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        return await context.Roles.AsNoTracking()
            .OrderByDescending(r => r.IsSystem).ThenBy(r => r.Id)
            .Select(r => new RoleChoiceDto(r.Id, r.Name, r.Description, r.GrantsAllWarehouses, r.IsSystem))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<WarehouseChoiceDto>> GetWarehouseChoicesAsync(CancellationToken cancellationToken = default)
    {
        await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        return await context.Warehouses.AsNoTracking()
            .OrderBy(w => w.Code)
            .Select(w => new WarehouseChoiceDto(w.Id, w.Code, w.Name, w.IsActive))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<long> CreateAsync(UserEditModel model, string temporaryPassword, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(temporaryPassword);
        await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        PasswordPolicy.Validate(temporaryPassword, model.UserName);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        await EnsureUserNameFreeAsync(context, model.UserName, null, cancellationToken).ConfigureAwait(false);
        await ValidateReferencesAsync(context, model, cancellationToken).ConfigureAwait(false);

        var user = new User(model.UserName, model.FullName, _hasher.Hash(temporaryPassword), mustChangePassword: true);
        user.UpdateDetails(model.FullName, model.Email);
        user.SetAllowNegativeStock(model.AllowNegativeStock);
        foreach (long roleId in model.RoleIds.Distinct())
        {
            user.AssignRole(roleId);
        }

        foreach (long warehouseId in model.WarehouseIds.Distinct())
        {
            user.AllowWarehouse(warehouseId);
        }

        if (!model.IsActive)
        {
            user.Deactivate(isLastActiveAdministrator: false);
        }

        context.Users.Add(user);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        await _audit.AddAsync(context, AuditActions.Create, EntityType, Id(user.Id),
            newValues: await SnapshotAsync(context, user, cancellationToken).ConfigureAwait(false), cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        return user.Id;
    }

    public async Task UpdateAsync(long userId, long expectedVersion, UserEditModel model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        UserAccess access = await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        User user = await LoadAsync(context, userId, cancellationToken).ConfigureAwait(false);
        context.ExpectVersion(user, expectedVersion);
        if (!string.Equals(user.UserName, model.UserName?.Trim(), StringComparison.Ordinal))
        {
            throw new DomainException("Потребителското име не може да се променя. Създайте нов потребител и деактивирайте стария.");
        }

        await ValidateReferencesAsync(context, model, cancellationToken).ConfigureAwait(false);
        object before = await SnapshotAsync(context, user, cancellationToken).ConfigureAwait(false);

        long administratorRoleId = await AdministratorRoleIdAsync(context, cancellationToken).ConfigureAwait(false);
        bool isLastAdministrator = await IsLastActiveAdministratorAsync(context, user, administratorRoleId, cancellationToken).ConfigureAwait(false);
        if (user.Id == access.UserId && !model.IsActive)
        {
            throw new DomainException("Не можете да деактивирате собствения си потребител.");
        }

        if (user.Id == access.UserId && user.Roles.Any(r => r.RoleId == administratorRoleId) && !model.RoleIds.Contains(administratorRoleId))
        {
            throw new DomainException("Не можете да премахнете собствената си роля „Администратор“. Помолете друг администратор.");
        }

        user.UpdateDetails(model.FullName, model.Email);
        user.SetAllowNegativeStock(model.AllowNegativeStock);
        foreach (UserRole role in user.Roles.Where(r => !model.RoleIds.Contains(r.RoleId)).ToList())
        {
            user.RemoveRole(role.RoleId, isLastAdministrator && role.RoleId == administratorRoleId);
        }

        foreach (long roleId in model.RoleIds.Distinct())
        {
            user.AssignRole(roleId);
        }

        foreach (UserWarehouse warehouse in user.Warehouses.Where(w => !model.WarehouseIds.Contains(w.WarehouseId)).ToList())
        {
            user.DisallowWarehouse(warehouse.WarehouseId);
        }

        foreach (long warehouseId in model.WarehouseIds.Distinct())
        {
            user.AllowWarehouse(warehouseId);
        }

        if (model.IsActive && !user.IsActive)
        {
            user.Activate();
        }
        else if (!model.IsActive && user.IsActive)
        {
            user.Deactivate(isLastAdministrator);
        }

        context.MarkChanged(user, _timeProvider.GetUtcNow().UtcDateTime, access.UserId);
        await _audit.AddAsync(context, AuditActions.Update, EntityType, Id(user.Id), before,
            await SnapshotAsync(context, user, cancellationToken).ConfigureAwait(false), cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        if (user.Id == access.UserId)
        {
            _permissions.Invalidate();
        }
    }

    public async Task ResetPasswordAsync(long userId, string temporaryPassword, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(temporaryPassword);
        UserAccess access = await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        User user = await LoadAsync(context, userId, cancellationToken).ConfigureAwait(false);
        if (user.Id == access.UserId)
        {
            throw new DomainException("Собствената си парола сменете от „Смяна на парола“ в основния прозорец.");
        }

        PasswordPolicy.Validate(temporaryPassword, user.UserName);
        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        user.ChangePassword(_hasher.Hash(temporaryPassword), isTemporary: true, nowUtc);
        user.Unlock();
        context.MarkChanged(user, nowUtc, access.UserId);
        await _audit.AddAsync(context, AuditActions.PasswordReset, EntityType, Id(user.Id),
            newValues: new { user.UserName, MustChangePassword = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UnlockAsync(long userId, CancellationToken cancellationToken = default)
    {
        UserAccess access = await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        User user = await LoadAsync(context, userId, cancellationToken).ConfigureAwait(false);
        var before = new { user.FailedLoginCount, user.LockoutEndUtc };
        user.Unlock();
        context.MarkChanged(user, _timeProvider.GetUtcNow().UtcDateTime, access.UserId);
        await _audit.AddAsync(context, AuditActions.Unlock, EntityType, Id(user.Id), before,
            new { user.UserName }, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    private Task<UserAccess> EnsureManageAsync(CancellationToken cancellationToken) =>
        _permissions.EnsureAsync(Code(Resources.Users, Operations.Manage), cancellationToken);

    private static async Task<User> LoadAsync(IWarehouseDbContext context, long userId, CancellationToken cancellationToken) =>
        (await context.Users.Include(u => u.Roles).Include(u => u.Warehouses).FirstOrDefaultAsync(u => u.Id == userId, cancellationToken).ConfigureAwait(false))
        .OrNotFound("Потребителят не е намерен.");

    private static async Task EnsureUserNameFreeAsync(IWarehouseDbContext context, string userName, long? exceptId, CancellationToken cancellationToken)
    {
        string normalized = Codes.Normalize(Guard.Required(userName, "Потребителско име", User.MaxUserNameLength));
        if (await context.Users.AnyAsync(u => u.NormalizedUserName == normalized && u.Id != exceptId, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException($"Потребителското име „{userName.Trim()}“ е заето.");
        }
    }

    private static async Task ValidateReferencesAsync(IWarehouseDbContext context, UserEditModel model, CancellationToken cancellationToken)
    {
        if (model.RoleIds.Count == 0)
        {
            throw new DomainException("Изберете поне една роля.");
        }

        long[] roleIds = model.RoleIds.Distinct().ToArray();
        if (await context.Roles.CountAsync(r => roleIds.Contains(r.Id), cancellationToken).ConfigureAwait(false) != roleIds.Length)
        {
            throw new DomainException("Една от избраните роли не съществува.");
        }

        long[] warehouseIds = model.WarehouseIds.Distinct().ToArray();
        if (await context.Warehouses.CountAsync(w => warehouseIds.Contains(w.Id), cancellationToken).ConfigureAwait(false) != warehouseIds.Length)
        {
            throw new DomainException("Един от избраните складове не съществува.");
        }
    }

    private static async Task<long> AdministratorRoleIdAsync(IWarehouseDbContext context, CancellationToken cancellationToken) =>
        await context.Roles.Where(r => r.IsSystem && r.Name == SystemRoles.Administrator).Select(r => r.Id)
            .SingleAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>Истина, ако потребителят е единственият активен администратор.</summary>
    internal static async Task<bool> IsLastActiveAdministratorAsync(IWarehouseDbContext context, User user, long administratorRoleId, CancellationToken cancellationToken)
    {
        if (!user.IsActive || user.Roles.All(r => r.RoleId != administratorRoleId))
        {
            return false;
        }

        int others = await context.Users
            .Where(u => u.Id != user.Id && u.IsActive && u.Roles.Any(r => r.RoleId == administratorRoleId))
            .CountAsync(cancellationToken).ConfigureAwait(false);
        return others == 0;
    }

    private static async Task<object> SnapshotAsync(IWarehouseDbContext context, User user, CancellationToken cancellationToken)
    {
        long[] roleIds = user.Roles.Select(r => r.RoleId).ToArray();
        long[] warehouseIds = user.Warehouses.Select(w => w.WarehouseId).ToArray();
        List<string> roles = await context.Roles.AsNoTracking().Where(r => roleIds.Contains(r.Id)).OrderBy(r => r.Name).Select(r => r.Name)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        List<string> warehouses = await context.Warehouses.AsNoTracking().Where(w => warehouseIds.Contains(w.Id)).OrderBy(w => w.Code).Select(w => w.Code)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new
        {
            user.UserName,
            user.FullName,
            user.Email,
            user.IsActive,
            user.AllowNegativeStock,
            Roles = roles,
            Warehouses = warehouses,
        };
    }

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
}
