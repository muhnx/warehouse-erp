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
using Warehouse.Application.Security;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Security;
using Warehouse.Domain.Warehousing;
using static Warehouse.Domain.Security.PermissionCatalog;
using WarehouseEntity = Warehouse.Domain.Warehousing.Warehouse;

namespace Warehouse.Application.Warehousing;

internal sealed class WarehouseService : IWarehouseService
{
    private const string WarehouseEntityType = "Склад";
    private const string LocationEntityType = "Складово място";

    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly IPermissionService _permissions;
    private readonly IAuditWriter _audit;

    public WarehouseService(IWarehouseDbContextFactory contextFactory, IPermissionService permissions, IAuditWriter audit)
    {
        _contextFactory = contextFactory;
        _permissions = permissions;
        _audit = audit;
    }

    public async Task<IReadOnlyList<WarehouseDto>> GetWarehousesAsync(bool includeInactive, CancellationToken cancellationToken = default)
    {
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Warehouses, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        List<WarehouseDto> all = await context.Warehouses.AsNoTracking()
            .Where(w => includeInactive || w.IsActive)
            .OrderBy(w => w.Code)
            .Select(w => new WarehouseDto(w.Id, w.Code, w.Name, w.Address, w.ResponsiblePerson, w.IsActive, w.Version))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return all.Where(w => access.CanAccessWarehouse(w.Id)).ToList();
    }

    public async Task<string> SuggestWarehouseCodeAsync(CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Warehouses, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        return await NextWarehouseCodeAsync(context, cancellationToken).ConfigureAwait(false);
    }

