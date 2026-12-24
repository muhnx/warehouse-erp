using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Inventory;
using Warehouse.Domain.Stock;

namespace Warehouse.Application.Posting;

/// <summary>
/// Наличности, остойностяване и движения в рамките на една транзакция на приключване.
/// След всяка промяна записва в контекста (без да приключва транзакцията), за да могат следващите заявки
/// да виждат актуалните количества и стойности.
/// </summary>
internal sealed class StockLedger
{
    private readonly IWarehouseDbContext _context;
    private readonly HashSet<(long WarehouseId, long ProductId)> _checkedInventoryLocks = new();

    public StockLedger(IWarehouseDbContext context, ValuationMethod method, DateTime nowUtc, bool allowNegative, bool bypassInventoryLock)
    {
        _context = context;
        Method = method;
        NowUtc = nowUtc;
        AllowNegative = allowNegative;
        BypassInventoryLock = bypassInventoryLock;
    }

    public ValuationMethod Method { get; }

    public DateTime NowUtc { get; }

    public bool AllowNegative { get; }

    public bool BypassInventoryLock { get; }

    /// <summary>Срок на новите резервации според настройката за валидност; null – без срок.</summary>
    public DateTime? ReservationExpiresAtUtc { get; init; }

    public async Task<StockBalance> GetOrCreateBalanceAsync(StockKey key, CancellationToken cancellationToken)
    {
        StockBalance? balance = await _context.StockBalances
            .FirstOrDefaultAsync(
                b => b.WarehouseId == key.WarehouseId
                    && b.LocationId == key.LocationId
                    && b.ProductId == key.ProductId
                    && b.BatchId == key.BatchId
                    && b.SerialNumberId == key.SerialNumberId
                    && b.Status == key.Status,
                cancellationToken)
            .ConfigureAwait(false);
        if (balance is null)
        {
            balance = new StockBalance(key);
            _context.StockBalances.Add(balance);
        }

        return balance;
    }

