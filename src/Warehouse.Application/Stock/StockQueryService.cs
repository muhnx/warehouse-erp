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
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Stock;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Application.Stock;

internal sealed class StockQueryService : IStockQueryService
{
    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly IPermissionService _permissions;
    private readonly IAuditWriter _audit;
    private readonly TimeProvider _timeProvider;

    public StockQueryService(IWarehouseDbContextFactory contextFactory, IPermissionService permissions, IAuditWriter audit, TimeProvider timeProvider)
    {
        _contextFactory = contextFactory;
        _permissions = permissions;
        _audit = audit;
        _timeProvider = timeProvider;
    }

    public async Task<IReadOnlyList<StockBalanceDto>> GetBalancesAsync(StockSearch search, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(search);
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Reports, Operations.View), cancellationToken).ConfigureAwait(false);
        bool showCost = access.Has(Code(Resources.Reports, Operations.ViewCost));

        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        IQueryable<StockBalance> query = context.StockBalances.AsNoTracking();
        if (search.WarehouseId is long warehouseId)
        {
            query = query.Where(b => b.WarehouseId == warehouseId);
        }

        if (search.ProductId is long productId)
        {
            query = query.Where(b => b.ProductId == productId);
        }

        if (search.LocationId is long locationId)
        {
            query = query.Where(b => b.LocationId == locationId);
        }

        if (search.BatchId is long batchId)
        {
            query = query.Where(b => b.BatchId == batchId);
        }

        if (search.Status is StockStatus status)
        {
            query = query.Where(b => b.Status == status);
        }

        var rows = await query
            .Select(b => new
            {
                Balance = b,
                WarehouseName = context.Warehouses.Where(w => w.Id == b.WarehouseId).Select(w => w.Name).First(),
                LocationCode = context.StorageLocations.Where(l => l.Id == b.LocationId).Select(l => l.FullCode).FirstOrDefault(),
                Product = context.Products.Where(p => p.Id == b.ProductId).Select(p => new { p.Code, p.Name }).First(),
                Batch = context.Batches.Where(x => x.Id == b.BatchId).Select(x => new { x.BatchNumber, x.ExpiryDate }).FirstOrDefault(),
                Serial = context.SerialNumbers.Where(s => s.Id == b.SerialNumberId).Select(s => s.Serial).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .Where(r => access.CanAccessWarehouse(r.Balance.WarehouseId))
            .Where(r => search.IncludeZero || r.Balance.Quantity != 0 || r.Balance.ReservedQuantity != 0)
            .OrderBy(r => r.Product.Code, StringComparer.Ordinal)
            .ThenBy(r => r.WarehouseName, StringComparer.Ordinal)
            .ThenBy(r => r.LocationCode, StringComparer.Ordinal)
            .Select(r => new StockBalanceDto(
                r.Balance.WarehouseId,
                r.WarehouseName,
                r.Balance.LocationId,
                r.LocationCode,
                r.Balance.ProductId,
                r.Product.Code,
                r.Product.Name,
                r.Balance.BatchId,
                r.Batch?.BatchNumber,
                r.Batch?.ExpiryDate,
                r.Balance.SerialNumberId,
                r.Serial,
                r.Balance.Status,
                r.Balance.Quantity,
                r.Balance.ReservedQuantity,
                r.Balance.AvailableQuantity,
                showCost ? r.Balance.TotalCost : null))
            .ToList();
    }

    public async Task<AllocationProposalDto> SuggestAllocationAsync(long warehouseId, long productId, decimal quantity, DateOnly documentDate, CancellationToken cancellationToken = default)
    {
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Products, Operations.View), cancellationToken).ConfigureAwait(false);
        await _permissions.EnsureWarehouseAsync(warehouseId, cancellationToken).ConfigureAwait(false);
        bool includeExpired = access.Has(Code(Resources.Stock, Operations.IssueExpired));

        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        Product product = (await context.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Артикулът не е намерен.");
        var rows = await context.StockBalances.AsNoTracking()
            .Where(b => b.WarehouseId == warehouseId && b.ProductId == productId && b.Status == StockStatus.Available)
            .Select(b => new
            {
                Balance = b,
                Batch = context.Batches.Where(x => x.Id == b.BatchId).Select(x => new { x.BatchNumber, x.ExpiryDate, x.ReceivedAtUtc }).FirstOrDefault(),
                LocationCode = context.StorageLocations.Where(l => l.Id == b.LocationId).Select(l => l.FullCode).FirstOrDefault(),
                Serial = context.SerialNumbers.Where(s => s.Id == b.SerialNumberId).Select(s => s.Serial).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<AllocationCandidate> candidates = rows
            .Select(r => new AllocationCandidate(r.Balance.Key, r.Balance.AvailableQuantity, r.Batch?.ExpiryDate, r.Batch?.ReceivedAtUtc, r.LocationCode))
            .ToList();
        AllocationResult result = StockAllocator.Allocate(candidates, quantity, documentDate, product.TracksExpiry, includeExpired);
        var byKey = rows.ToDictionary(r => r.Balance.Key);
        List<AllocationSuggestionDto> suggestions = result.Allocations
            .Select(a =>
            {
                var row = byKey[a.Key];
                return new AllocationSuggestionDto(a.Key.LocationId, row.LocationCode, a.Key.BatchId, row.Batch?.BatchNumber, a.ExpiryDate,
                    a.Key.SerialNumberId, row.Serial, a.Quantity);
            })
            .ToList();
        return new AllocationProposalDto(suggestions, result.Shortage);
    }

    public async Task<IReadOnlyList<StockMovementDto>> GetMovementsAsync(long productId, long? warehouseId, DateOnly? fromDate, DateOnly? toDate, CancellationToken cancellationToken = default)
    {
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Reports, Operations.View), cancellationToken).ConfigureAwait(false);
        bool showCost = access.Has(Code(Resources.Reports, Operations.ViewCost));
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        IQueryable<StockMovement> query = context.StockMovements.AsNoTracking().Where(m => m.ProductId == productId);
        if (warehouseId is long warehouse)
        {
            query = query.Where(m => m.WarehouseId == warehouse);
        }

        if (fromDate is DateOnly start)
        {
            query = query.Where(m => m.DocumentDate >= start);
        }

        if (toDate is DateOnly end)
        {
            query = query.Where(m => m.DocumentDate <= end);
        }

        var rows = await query
            .OrderBy(m => m.Id)
            .Select(m => new
            {
                Movement = m,
                Document = context.StockDocuments.Where(d => d.Id == m.DocumentId).Select(d => new { d.Number, d.Type }).First(),
                LocationCode = context.StorageLocations.Where(l => l.Id == m.LocationId).Select(l => l.FullCode).FirstOrDefault(),
                BatchNumber = context.Batches.Where(b => b.Id == m.BatchId).Select(b => b.BatchNumber).FirstOrDefault(),
                Serial = context.SerialNumbers.Where(s => s.Id == m.SerialNumberId).Select(s => s.Serial).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .Where(r => access.CanAccessWarehouse(r.Movement.WarehouseId))
            .Select(r => new StockMovementDto(
                r.Movement.Id,
                r.Movement.MovementDateUtc,
                r.Movement.DocumentDate,
                r.Movement.DocumentId,
                r.Document.Number,
                r.Document.Type,
                r.Movement.WarehouseId,
                r.LocationCode,
                r.BatchNumber,
                r.Serial,
                r.Movement.StockStatus,
                r.Movement.Direction,
                r.Movement.Quantity,
                showCost ? r.Movement.UnitCost : null,
                showCost ? r.Movement.InValue : null,
                showCost ? r.Movement.OutValue : null,
                r.Movement.BalanceQuantityAfter,
                showCost ? r.Movement.BalanceValueAfter : null))
            .ToList();
    }

    public async Task<IReadOnlyList<BatchDto>> GetBatchesAsync(long productId, CancellationToken cancellationToken = default)
    {
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Products, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        List<Batch> batches = await context.Batches.AsNoTracking().Where(b => b.ProductId == productId).ToListAsync(cancellationToken).ConfigureAwait(false);
        var quantities = await context.StockBalances.AsNoTracking()
            .Where(b => b.ProductId == productId && b.BatchId != null)
            .Select(b => new { BatchId = b.BatchId!.Value, b.WarehouseId, b.Quantity })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return batches
            .OrderBy(b => b.ExpiryDate ?? DateOnly.MaxValue)
            .ThenBy(b => b.ReceivedAtUtc)
            .Select(b => new BatchDto(b.Id, b.ProductId, b.BatchNumber, b.ExpiryDate, b.ProductionDate, b.ReceivedAtUtc,
                quantities.Where(q => q.BatchId == b.Id && access.CanAccessWarehouse(q.WarehouseId)).Sum(q => q.Quantity)))
            .ToList();
    }

    public async Task<IReadOnlyList<SerialNumberDto>> GetSerialNumbersAsync(long productId, bool inStockOnly, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        return await context.SerialNumbers.AsNoTracking()
            .Where(s => s.ProductId == productId && (!inStockOnly || s.Status == SerialNumberStatus.InStock))
            .OrderBy(s => s.Serial)
            .Select(s => new SerialNumberDto(s.Id, s.ProductId, s.Serial, s.Status, s.CurrentWarehouseId, s.CurrentLocationId,
                context.Batches.Where(b => b.Id == s.BatchId).Select(b => b.BatchNumber).FirstOrDefault()))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ReservationDto>> GetReservationsAsync(long? warehouseId, long? productId, bool activeOnly, CancellationToken cancellationToken = default)
    {
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Reservations, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        IQueryable<Reservation> query = context.Reservations.AsNoTracking();
        if (warehouseId is long warehouse)
        {
            query = query.Where(r => r.WarehouseId == warehouse);
        }

        if (productId is long product)
        {
            query = query.Where(r => r.ProductId == product);
        }

        if (activeOnly)
        {
            query = query.Where(r => r.Status == ReservationStatus.Active);
        }

        var rows = await query
            .OrderByDescending(r => r.Id)
            .Select(r => new
            {
                Reservation = r,
                ProductCode = context.Products.Where(p => p.Id == r.ProductId).Select(p => p.Code).First(),
                Customer = context.BusinessPartners.Where(p => p.Id == r.CustomerId).Select(p => p.Name).FirstOrDefault(),
                Number = context.StockDocuments.Where(d => d.Id == r.SourceDocumentId).Select(d => d.Number).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows
            .Where(r => access.CanAccessWarehouse(r.Reservation.WarehouseId))
            .Select(r => new ReservationDto(r.Reservation.Id, r.Reservation.WarehouseId, r.Reservation.ProductId, r.ProductCode, r.Customer, r.Number,
                r.Reservation.Quantity, r.Reservation.FulfilledQuantity, r.Reservation.OpenQuantity, r.Reservation.Status, r.Reservation.ExpiresAtUtc))
            .ToList();
    }

    public async Task<int> ExpireReservationsAsync(CancellationToken cancellationToken = default)
    {
        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        List<Reservation> due = (await context.Reservations
                .Where(r => r.Status == ReservationStatus.Active && r.ExpiresAtUtc != null)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .Where(r => r.ExpiresAtUtc <= nowUtc)
            .ToList();

        foreach (Reservation reservation in due)
        {
            decimal released = reservation.ExpireIfDue(nowUtc);
            if (released <= 0)
            {
                continue;
            }

            StockBalance? balance = await context.StockBalances
                .FirstOrDefaultAsync(
                    b => b.WarehouseId == reservation.WarehouseId && b.ProductId == reservation.ProductId && b.LocationId == reservation.LocationId
                        && b.BatchId == reservation.BatchId && b.SerialNumberId == reservation.SerialNumberId && b.Status == StockStatus.Available,
                    cancellationToken)
                .ConfigureAwait(false);
            balance?.ReleaseReservation(Math.Min(released, balance.ReservedQuantity));
            await _audit.AddAsync(context, AuditActions.ReservationExpire, "Резервация", reservation.Id.ToString(CultureInfo.InvariantCulture),
                newValues: new { released }, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return due.Count;
    }
}