    public async Task<long> CreateWarehouseAsync(WarehouseEditModel model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        await _permissions.EnsureAsync(Code(Resources.Warehouses, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);

        // Празен код = следващият автоматичен код (напр. SKL-03).
        bool autoCode = AutoCodes.IsAuto(model.Code);
        string code = autoCode ? await NextWarehouseCodeAsync(context, cancellationToken).ConfigureAwait(false) : model.Code;
        var warehouse = new WarehouseEntity(code, model.Name, model.Address, model.ResponsiblePerson);
        string normalized = warehouse.NormalizedCode;
        if (await context.Warehouses.AnyAsync(w => w.NormalizedCode == normalized, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException($"Вече има склад с код {warehouse.Code}.");
        }

        context.Warehouses.Add(warehouse);
        await AutoCodes.SaveNewAsync(
                context,
                autoCode,
                async () =>
                {
                    // Кодът на склада не се променя след създаване, затова при конфликт записът се създава наново.
                    context.Warehouses.Remove(warehouse);
                    warehouse = new WarehouseEntity(
                        await NextWarehouseCodeAsync(context, cancellationToken).ConfigureAwait(false), model.Name, model.Address, model.ResponsiblePerson);
                    context.Warehouses.Add(warehouse);
                },
                cancellationToken)
            .ConfigureAwait(false);
        await _audit.AddAsync(context, AuditActions.Create, WarehouseEntityType, Id(warehouse.Id), newValues: model with { Code = warehouse.Code },
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        return warehouse.Id;
    }

    public async Task UpdateWarehouseAsync(long warehouseId, long expectedVersion, WarehouseEditModel model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        await _permissions.EnsureAsync(Code(Resources.Warehouses, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await _permissions.EnsureWarehouseAsync(warehouseId, cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        WarehouseEntity warehouse = await LoadWarehouseAsync(context, warehouseId, expectedVersion, cancellationToken).ConfigureAwait(false);
        if (AutoCodes.IsAuto(model.Code))
        {
            model = model with { Code = warehouse.Code };
        }

        if (!string.Equals(Codes.Normalize(model.Code), warehouse.NormalizedCode, StringComparison.Ordinal))
        {
            throw new DomainException("Кодът на склада не може да се променя.");
        }

        var before = new WarehouseEditModel(warehouse.Code, warehouse.Name, warehouse.Address, warehouse.ResponsiblePerson);
        warehouse.Update(model.Name, model.Address, model.ResponsiblePerson);
        await _audit.AddAsync(context, AuditActions.Update, WarehouseEntityType, Id(warehouseId), before, model, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetWarehouseActiveAsync(long warehouseId, long expectedVersion, bool isActive, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Warehouses, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        WarehouseEntity warehouse = await LoadWarehouseAsync(context, warehouseId, expectedVersion, cancellationToken).ConfigureAwait(false);
        if (isActive)
        {
            warehouse.Activate();
        }
        else
        {
            bool hasStock = (await context.StockBalances.Where(b => b.WarehouseId == warehouseId).Select(b => b.Quantity)
                .ToListAsync(cancellationToken).ConfigureAwait(false)).Any(q => q != 0);
            bool openDocuments = await context.StockDocuments
                .AnyAsync(
                    d => (d.SourceWarehouseId == warehouseId || d.TargetWarehouseId == warehouseId)
                        && (d.Status == DocumentStatus.Draft || d.Status == DocumentStatus.Confirmed),
                    cancellationToken)
                .ConfigureAwait(false);
            warehouse.Deactivate(hasStock || openDocuments);
        }

        await _audit.AddAsync(context, isActive ? AuditActions.Activate : AuditActions.Deactivate, WarehouseEntityType, Id(warehouseId),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteWarehouseAsync(long warehouseId, long expectedVersion, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Warehouses, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        WarehouseEntity warehouse = await LoadWarehouseAsync(context, warehouseId, expectedVersion, cancellationToken).ConfigureAwait(false);
        if (warehouse.Code == WarehouseEntity.MainWarehouseCode)
        {
            throw new DomainException("Основният склад не може да бъде изтрит.");
        }

        string inUseMessage = $"Склад {warehouse.Code} „{warehouse.Name}“ вече има документи, движения или наличности и не може да бъде изтрит, " +
                              "за да се запази историята. Можете да го деактивирате.";
        bool used = await context.StockDocuments.AnyAsync(d => d.SourceWarehouseId == warehouseId || d.TargetWarehouseId == warehouseId, cancellationToken).ConfigureAwait(false)
                    || await context.StockMovements.AnyAsync(m => m.WarehouseId == warehouseId, cancellationToken).ConfigureAwait(false)
                    || await context.StockBalances.AnyAsync(b => b.WarehouseId == warehouseId, cancellationToken).ConfigureAwait(false)
                    || await context.CostLayers.AnyAsync(c => c.WarehouseId == warehouseId, cancellationToken).ConfigureAwait(false)
                    || await context.Reservations.AnyAsync(r => r.WarehouseId == warehouseId, cancellationToken).ConfigureAwait(false)
                    || await context.InventoryDocuments.AnyAsync(i => i.WarehouseId == warehouseId, cancellationToken).ConfigureAwait(false)
                    || await context.SerialNumbers.AnyAsync(n => n.CurrentWarehouseId == warehouseId, cancellationToken).ConfigureAwait(false);
        if (used)
        {
            throw new DomainException(inUseMessage);
        }

        // Местата на неизползван склад също нямат история. Достъпът на потребителите до склада се премахва изрично.
        List<StorageLocation> locations = await context.StorageLocations.Where(l => l.WarehouseId == warehouseId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        List<UserWarehouse> access = await context.UserWarehouses.Where(w => w.WarehouseId == warehouseId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        context.StorageLocations.RemoveRange(locations);
        context.UserWarehouses.RemoveRange(access);
        context.Warehouses.Remove(warehouse);
        await _audit.AddAsync(context, AuditActions.Delete, WarehouseEntityType, Id(warehouseId),
            oldValues: new { warehouse.Code, warehouse.Name, Locations = locations.Select(l => l.FullCode).Order(StringComparer.Ordinal).ToList() },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveDeletionAsync(inUseMessage, cancellationToken).ConfigureAwait(false);
        _permissions.Invalidate();
    }

    public async Task<IReadOnlyList<StorageLocationDto>> GetLocationsAsync(long warehouseId, bool includeInactive, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Warehouses, Operations.View), cancellationToken).ConfigureAwait(false);
        await _permissions.EnsureWarehouseAsync(warehouseId, cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        return await context.StorageLocations.AsNoTracking()
            .Where(l => l.WarehouseId == warehouseId && (includeInactive || l.IsActive))
            .OrderBy(l => l.FullCode)
            .Select(l => new StorageLocationDto(l.Id, l.WarehouseId, l.ParentId, l.Level, l.Code, l.FullCode, l.Name, l.IsActive, l.Version))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<string> SuggestLocationCodeAsync(long warehouseId, long? parentId, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Warehouses, Operations.View), cancellationToken).ConfigureAwait(false);
        await _permissions.EnsureWarehouseAsync(warehouseId, cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        LocationLevel level = LocationLevel.Zone;
        if (parentId is long parentKey)
        {
            LocationLevel parentLevel = await context.StorageLocations
                .Where(l => l.Id == parentKey && l.WarehouseId == warehouseId)
                .Select(l => l.Level)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            if (parentLevel == default || parentLevel == LocationLevel.Bin)
            {
                return string.Empty;
            }

            level = parentLevel + 1;
        }

        return await NextLocationCodeAsync(context, warehouseId, parentId, level, cancellationToken).ConfigureAwait(false);
    }

    public async Task<long> CreateLocationAsync(long warehouseId, long? parentId, string code, string? name, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Warehouses, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await _permissions.EnsureWarehouseAsync(warehouseId, cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        if (!await context.Warehouses.AnyAsync(w => w.Id == warehouseId && w.IsActive, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException("Складът не съществува или е неактивен.");
        }

        StorageLocation location;
        if (parentId is long parentKey)
        {
            StorageLocation parent = (await context.StorageLocations.FirstOrDefaultAsync(l => l.Id == parentKey, cancellationToken).ConfigureAwait(false))
                .OrNotFound("Родителското място не е намерено.");
            if (parent.WarehouseId != warehouseId)
            {
                throw new DomainException("Родителското място е в друг склад.");
            }

            if (AutoCodes.IsAuto(code))
            {
                code = await NextLocationCodeAsync(context, warehouseId, parent.Id, parent.Level + 1, cancellationToken).ConfigureAwait(false);
            }

            location = StorageLocation.CreateChild(parent, code, name);
        }
        else
        {
            if (AutoCodes.IsAuto(code))
            {
                code = await NextLocationCodeAsync(context, warehouseId, null, LocationLevel.Zone, cancellationToken).ConfigureAwait(false);
            }

            location = StorageLocation.CreateZone(warehouseId, code, name);
        }

        string fullCode = location.FullCode;
        if (await context.StorageLocations.AnyAsync(l => l.WarehouseId == warehouseId && l.FullCode == fullCode, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException($"Вече има складово място {fullCode} в този склад.");
        }

        context.StorageLocations.Add(location);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        await _audit.AddAsync(context, AuditActions.Create, LocationEntityType, Id(location.Id), newValues: new { warehouseId, location.FullCode, name },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        return location.Id;
    }

    public async Task RenameLocationAsync(long locationId, long expectedVersion, string? name, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Warehouses, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        StorageLocation location = await LoadLocationAsync(context, locationId, expectedVersion, cancellationToken).ConfigureAwait(false);
        string? before = location.Name;
        location.Rename(name);
        await _audit.AddAsync(context, AuditActions.Update, LocationEntityType, Id(locationId), new { Name = before }, new { Name = name },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetLocationActiveAsync(long locationId, long expectedVersion, bool isActive, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Warehouses, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        StorageLocation location = await LoadLocationAsync(context, locationId, expectedVersion, cancellationToken).ConfigureAwait(false);
        if (isActive)
        {
            location.Activate();
        }
        else
        {
            // Мястото и всички подчинени места не трябва да имат наличност.
            string prefix = location.FullCode + StorageLocation.Separator;
            List<long> subtree = await context.StorageLocations
                .Where(l => l.WarehouseId == location.WarehouseId && (l.Id == locationId || l.FullCode.StartsWith(prefix)))
                .Select(l => l.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            bool hasStock = (await context.StockBalances
                    .Where(b => b.LocationId != null && subtree.Contains(b.LocationId.Value))
                    .Select(b => b.Quantity)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .Any(q => q != 0);
            location.Deactivate(hasStock);
        }

        await _audit.AddAsync(context, isActive ? AuditActions.Activate : AuditActions.Deactivate, LocationEntityType, Id(locationId),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteLocationAsync(long locationId, long expectedVersion, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Warehouses, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        StorageLocation location = await LoadLocationAsync(context, locationId, expectedVersion, cancellationToken).ConfigureAwait(false);
        if (await context.StorageLocations.AnyAsync(l => l.ParentId == locationId, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException($"Мястото {location.FullCode} има подчинени места. Изтрийте първо тях.");
        }

        string inUseMessage = $"Мястото {location.FullCode} вече е използвано в документи, движения или наличности и не може да бъде изтрито, " +
                              "за да се запази историята. Можете да го деактивирате.";
        bool used = await context.StockDocumentLines.AnyAsync(l => l.SourceLocationId == locationId || l.TargetLocationId == locationId, cancellationToken).ConfigureAwait(false)
                    || await context.StockMovements.AnyAsync(m => m.LocationId == locationId, cancellationToken).ConfigureAwait(false)
                    || await context.StockBalances.AnyAsync(b => b.LocationId == locationId, cancellationToken).ConfigureAwait(false)
                    || await context.Reservations.AnyAsync(r => r.LocationId == locationId, cancellationToken).ConfigureAwait(false)
                    || await context.InventoryLines.AnyAsync(l => l.LocationId == locationId, cancellationToken).ConfigureAwait(false)
                    || await context.SerialNumbers.AnyAsync(n => n.CurrentLocationId == locationId, cancellationToken).ConfigureAwait(false);
        if (used)
        {
            throw new DomainException(inUseMessage);
        }

        context.StorageLocations.Remove(location);
        await _audit.AddAsync(context, AuditActions.Delete, LocationEntityType, Id(locationId),
            oldValues: new { location.WarehouseId, location.FullCode, location.Name }, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveDeletionAsync(inUseMessage, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<long>> GetAllowedUsersAsync(long warehouseId, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Warehouses, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        return await context.UserWarehouses.Where(w => w.WarehouseId == warehouseId).Select(w => w.UserId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetAllowedUsersAsync(long warehouseId, IReadOnlyCollection<long> userIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        await _permissions.EnsureAsync(Code(Resources.Users, Operations.Manage), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        if (!await context.Warehouses.AnyAsync(w => w.Id == warehouseId, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException("Складът не е намерен.");
        }

        List<User> users = await context.Users.Include(u => u.Warehouses).ToListAsync(cancellationToken).ConfigureAwait(false);
        var wanted = userIds.ToHashSet();
        foreach (long missing in wanted.Where(id => users.All(u => u.Id != id)))
        {
            throw new DomainException($"Потребител {missing} не съществува.");
        }

        List<long> before = users.Where(u => u.Warehouses.Any(w => w.WarehouseId == warehouseId)).Select(u => u.Id).ToList();
        foreach (User user in users)
        {
            if (wanted.Contains(user.Id))
            {
                user.AllowWarehouse(warehouseId);
            }
            else
            {
                user.DisallowWarehouse(warehouseId);
            }
        }

        await _audit.AddAsync(context, AuditActions.Update, WarehouseEntityType, Id(warehouseId), new { AllowedUsers = before },
            new { AllowedUsers = wanted.OrderBy(i => i).ToList() }, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        _permissions.Invalidate();
    }

    private static Task<string> NextWarehouseCodeAsync(IWarehouseDbContext context, CancellationToken cancellationToken) =>
        AutoCodes.NextAsync(context, CodeSeries.Warehouses, context.Warehouses.Select(w => w.NormalizedCode), cancellationToken);

    private static async Task<string> NextLocationCodeAsync(
        IWarehouseDbContext context, long warehouseId, long? parentId, LocationLevel level, CancellationToken cancellationToken)
    {
        List<string> siblings = await context.StorageLocations
            .Where(l => l.WarehouseId == warehouseId && l.ParentId == parentId)
            .Select(l => l.Code)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return AutoCodes.NextLocationCode(level, siblings);
    }

    private static async Task<WarehouseEntity> LoadWarehouseAsync(IWarehouseDbContext context, long warehouseId, long expectedVersion, CancellationToken cancellationToken)
    {
        WarehouseEntity warehouse = (await context.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Складът не е намерен.");
        context.ExpectVersion(warehouse, expectedVersion);
        return warehouse;
    }

    private async Task<StorageLocation> LoadLocationAsync(IWarehouseDbContext context, long locationId, long expectedVersion, CancellationToken cancellationToken)
    {
        StorageLocation location = (await context.StorageLocations.FirstOrDefaultAsync(l => l.Id == locationId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Складовото място не е намерено.");
        await _permissions.EnsureWarehouseAsync(location.WarehouseId, cancellationToken).ConfigureAwait(false);
        context.ExpectVersion(location, expectedVersion);
        return location;
    }

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
}
