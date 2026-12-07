using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Common;

namespace Warehouse.Application.Security;

internal sealed class PermissionService : IPermissionService
{
    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly ICurrentUserContext _currentUser;
    private readonly Lock _sync = new();
    private UserAccess? _cached;

    public PermissionService(IWarehouseDbContextFactory contextFactory, ICurrentUserContext currentUser)
    {
        _contextFactory = contextFactory;
        _currentUser = currentUser;
    }

    public async Task<UserAccess> GetAccessAsync(CancellationToken cancellationToken = default)
    {
        long userId = _currentUser.UserId ?? throw new AccessDeniedException("Не сте влезли в системата.");
        lock (_sync)
        {
            if (_cached is not null && _cached.UserId == userId)
            {
                return _cached;
            }
        }

        UserAccess access = await LoadAsync(userId, cancellationToken).ConfigureAwait(false);
        lock (_sync)
        {
            _cached = access;
        }

        return access;
    }

    public async Task<UserAccess> EnsureAsync(string permissionCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(permissionCode);
        UserAccess access = await GetAccessAsync(cancellationToken).ConfigureAwait(false);
        if (!access.Has(permissionCode))
        {
            throw new AccessDeniedException($"Нямате право за тази операция ({permissionCode}).");
        }

        return access;
    }

    public async Task EnsureWarehouseAsync(long warehouseId, CancellationToken cancellationToken = default)
    {
        UserAccess access = await GetAccessAsync(cancellationToken).ConfigureAwait(false);
        if (!access.CanAccessWarehouse(warehouseId))
        {
            throw new AccessDeniedException("Нямате достъп до този склад.");
        }
    }

    public void Invalidate()
    {
        lock (_sync)
        {
            _cached = null;
        }
    }

    private async Task<UserAccess> LoadAsync(long userId, CancellationToken cancellationToken)
    {
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        var user = await context.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.UserName, u.IsActive, u.AllowNegativeStock })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (user is null || !user.IsActive)
        {
            throw new AccessDeniedException("Потребителят не съществува или е деактивиран.");
        }

        List<long> roleIds = await context.UserRoles
            .Where(r => r.UserId == userId)
            .Select(r => r.RoleId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<string> permissions = await context.RolePermissions
            .Where(rp => roleIds.Contains(rp.RoleId))
            .Join(context.Permissions, rp => rp.PermissionId, p => p.Id, (_, p) => p.Code)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        bool allWarehouses = await context.Roles
            .AnyAsync(r => roleIds.Contains(r.Id) && r.GrantsAllWarehouses, cancellationToken)
            .ConfigureAwait(false);

        List<long> warehouseIds = await context.UserWarehouses
            .Where(w => w.UserId == userId)
            .Select(w => w.WarehouseId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new UserAccess(
            userId,
            user.UserName,
            permissions.ToHashSet(StringComparer.Ordinal),
            allWarehouses,
            warehouseIds.ToHashSet(),
            user.AllowNegativeStock);
    }
}
