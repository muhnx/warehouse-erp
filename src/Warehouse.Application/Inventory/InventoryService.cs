using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Audit;
using Warehouse.Application.Common;
using Warehouse.Application.Documents;
using Warehouse.Application.Posting;
using Warehouse.Application.Security;
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Common;
using Warehouse.Domain.Documents;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Inventory;
using Warehouse.Domain.Stock;
using Warehouse.Domain.Warehousing;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Application.Inventory;

internal sealed class InventoryService : IInventoryService
{
    private const string EntityType = "Инвентаризация";

    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly IPermissionService _permissions;
    private readonly IAuditWriter _audit;
    private readonly DocumentService _documents;
    private readonly StockPostingService _posting;
    private readonly TimeProvider _timeProvider;

    public InventoryService(
        IWarehouseDbContextFactory contextFactory,
        IPermissionService permissions,
        IAuditWriter audit,
        DocumentService documents,
        StockPostingService posting,
        TimeProvider timeProvider)
    {
        _contextFactory = contextFactory;
        _permissions = permissions;
        _audit = audit;
        _documents = documents;
        _posting = posting;
        _timeProvider = timeProvider;
    }

    public async Task<long> CreateAsync(InventoryCreateModel model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Inventory, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await _permissions.EnsureWarehouseAsync(model.WarehouseId, cancellationToken).ConfigureAwait(false);
        ValidateScope(model.ScopeType, model.Scope);

        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (!await context.Warehouses.AnyAsync(w => w.Id == model.WarehouseId && w.IsActive, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException("Складът не съществува или е неактивен.");
        }

        var document = new StockDocument(DocumentType.Inventory, model.DocumentDate, model.WarehouseId, null, null, access.UserId);
        document.UpdateHeader(model.DocumentDate, model.WarehouseId, null, null, null, null, model.Notes);
        context.StockDocuments.Add(document);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);

        var inventory = new InventoryDocument(document.Id, model.WarehouseId, model.ScopeType, JsonSerializer.Serialize(model.Scope), model.IsBlindCount);
        context.InventoryDocuments.Add(inventory);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        await _audit.AddAsync(context, AuditActions.Create, EntityType, Id(inventory.Id), newValues: model, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return inventory.Id;
    }

    public async Task<IReadOnlyList<InventoryListItemDto>> SearchAsync(long? warehouseId, bool includeFinished, CancellationToken cancellationToken = default)
    {
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Inventory, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        IQueryable<InventoryDocument> query = context.InventoryDocuments.AsNoTracking();
        if (warehouseId is long warehouse)
        {
            query = query.Where(i => i.WarehouseId == warehouse);
        }

        if (!includeFinished)
        {
            query = query.Where(i => i.Stage != InventoryStage.Closed && i.Stage != InventoryStage.Cancelled);
        }

        var rows = await query
            .Join(context.StockDocuments, i => i.StockDocumentId, d => d.Id, (i, d) => new { Inventory = i, d.Number, d.DocumentDate })
            .Join(context.Warehouses, x => x.Inventory.WarehouseId, w => w.Id, (x, w) => new
            {
                x.Inventory.Id,
                x.Number,
                x.DocumentDate,
                x.Inventory.WarehouseId,
                WarehouseName = w.Name,
                x.Inventory.ScopeType,
                x.Inventory.Stage,
                x.Inventory.IsBlindCount,
                LineCount = x.Inventory.Lines.Count,
            })
            .OrderByDescending(x => x.Id)
            .Take(500)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .Where(r => access.CanAccessWarehouse(r.WarehouseId))
            .Select(r => new InventoryListItemDto(r.Id, r.Number, r.DocumentDate, r.WarehouseId, r.WarehouseName, r.ScopeType, r.Stage, r.IsBlindCount, r.LineCount))
            .ToList();
    }

    public async Task<InventoryDto> GetAsync(long inventoryId, CancellationToken cancellationToken = default)
    {
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Inventory, Operations.View), cancellationToken).ConfigureAwait(false);
        bool canSeeBook = access.Has(Code(Resources.Inventory, Operations.Approve));
        bool canSeeValue = access.Has(Code(Resources.Reports, Operations.ViewCost));

        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        InventoryDocument inventory = (await context.InventoryDocuments.AsNoTracking().Include(i => i.Lines)
                .FirstOrDefaultAsync(i => i.Id == inventoryId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Инвентаризацията не е намерена.");
        await _permissions.EnsureWarehouseAsync(inventory.WarehouseId, cancellationToken).ConfigureAwait(false);
        bool hideBook = inventory.IsBlindCount && !canSeeBook;
        string? number = await context.StockDocuments.Where(d => d.Id == inventory.StockDocumentId).Select(d => d.Number)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);

        List<long> productIds = inventory.Lines.Select(l => l.ProductId).Distinct().ToList();
        Dictionary<long, (string Code, string Name)> products = (await context.Products.AsNoTracking().Where(p => productIds.Contains(p.Id))
                .Select(p => new { p.Id, p.Code, p.Name }).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToDictionary(p => p.Id, p => (p.Code, p.Name));
        Dictionary<long, string> locations = await context.StorageLocations.AsNoTracking().Where(l => l.WarehouseId == inventory.WarehouseId)
            .ToDictionaryAsync(l => l.Id, l => l.FullCode, cancellationToken).ConfigureAwait(false);
        Dictionary<long, string> batches = await context.Batches.AsNoTracking().Where(b => productIds.Contains(b.ProductId))
            .ToDictionaryAsync(b => b.Id, b => b.BatchNumber, cancellationToken).ConfigureAwait(false);
        Dictionary<long, string> serials = await context.SerialNumbers.AsNoTracking().Where(s => productIds.Contains(s.ProductId))
            .ToDictionaryAsync(s => s.Id, s => s.Serial, cancellationToken).ConfigureAwait(false);

        List<InventoryLineDto> lines = inventory.Lines
            .OrderBy(l => l.LocationId is long loc ? locations[loc] : string.Empty, StringComparer.Ordinal)
            .ThenBy(l => products[l.ProductId].Code, StringComparer.Ordinal)
            .Select(l => new InventoryLineDto(
                l.Id,
                l.ProductId,
                products[l.ProductId].Code,
                products[l.ProductId].Name,
                l.LocationId is long loc ? locations[loc] : null,
                l.BatchId is long b ? batches[b] : null,
                l.SerialNumberId is long s ? serials[s] : null,
                hideBook ? null : l.BookQuantity,
                l.CountedQuantity,
                l.RecountQuantity,
                l.FinalQuantity,
                hideBook ? null : l.Difference,
                hideBook || !canSeeValue ? null : l.DifferenceValue))
            .ToList();

        return new InventoryDto(inventory.Id, inventory.StockDocumentId, number, inventory.WarehouseId, inventory.ScopeType, inventory.Stage,
            inventory.IsBlindCount, inventory.SnapshotAtUtc, inventory.Version, lines);
    }

    public async Task FreezeAsync(long inventoryId, long expectedVersion, CancellationToken cancellationToken = default)
    {
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Inventory, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        InventoryDocument inventory = await LoadAsync(context, inventoryId, expectedVersion, cancellationToken).ConfigureAwait(false);
        StockDocument document = await context.StockDocuments.Include(d => d.Lines)
            .SingleAsync(d => d.Id == inventory.StockDocumentId, cancellationToken).ConfigureAwait(false);

        List<InventorySnapshotItem> snapshot = await BuildSnapshotAsync(context, inventory, cancellationToken).ConfigureAwait(false);
        inventory.Freeze(snapshot, _timeProvider.GetUtcNow().UtcDateTime);

        // Инвентаризацията получава номер при замразяването.
        await _documents.ConfirmLoadedAsync(context, document, access.UserId, cancellationToken).ConfigureAwait(false);
        await _audit.AddAsync(context, AuditActions.InventoryFreeze, EntityType, Id(inventoryId), newValues: new { Lines = snapshot.Count },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RecordCountAsync(long inventoryId, long lineId, decimal quantity, CancellationToken cancellationToken = default)
    {
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Inventory, Operations.Count), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        InventoryDocument inventory = await LoadWithLinesAsync(context, inventoryId, cancellationToken).ConfigureAwait(false);
        InventoryLine line = inventory.Lines.FirstOrDefault(l => l.Id == lineId) ?? throw new DomainException("Редът на инвентаризацията не е намерен.");
        int decimals = await BaseDecimalsAsync(context, line.ProductId, cancellationToken).ConfigureAwait(false);
        if (decimal.Round(quantity, decimals) != quantity)
        {
            throw new DomainException($"Количеството трябва да е с най-много {decimals} знака след десетичната запетая.");
        }

        inventory.RecordCount(lineId, quantity, access.UserId, _timeProvider.GetUtcNow().UtcDateTime);
        context.MarkChanged(inventory, _timeProvider.GetUtcNow().UtcDateTime, access.UserId);
        await _audit.AddAsync(context, AuditActions.InventoryCount, EntityType, Id(inventoryId), newValues: new { lineId, quantity },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<long> AddUnexpectedItemAsync(long inventoryId, long productId, long? locationId, long? batchId, long? serialNumberId, CancellationToken cancellationToken = default)
    {
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Inventory, Operations.Count), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        InventoryDocument inventory = await LoadWithLinesAsync(context, inventoryId, cancellationToken).ConfigureAwait(false);
        Product product = (await context.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Артикулът не е намерен.");
        if (product.TracksBatches && batchId is null)
        {
            throw new DomainException($"Артикулът {product.Code} се проследява по партиди. Изберете партида.");
        }

        if (product.TracksSerialNumbers && serialNumberId is null)
        {
            throw new DomainException($"Артикулът {product.Code} се проследява по серийни номера. Изберете сериен номер.");
        }

        if (locationId is long location
            && !await context.StorageLocations.AnyAsync(l => l.Id == location && l.WarehouseId == inventory.WarehouseId, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException("Складовото място не е в склада на инвентаризацията.");
        }

        InventoryLine line = inventory.AddUnexpectedItem(productId, locationId, batchId, serialNumberId);
        context.MarkChanged(inventory, _timeProvider.GetUtcNow().UtcDateTime, access.UserId);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        return line.Id;
    }

    public async Task FinishCountingAsync(long inventoryId, long expectedVersion, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Inventory, Operations.Count), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        InventoryDocument inventory = await LoadAsync(context, inventoryId, expectedVersion, cancellationToken, includeLines: true).ConfigureAwait(false);
        inventory.FinishCounting();
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RequestRecountAsync(long inventoryId, long expectedVersion, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Inventory, Operations.Approve), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        InventoryDocument inventory = await LoadAsync(context, inventoryId, expectedVersion, cancellationToken).ConfigureAwait(false);
        inventory.RequestRecount();
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<InventoryApprovalResult> ApproveAsync(long inventoryId, long expectedVersion, CancellationToken cancellationToken = default)
    {
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Inventory, Operations.Approve), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        InventoryDocument inventory = await LoadAsync(context, inventoryId, expectedVersion, cancellationToken, includeLines: true).ConfigureAwait(false);
        StockDocument inventoryDocument = await context.StockDocuments.Include(d => d.Lines)
            .SingleAsync(d => d.Id == inventory.StockDocumentId, cancellationToken).ConfigureAwait(false);
        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        inventory.Approve(access.UserId, nowUtc);

        List<InventoryLine> differences = inventory.Lines.Where(l => l.Difference is decimal d && d != 0).ToList();
        var numbers = new List<string>();
        decimal shortage = differences.Where(l => l.Difference < 0).Sum(l => -(l.DifferenceValue ?? 0m));
        decimal surplus = differences.Where(l => l.Difference > 0).Sum(l => l.DifferenceValue ?? 0m);

        if (differences.Count > 0)
        {
            StockDocument correction = await BuildCorrectionAsync(context, inventory, inventoryDocument, differences, access.UserId, cancellationToken)
                .ConfigureAwait(false);
            await _documents.ConfirmLoadedAsync(context, correction, access.UserId, cancellationToken).ConfigureAwait(false);
            await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
            await _posting.PostLoadedAsync(context, correction, access, bypassInventoryLock: true, cancellationToken).ConfigureAwait(false);
            numbers.Add(correction.Number!);
        }

        inventory.Close();
        inventoryDocument.MarkPosted(nowUtc, access.UserId);
        await _audit.AddAsync(context, AuditActions.InventoryApprove, EntityType, Id(inventoryId),
            newValues: new { inventoryDocument.Number, Corrections = numbers, shortage, surplus }, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new InventoryApprovalResult(numbers, shortage, surplus);
    }

    public async Task CancelAsync(long inventoryId, long expectedVersion, string reason, CancellationToken cancellationToken = default)
    {
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Inventory, Operations.Approve), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        InventoryDocument inventory = await LoadAsync(context, inventoryId, expectedVersion, cancellationToken).ConfigureAwait(false);
        StockDocument document = await context.StockDocuments.SingleAsync(d => d.Id == inventory.StockDocumentId, cancellationToken).ConfigureAwait(false);
        inventory.Cancel();
        document.Cancel(reason, _timeProvider.GetUtcNow().UtcDateTime, access.UserId);
        await _audit.AddAsync(context, AuditActions.Cancel, EntityType, Id(inventoryId), reason: reason, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void ValidateScope(InventoryScopeType type, InventoryScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        switch (type)
        {
            case InventoryScopeType.Zone when scope.ZoneLocationId is null:
                throw new DomainException("Изберете зона.");
            case InventoryScopeType.Category when scope.CategoryId is null:
                throw new DomainException("Изберете категория.");
            case InventoryScopeType.Products when scope.ProductIds is null || scope.ProductIds.Count == 0:
                throw new DomainException("Изберете поне един артикул.");
        }
    }

    /// <summary>Наличната стока (статус „налична“) в обхвата, по място, партида и сериен номер, със средната ѝ себестойност.</summary>
    private static async Task<List<InventorySnapshotItem>> BuildSnapshotAsync(IWarehouseDbContext context, InventoryDocument inventory, CancellationToken cancellationToken)
    {
        InventoryScope scope = JsonSerializer.Deserialize<InventoryScope>(inventory.ScopeJson) ?? new InventoryScope();
        IQueryable<StockBalance> query = context.StockBalances.AsNoTracking()
            .Where(b => b.WarehouseId == inventory.WarehouseId && b.Status == StockStatus.Available);

        switch (inventory.ScopeType)
        {
            case InventoryScopeType.Zone:
                StorageLocation zone = (await context.StorageLocations.AsNoTracking()
                        .FirstOrDefaultAsync(l => l.Id == scope.ZoneLocationId && l.WarehouseId == inventory.WarehouseId, cancellationToken).ConfigureAwait(false))
                    .OrNotFound("Зоната не е намерена в склада.");
                string prefix = zone.FullCode + StorageLocation.Separator;
                List<long> locationIds = await context.StorageLocations
                    .Where(l => l.WarehouseId == inventory.WarehouseId && (l.Id == zone.Id || l.FullCode.StartsWith(prefix)))
                    .Select(l => l.Id)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                query = query.Where(b => b.LocationId != null && locationIds.Contains(b.LocationId.Value));
                break;

            case InventoryScopeType.Category:
                Dictionary<long, long?> parents = await context.ProductCategories.ToDictionaryAsync(c => c.Id, c => c.ParentId, cancellationToken)
                    .ConfigureAwait(false);
                HashSet<long> categories = Descendants(scope.CategoryId!.Value, parents);
                List<long> categoryProducts = await context.Products
                    .Where(p => p.CategoryId != null && categories.Contains(p.CategoryId.Value))
                    .Select(p => p.Id)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                query = query.Where(b => categoryProducts.Contains(b.ProductId));
                break;

            case InventoryScopeType.Products:
                List<long> productIds = scope.ProductIds!.ToList();
                query = query.Where(b => productIds.Contains(b.ProductId));
                break;
        }

        List<StockBalance> balances = await query.ToListAsync(cancellationToken).ConfigureAwait(false);
        return balances
            .Where(b => b.Quantity != 0)
            .Select(b => new InventorySnapshotItem(
                b.ProductId,
                b.LocationId,
                b.BatchId,
                b.SerialNumberId,
                b.Quantity,
                b.Quantity > 0 && b.TotalCost > 0 ? DecimalPrecision.UnitCost(b.TotalCost / b.Quantity) : 0m))
            .ToList();
    }

    private static HashSet<long> Descendants(long rootId, Dictionary<long, long?> parents)
    {
        var result = new HashSet<long> { rootId };
        bool added = true;
        while (added)
        {
            added = false;
            foreach ((long id, long? parent) in parents)
            {
                if (parent is long p && result.Contains(p) && result.Add(id))
                {
                    added = true;
                }
            }
        }

        return result;
    }

    /// <summary>Корекция с ред за всяка разлика: излишък увеличава, липса намалява наличността.</summary>
    private static async Task<StockDocument> BuildCorrectionAsync(
        IWarehouseDbContext context, InventoryDocument inventory, StockDocument inventoryDocument, List<InventoryLine> differences, long userId, CancellationToken cancellationToken)
    {
        var correction = new StockDocument(DocumentType.StockCorrection, inventoryDocument.DocumentDate, inventory.WarehouseId, null, null, userId);
        correction.UpdateHeader(inventoryDocument.DocumentDate, inventory.WarehouseId, null, null, null, null,
            $"Корекция по инвентаризация {inventoryDocument.Number}");
        correction.SetReference(inventoryDocument.Id);

        List<long> productIds = differences.Select(l => l.ProductId).Distinct().ToList();
        Dictionary<long, Product> products = await context.Products.AsNoTracking().Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken).ConfigureAwait(false);
        Dictionary<long, int> decimals = await context.UnitsOfMeasure.AsNoTracking()
            .ToDictionaryAsync(u => u.Id, u => u.DecimalPlaces, cancellationToken).ConfigureAwait(false);
        List<long> batchIds = differences.Where(l => l.BatchId is not null).Select(l => l.BatchId!.Value).ToList();
        Dictionary<long, Batch> batches = await context.Batches.AsNoTracking().Where(b => batchIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, cancellationToken).ConfigureAwait(false);
        List<long> serialIds = differences.Where(l => l.SerialNumberId is not null).Select(l => l.SerialNumberId!.Value).ToList();
        Dictionary<long, string> serials = await context.SerialNumbers.AsNoTracking().Where(s => serialIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Serial, cancellationToken).ConfigureAwait(false);

        foreach (InventoryLine line in differences)
        {
            Product product = products[line.ProductId];
            decimal difference = line.Difference!.Value;
            bool surplus = difference > 0;
            Batch? batch = line.BatchId is long b ? batches[b] : null;
            correction.AddLine(product, decimals[product.BaseUnitId], new StockDocumentLineData
            {
                ProductId = product.Id,
                Quantity = Math.Abs(difference),
                UnitId = product.BaseUnitId,
                UnitPrice = surplus ? line.BookUnitCost : 0m,
                BatchId = line.BatchId,
                BatchNumber = batch?.BatchNumber,
                ExpiryDate = batch?.ExpiryDate,
                SerialNumberId = line.SerialNumberId,
                Serial = line.SerialNumberId is long s ? serials[s] : null,
                SourceLocationId = surplus ? null : line.LocationId,
                TargetLocationId = surplus ? line.LocationId : null,
                Direction = surplus ? MovementDirection.In : MovementDirection.Out,
                Note = surplus ? "Излишък" : "Липса",
            });
        }

        context.StockDocuments.Add(correction);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        return correction;
    }

    private static async Task<int> BaseDecimalsAsync(IWarehouseDbContext context, long productId, CancellationToken cancellationToken) =>
        await context.Products.Where(p => p.Id == productId)
            .Join(context.UnitsOfMeasure, p => p.BaseUnitId, u => u.Id, (_, u) => u.DecimalPlaces)
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);

    private async Task<InventoryDocument> LoadAsync(IWarehouseDbContext context, long inventoryId, long expectedVersion, CancellationToken cancellationToken, bool includeLines = false)
    {
        IQueryable<InventoryDocument> query = context.InventoryDocuments;
        if (includeLines)
        {
            query = query.Include(i => i.Lines);
        }

        InventoryDocument inventory = (await query.FirstOrDefaultAsync(i => i.Id == inventoryId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Инвентаризацията не е намерена.");
        await _permissions.EnsureWarehouseAsync(inventory.WarehouseId, cancellationToken).ConfigureAwait(false);
        context.ExpectVersion(inventory, expectedVersion);
        return inventory;
    }

    private async Task<InventoryDocument> LoadWithLinesAsync(IWarehouseDbContext context, long inventoryId, CancellationToken cancellationToken)
    {
        InventoryDocument inventory = (await context.InventoryDocuments.Include(i => i.Lines).ThenInclude(l => l.Counts)
                .FirstOrDefaultAsync(i => i.Id == inventoryId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Инвентаризацията не е намерена.");
        await _permissions.EnsureWarehouseAsync(inventory.WarehouseId, cancellationToken).ConfigureAwait(false);
        return inventory;
    }

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
}
