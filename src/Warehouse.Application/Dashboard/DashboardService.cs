using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Security;
using Warehouse.Domain.Documents;
using Warehouse.Domain.Enums;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Application.Dashboard;

internal sealed class DashboardService : IDashboardService
{
    /// <summary>Партида се счита за изтичаща, ако срокът ѝ е до толкова дни напред.</summary>
    public const int ExpiryWarningDays = 30;

    /// <summary>Артикул е залежал, ако има наличност и не е изписван толкова дни.</summary>
    public const int SlowMovingDays = 90;

    private const int TopCount = 5;
    private const int RecentCount = 8;

    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly IPermissionService _permissions;
    private readonly TimeProvider _timeProvider;

    public DashboardService(IWarehouseDbContextFactory contextFactory, IPermissionService permissions, TimeProvider timeProvider)
    {
        _contextFactory = contextFactory;
        _permissions = permissions;
        _timeProvider = timeProvider;
    }

    public async Task<DashboardDto> GetAsync(CancellationToken cancellationToken = default)
    {
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Reports, Operations.View), cancellationToken).ConfigureAwait(false);
        bool canSeeCost = access.Has(Code(Resources.Reports, Operations.ViewCost));
        DateTimeOffset localNow = _timeProvider.GetLocalNow();
        DateOnly today = DateOnly.FromDateTime(localNow.DateTime);
        DateTime startOfDayUtc = new DateTimeOffset(localNow.Date, localNow.Offset).UtcDateTime;
        DateTime nowUtc = localNow.UtcDateTime;

        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        List<long> warehouseIds = await context.Warehouses.AsNoTracking()
            .Select(w => w.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        warehouseIds = warehouseIds.Where(access.CanAccessWarehouse).ToList();

        var products = await context.Products.AsNoTracking()
            .Where(p => p.IsActive)
            .Select(p => new { p.Id, p.Code, p.Name, p.MinQuantity })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // SQLite пази decimal като текст, затова сумите се смятат в паметта върху малкото колони, които са нужни.
        var balances = await context.StockBalances.AsNoTracking()
            .Where(b => warehouseIds.Contains(b.WarehouseId))
            .Select(b => new { b.ProductId, b.BatchId, b.Quantity, b.TotalCost, b.Status })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        Dictionary<long, decimal> quantityByProduct = balances
            .GroupBy(b => b.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(b => b.Quantity));
        Dictionary<long, decimal> availableByProduct = balances
            .Where(b => b.Status == StockStatus.Available)
            .GroupBy(b => b.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(b => b.Quantity));

        HashSet<long> batchesInStock = balances.Where(b => b.BatchId is not null && b.Quantity > 0).Select(b => b.BatchId!.Value).ToHashSet();
        var batchDates = await context.Batches.AsNoTracking()
            .Where(b => b.ExpiryDate != null)
            .Select(b => new { b.Id, b.ExpiryDate })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        DateOnly warningLimit = today.AddDays(ExpiryWarningDays);
        int expired = batchDates.Count(b => batchesInStock.Contains(b.Id) && b.ExpiryDate < today);
        int expiring = batchDates.Count(b => batchesInStock.Contains(b.Id) && b.ExpiryDate >= today && b.ExpiryDate <= warningLimit);

        int openDocuments = await context.StockDocuments.AsNoTracking()
            .Where(d => d.Status == DocumentStatus.Draft || d.Status == DocumentStatus.Confirmed)
            .Where(d => (d.SourceWarehouseId != null && warehouseIds.Contains(d.SourceWarehouseId.Value))
                || (d.TargetWarehouseId != null && warehouseIds.Contains(d.TargetWarehouseId.Value)))
            .CountAsync(cancellationToken)
            .ConfigureAwait(false);

        int movementsToday = await context.StockMovements.AsNoTracking()
            .Where(m => warehouseIds.Contains(m.WarehouseId) && m.MovementDateUtc >= startOfDayUtc)
            .Select(m => m.DocumentId)
            .Distinct()
            .CountAsync(cancellationToken)
            .ConfigureAwait(false);

        var recent = await context.StockDocuments.AsNoTracking()
            .Where(d => d.Status == DocumentStatus.Posted || d.Status == DocumentStatus.Reversed)
            .Where(d => (d.SourceWarehouseId != null && warehouseIds.Contains(d.SourceWarehouseId.Value))
                || (d.TargetWarehouseId != null && warehouseIds.Contains(d.TargetWarehouseId.Value)))
            .OrderByDescending(d => d.PostedAtUtc)
            .Take(RecentCount)
            .Select(d => new { d.Id, d.Number, d.Type, d.DocumentDate, d.Status, d.PostedAtUtc })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        DateTime activitySince = nowUtc.AddDays(-SlowMovingDays);
        var outMovements = await context.StockMovements.AsNoTracking()
            .Where(m => warehouseIds.Contains(m.WarehouseId) && m.Direction == MovementDirection.Out && m.MovementDateUtc >= activitySince)
            .Select(m => new { m.ProductId, m.Quantity, m.MovementDateUtc })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var lastMovement = await context.StockMovements.AsNoTracking()
            .Where(m => warehouseIds.Contains(m.WarehouseId))
            .GroupBy(m => m.ProductId)
            .Select(g => new { ProductId = g.Key, Last = g.Max(m => m.MovementDateUtc) })
            .ToDictionaryAsync(x => x.ProductId, x => x.Last, cancellationToken)
            .ConfigureAwait(false);

        var productById = products.ToDictionary(p => p.Id);
        DateTime topSince = nowUtc.AddDays(-30);
        List<ProductActivityDto> top = outMovements
            .Where(m => m.MovementDateUtc >= topSince && productById.ContainsKey(m.ProductId))
            .GroupBy(m => m.ProductId)
            .Select(g => new { ProductId = g.Key, Quantity = g.Sum(m => m.Quantity) })
            .OrderByDescending(x => x.Quantity)
            .Take(TopCount)
            .Select(x => new ProductActivityDto(x.ProductId, productById[x.ProductId].Code, productById[x.ProductId].Name, x.Quantity,
                lastMovement.TryGetValue(x.ProductId, out DateTime last) ? last : null))
            .ToList();

        HashSet<long> recentlyIssued = outMovements.Select(m => m.ProductId).ToHashSet();
        List<ProductActivityDto> slow = products
            .Where(p => quantityByProduct.GetValueOrDefault(p.Id) > 0 && !recentlyIssued.Contains(p.Id))
            .Select(p => new ProductActivityDto(p.Id, p.Code, p.Name, quantityByProduct[p.Id],
                lastMovement.TryGetValue(p.Id, out DateTime last) ? last : null))
            .OrderBy(p => p.LastMovementUtc ?? DateTime.MinValue)
            .Take(TopCount)
            .ToList();

        return new DashboardDto(
            products.Count,
            canSeeCost ? balances.Sum(b => b.TotalCost) : null,
            products.Count(p => p.MinQuantity > 0 && availableByProduct.GetValueOrDefault(p.Id) < p.MinQuantity),
            products.Count(p => quantityByProduct.GetValueOrDefault(p.Id) <= 0),
            expiring,
            expired,
            openDocuments,
            movementsToday,
            recent.Select(d => new RecentDocumentDto(d.Id, d.Number, DocumentTypeRules.For(d.Type).DisplayName, d.DocumentDate, d.Status, d.PostedAtUtc)).ToList(),
            top,
            slow,
            ExpiryWarningDays,
            SlowMovingDays);
    }
}