    /// <summary>Наличностите, от които може да се изпише по зададените измерения (празно измерение = всички).</summary>
    public async Task<List<StockBalance>> FindBalancesAsync(
        long warehouseId, long productId, StockStatus status, long? locationId, long? batchId, long? serialNumberId, CancellationToken cancellationToken)
    {
        IQueryable<StockBalance> query = _context.StockBalances
            .Where(b => b.WarehouseId == warehouseId && b.ProductId == productId && b.Status == status);
        if (locationId is long location)
        {
            query = query.Where(b => b.LocationId == location);
        }

        if (batchId is long batch)
        {
            query = query.Where(b => b.BatchId == batch);
        }

        if (serialNumberId is long serial)
        {
            query = query.Where(b => b.SerialNumberId == serial);
        }

        return await query.ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Инвентаризацията замразява наличността: движения по артикулите в обхвата ѝ се блокират до приключването ѝ.</summary>
    public async Task EnsureNotFrozenAsync(long warehouseId, long productId, CancellationToken cancellationToken)
    {
        if (BypassInventoryLock || !_checkedInventoryLocks.Add((warehouseId, productId)))
        {
            return;
        }

        string? number = await _context.InventoryDocuments
            .Where(i => i.WarehouseId == warehouseId
                && (i.Stage == InventoryStage.Counting || i.Stage == InventoryStage.Review || i.Stage == InventoryStage.Approved)
                && _context.InventoryLines.Any(l => l.InventoryDocumentId == i.Id && l.ProductId == productId))
            .Join(_context.StockDocuments, i => i.StockDocumentId, d => d.Id, (_, d) => d.Number ?? "чернова")
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (number is not null)
        {
            string? name = await _context.Products.Where(p => p.Id == productId).Select(p => p.Name).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            throw new DomainException($"Артикулът „{name}“ е в незавършена инвентаризация {number}. Движенията са блокирани до одобряването ѝ.");
        }
    }

    /// <summary>Текуща средна себестойност за артикул в склад; при липса на наличност – последната известна или покупната цена.</summary>
    public async Task<decimal> CurrentUnitCostAsync(long warehouseId, Product product, CancellationToken cancellationToken)
    {
        (decimal quantity, decimal value) = await TotalsAsync(warehouseId, product.Id, cancellationToken).ConfigureAwait(false);
        if (quantity > 0 && value >= 0)
        {
            return DecimalPrecision.UnitCost(value / quantity);
        }

        decimal? last = await _context.StockMovements
            .Where(m => m.WarehouseId == warehouseId && m.ProductId == product.Id)
            .OrderByDescending(m => m.Id)
            .Select(m => (decimal?)m.UnitCost)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return last ?? product.PurchasePrice;
    }

    /// <summary>
    /// Стойност на изход от конкретна наличност по избрания метод.
    /// Средна цена: round(Q × средна, 2); ако изходът изчерпва наличността, се взема цялата ѝ стойност.
    /// FIFO: изчерпване на най-старите слоеве; за количество над слоевете (разрешена отрицателна наличност) – текуща себестойност.
    /// </summary>
    public async Task<decimal> ValueOutAsync(StockBalance balance, decimal quantity, Product product, CancellationToken cancellationToken)
    {
        if (Method == ValuationMethod.Fifo)
        {
            return await ConsumeLayersAsync(balance.WarehouseId, product, quantity, cancellationToken).ConfigureAwait(false);
        }

        if (balance.Quantity == quantity && balance.TotalCost >= 0)
        {
            return balance.TotalCost;
        }

        decimal unitCost = await CurrentUnitCostAsync(balance.WarehouseId, product, cancellationToken).ConfigureAwait(false);
        decimal value = DecimalPrecision.Amount(quantity * unitCost);
        if (balance.Quantity >= quantity && balance.TotalCost >= 0)
        {
            value = Math.Min(value, balance.TotalCost);
        }

        return value;
    }

    /// <summary>Стойност при преместване в същия склад: пропорционална част от стойността на наличността, без промяна на слоевете.</summary>
    public static decimal ValueForInternalMove(StockBalance balance, decimal quantity)
    {
        if (balance.Quantity <= 0)
        {
            return 0m;
        }

        if (quantity >= balance.Quantity)
        {
            return Math.Max(0m, balance.TotalCost);
        }

        return Math.Max(0m, DecimalPrecision.Amount(balance.TotalCost * quantity / balance.Quantity));
    }

    /// <summary>Увеличава наличността и записва движение; при FIFO създава слой себестойност.</summary>
    public async Task<StockMovement> IncreaseAsync(
        StockKey key, decimal quantity, decimal value, long documentId, long lineId, DateOnly documentDate, CancellationToken cancellationToken,
        long? reversalOfMovementId = null, DateTime? layerReceivedAtUtc = null, bool createCostLayer = true)
    {
        await EnsureNotFrozenAsync(key.WarehouseId, key.ProductId, cancellationToken).ConfigureAwait(false);
        StockBalance balance = await GetOrCreateBalanceAsync(key, cancellationToken).ConfigureAwait(false);
        balance.Increase(quantity, value);
        StockMovement movement = await AddMovementAsync(key, MovementDirection.In, quantity, value, documentId, lineId, documentDate, reversalOfMovementId, cancellationToken)
            .ConfigureAwait(false);
        if (Method == ValuationMethod.Fifo && createCostLayer)
        {
            _context.CostLayers.Add(new CostLayer(key.ProductId, key.WarehouseId, movement.Id, layerReceivedAtUtc ?? NowUtc, quantity, value));
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return movement;
    }

    /// <summary>Намалява конкретна наличност с вече изчислена стойност и записва движение.</summary>
    public async Task<StockMovement> DecreaseAsync(
        StockBalance balance, decimal quantity, decimal value, decimal consumedReservation, long documentId, long lineId, DateOnly documentDate,
        CancellationToken cancellationToken, long? reversalOfMovementId = null)
    {
        await EnsureNotFrozenAsync(balance.WarehouseId, balance.ProductId, cancellationToken).ConfigureAwait(false);
        balance.Decrease(quantity, value, AllowNegative, consumedReservation);
        return await AddMovementAsync(balance.Key, MovementDirection.Out, quantity, value, documentId, lineId, documentDate, reversalOfMovementId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Връща количество в слоя на входа при сторно на изход (FIFO) като нов слой с оригиналната стойност.</summary>
    public async Task AddCostLayerAsync(long productId, long warehouseId, long movementId, DateTime receivedAtUtc, decimal quantity, decimal value, CancellationToken cancellationToken)
    {
        _context.CostLayers.Add(new CostLayer(productId, warehouseId, movementId, receivedAtUtc, quantity, value));
        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<(decimal Quantity, decimal Value)> TotalsAsync(long warehouseId, long productId, CancellationToken cancellationToken)
    {
        var rows = await _context.StockBalances
            .Where(b => b.WarehouseId == warehouseId && b.ProductId == productId)
            .Select(b => new { b.Quantity, b.TotalCost })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return (rows.Sum(r => r.Quantity), rows.Sum(r => r.TotalCost));
    }

    private async Task<decimal> ConsumeLayersAsync(long warehouseId, Product product, decimal quantity, CancellationToken cancellationToken)
    {
        List<CostLayer> layers = (await _context.CostLayers
                .Where(l => l.ProductId == product.Id && l.WarehouseId == warehouseId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .Where(l => l.RemainingQuantity > 0)
            .OrderBy(l => l.ReceivedAtUtc)
            .ThenBy(l => l.Id)
            .ToList();

        decimal remaining = quantity;
        decimal value = 0m;
        decimal lastUnitCost = product.PurchasePrice;
        foreach (CostLayer layer in layers)
        {
            if (remaining == 0)
            {
                break;
            }

            decimal taken = Math.Min(layer.RemainingQuantity, remaining);
            value += layer.Consume(taken);
            lastUnitCost = layer.UnitCost;
            remaining -= taken;
        }

        if (remaining > 0)
        {
            value += DecimalPrecision.Amount(remaining * lastUnitCost);
        }

        return DecimalPrecision.Amount(value);
    }

    private async Task<StockMovement> AddMovementAsync(
        StockKey key, MovementDirection direction, decimal quantity, decimal value, long documentId, long lineId, DateOnly documentDate,
        long? reversalOfMovementId, CancellationToken cancellationToken)
    {
        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        (decimal totalQuantity, decimal totalValue) = await TotalsAsync(key.WarehouseId, key.ProductId, cancellationToken).ConfigureAwait(false);
        decimal unitCost = DecimalPrecision.UnitCost(value / quantity);
        StockMovement movement = StockMovement.Create(
            documentId, lineId, NowUtc, documentDate, key, direction, quantity, unitCost, value, totalQuantity, totalValue, Method, reversalOfMovementId);
        _context.StockMovements.Add(movement);
        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return movement;
    }
}
