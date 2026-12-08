using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Security;
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Common;
using Warehouse.Domain.Documents;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Stock;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Application.Posting;

/// <summary>Ефектът на един ред според вида на документа (таблица „Ефект на видовете документи“ от Етап 1).</summary>
internal sealed class LinePoster
{
    private readonly IWarehouseDbContext _context;
    private readonly StockLedger _ledger;
    private readonly StockDocument _document;
    private readonly UserAccess _access;
    private readonly IReadOnlyDictionary<long, Product> _products;

    public LinePoster(IWarehouseDbContext context, StockLedger ledger, StockDocument document, UserAccess access, IReadOnlyDictionary<long, Product> products)
    {
        _context = context;
        _ledger = ledger;
        _document = document;
        _access = access;
        _products = products;
    }

    public async Task PostAsync(StockDocumentLine line, CancellationToken cancellationToken)
    {
        Product product = _products[line.ProductId];
        switch (_document.Type)
        {
            case DocumentType.WarehouseReceipt:
            case DocumentType.SupplierDelivery:
            case DocumentType.InternalReceipt:
            case DocumentType.CustomerReturn:
                await ReceiveAsync(line, product, TargetWarehouse(), cancellationToken).ConfigureAwait(false);
                break;

            case DocumentType.SupplierReturn:
            case DocumentType.Sale:
            case DocumentType.InternalIssue:
            case DocumentType.Scrap:
                await IssueAsync(line, product, cancellationToken).ConfigureAwait(false);
                break;

            case DocumentType.StockCorrection:
                if (line.Direction == MovementDirection.In)
                {
                    await ReceiveAsync(line, product, SourceWarehouse(), cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await IssueAsync(line, product, cancellationToken).ConfigureAwait(false);
                }

                break;

            case DocumentType.Transfer:
                await TransferAsync(line, product, cancellationToken).ConfigureAwait(false);
                break;

            case DocumentType.LocationMove:
                await MoveAsync(line, product, cancellationToken).ConfigureAwait(false);
                break;

            case DocumentType.Reservation:
                await ReserveAsync(line, product, cancellationToken).ConfigureAwait(false);
                break;

            case DocumentType.ReservationRelease:
                await ReleaseAsync(line, cancellationToken).ConfigureAwait(false);
                break;

            default:
                throw new DomainException($"Документ от вид „{_document.Rule.DisplayName}“ не може да бъде приключен оттук.");
        }
    }

    private long SourceWarehouse() => _document.SourceWarehouseId ?? throw new DomainException("Документът няма склад източник.");

    private long TargetWarehouse() => _document.TargetWarehouseId ?? throw new DomainException("Документът няма склад получател.");

    private async Task ReceiveAsync(StockDocumentLine line, Product product, long warehouseId, CancellationToken cancellationToken)
    {
        long? locationId = line.TargetLocationId ?? line.SourceLocationId;
        long? batchId = await ResolveBatchForReceiptAsync(line, product, cancellationToken).ConfigureAwait(false);
        long? serialId = await ReceiveSerialAsync(line, product, warehouseId, locationId, cancellationToken).ConfigureAwait(false);
        decimal value = await ReceiptValueAsync(line, product, warehouseId, cancellationToken).ConfigureAwait(false);
        var key = new StockKey(warehouseId, locationId, product.Id, batchId, serialId, line.StockStatus);
        await _ledger.IncreaseAsync(key, line.BaseQuantity, value, _document.Id, line.Id, _document.DocumentDate, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Стойност на входа: цена от реда (без ДДС, след отстъпка) или текуща себестойност.</summary>
    private async Task<decimal> ReceiptValueAsync(StockDocumentLine line, Product product, long warehouseId, CancellationToken cancellationToken)
    {
        if (_document.Type == DocumentType.CustomerReturn)
        {
            decimal? saleCost = await ReferenceSaleUnitCostAsync(product.Id, cancellationToken).ConfigureAwait(false);
            decimal unitCost = saleCost ?? await _ledger.CurrentUnitCostAsync(warehouseId, product, cancellationToken).ConfigureAwait(false);
            return DecimalPrecision.Amount(line.BaseQuantity * unitCost);
        }

        if (line.UnitPrice > 0)
        {
            return line.LineNetAmount;
        }

        decimal current = await _ledger.CurrentUnitCostAsync(warehouseId, product, cancellationToken).ConfigureAwait(false);
        return DecimalPrecision.Amount(line.BaseQuantity * current);
    }

    private async Task<decimal?> ReferenceSaleUnitCostAsync(long productId, CancellationToken cancellationToken)
    {
        if (_document.ReferenceDocumentId is not long saleId)
        {
            return null;
        }

        var outs = await _context.StockMovements
            .Where(m => m.DocumentId == saleId && m.ProductId == productId && m.Direction == MovementDirection.Out)
            .Select(m => new { m.Quantity, m.OutValue })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        decimal quantity = outs.Sum(o => o.Quantity);
        return quantity > 0 ? DecimalPrecision.UnitCost(outs.Sum(o => o.OutValue) / quantity) : null;
    }

    private async Task<long?> ResolveBatchForReceiptAsync(StockDocumentLine line, Product product, CancellationToken cancellationToken)
    {
        if (!product.TracksBatches)
        {
            return null;
        }

        if (line.BatchId is long existingId)
        {
            return existingId;
        }

        string number = line.BatchNumber ?? throw new DomainException($"Артикулът {product.Code} изисква партида.");
        Batch? batch = await _context.Batches
            .FirstOrDefaultAsync(b => b.ProductId == product.Id && b.BatchNumber == number, cancellationToken)
            .ConfigureAwait(false);
        if (batch is null)
        {
            long? supplierId = _document.Rule.Partner == PartnerRequirement.Supplier ? _document.PartnerId : null;
            batch = new Batch(product.Id, number, line.ExpiryDate, null, supplierId, _ledger.NowUtc);
            _context.Batches.Add(batch);
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        else if (line.ExpiryDate is DateOnly expiry && batch.ExpiryDate != expiry)
        {
            throw new DomainException($"Партида {number} вече е заведена със срок {batch.ExpiryDate:dd.MM.yyyy}, а в реда е въведен {expiry:dd.MM.yyyy}.");
        }

        line.AssignBatch(batch.Id);
        return batch.Id;
    }

    private async Task<long?> ReceiveSerialAsync(StockDocumentLine line, Product product, long warehouseId, long? locationId, CancellationToken cancellationToken)
    {
        if (!product.TracksSerialNumbers)
        {
            return null;
        }

        SerialNumber? serial = line.SerialNumberId is long serialId
            ? await _context.SerialNumbers.FirstOrDefaultAsync(s => s.Id == serialId, cancellationToken).ConfigureAwait(false)
            : await _context.SerialNumbers.FirstOrDefaultAsync(s => s.ProductId == product.Id && s.Serial == line.Serial, cancellationToken).ConfigureAwait(false);
        if (serial is null)
        {
            serial = new SerialNumber(product.Id, line.Serial ?? throw new DomainException($"Артикулът {product.Code} изисква сериен номер."), line.BatchId);
            _context.SerialNumbers.Add(serial);
        }

        // Правило П04: номер, който е в наличност, не може да бъде заприходен повторно.
        serial.Receive(warehouseId, locationId);
        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        line.AssignSerialNumber(serial.Id);
        return serial.Id;
    }

    private async Task IssueAsync(StockDocumentLine line, Product product, CancellationToken cancellationToken)
    {
        long warehouseId = SourceWarehouse();
        EnsureStatusAllowed(line.StockStatus);
        List<(StockBalance Balance, decimal Quantity, decimal OwnReserved)> parts =
            await AllocateAsync(line, product, warehouseId, line.StockStatus, useReservations: _document.Type == DocumentType.Sale, cancellationToken).ConfigureAwait(false);

        foreach ((StockBalance balance, decimal quantity, decimal ownReserved) in parts)
        {
            decimal value = await _ledger.ValueOutAsync(balance, quantity, product, cancellationToken).ConfigureAwait(false);
            decimal consumed = Math.Min(ownReserved, quantity);
            if (consumed > 0)
            {
                await FulfillReservationsAsync(balance.Key, consumed, cancellationToken).ConfigureAwait(false);
            }

            await _ledger.DecreaseAsync(balance, quantity, value, consumed, _document.Id, line.Id, _document.DocumentDate, cancellationToken).ConfigureAwait(false);
            await IssueSerialAsync(balance.SerialNumberId, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task TransferAsync(StockDocumentLine line, Product product, CancellationToken cancellationToken)
    {
        long source = SourceWarehouse();
        long target = TargetWarehouse();
        EnsureStatusAllowed(line.StockStatus);
        List<(StockBalance Balance, decimal Quantity, decimal OwnReserved)> parts =
            await AllocateAsync(line, product, source, line.StockStatus, useReservations: false, cancellationToken).ConfigureAwait(false);

        foreach ((StockBalance balance, decimal quantity, _) in parts)
        {
            decimal value = await _ledger.ValueOutAsync(balance, quantity, product, cancellationToken).ConfigureAwait(false);
            StockKey origin = balance.Key;
            await _ledger.DecreaseAsync(balance, quantity, value, 0m, _document.Id, line.Id, _document.DocumentDate, cancellationToken).ConfigureAwait(false);
            var to = new StockKey(target, line.TargetLocationId, product.Id, origin.BatchId, origin.SerialNumberId, origin.Status);
            await _ledger.IncreaseAsync(to, quantity, value, _document.Id, line.Id, _document.DocumentDate, cancellationToken).ConfigureAwait(false);
            await MoveSerialAsync(origin.SerialNumberId, target, line.TargetLocationId, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Преместване между места и/или смяна на статус в един склад; стойността на склада не се променя.</summary>
    private async Task MoveAsync(StockDocumentLine line, Product product, CancellationToken cancellationToken)
    {
        long warehouseId = SourceWarehouse();
        StockStatus targetStatus = line.TargetStockStatus ?? line.StockStatus;
        List<(StockBalance Balance, decimal Quantity, decimal OwnReserved)> parts =
            await AllocateAsync(line, product, warehouseId, line.StockStatus, useReservations: false, cancellationToken).ConfigureAwait(false);

        foreach ((StockBalance balance, decimal quantity, _) in parts)
        {
            decimal value = StockLedger.ValueForInternalMove(balance, quantity);
            StockKey origin = balance.Key;
            long? targetLocation = line.TargetLocationId ?? origin.LocationId;
            if (targetLocation == origin.LocationId && targetStatus == origin.Status)
            {
                throw new DomainException("При преместване мястото или статусът на стоката трябва да се промени.");
            }

            await _ledger.DecreaseAsync(balance, quantity, value, 0m, _document.Id, line.Id, _document.DocumentDate, cancellationToken).ConfigureAwait(false);
            var to = origin with { LocationId = targetLocation, Status = targetStatus };
            await _ledger.IncreaseAsync(to, quantity, value, _document.Id, line.Id, _document.DocumentDate, cancellationToken, createCostLayer: false)
                .ConfigureAwait(false);
            await MoveSerialAsync(origin.SerialNumberId, warehouseId, targetLocation, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task ReserveAsync(StockDocumentLine line, Product product, CancellationToken cancellationToken)
    {
        long warehouseId = SourceWarehouse();
        if (line.StockStatus != StockStatus.Available)
        {
            throw new DomainException("Може да се резервира само налична стока.");
        }

        List<(StockBalance Balance, decimal Quantity, decimal OwnReserved)> parts =
            await AllocateAsync(line, product, warehouseId, StockStatus.Available, useReservations: false, cancellationToken, allowShortage: false).ConfigureAwait(false);
        foreach ((StockBalance balance, decimal quantity, _) in parts)
        {
            balance.Reserve(quantity);
            _context.Reservations.Add(new Reservation(
                warehouseId, product.Id, balance.BatchId, balance.LocationId, _document.PartnerId, _document.Id, quantity, _ledger.ReservationExpiresAtUtc,
                balance.SerialNumberId));
        }

        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Освобождава резервации, създадени от референтния документ за резервиране.</summary>
    private async Task ReleaseAsync(StockDocumentLine line, CancellationToken cancellationToken)
    {
        long reservationDocumentId = _document.ReferenceDocumentId
            ?? throw new DomainException("Изберете документа за резервиране, който се освобождава (референтен документ).");
        List<Reservation> reservations = (await _context.Reservations
                .Where(r => r.SourceDocumentId == reservationDocumentId && r.ProductId == line.ProductId && r.Status == ReservationStatus.Active)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .OrderBy(r => r.Id)
            .ToList();
        if (reservations.Sum(r => r.OpenQuantity) < line.BaseQuantity)
        {
            throw new DomainException("Количеството за освобождаване е по-голямо от отвореното по резервацията.");
        }

        decimal remaining = line.BaseQuantity;
        foreach (Reservation reservation in reservations)
        {
            if (remaining == 0)
            {
                break;
            }

            decimal released = Math.Min(reservation.OpenQuantity, remaining);
            reservation.Release(released);
            var key = new StockKey(reservation.WarehouseId, reservation.LocationId, reservation.ProductId, reservation.BatchId, reservation.SerialNumberId, StockStatus.Available);
            StockBalance balance = await _ledger.GetOrCreateBalanceAsync(key, cancellationToken).ConfigureAwait(false);
            balance.ReleaseReservation(released);
            remaining -= released;
        }

        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Разпределя количеството на реда по конкретни наличности (FEFO/FIFO, после по място).
    /// При продажба свободното количество включва и резервираното за същия клиент.
    /// </summary>
    private async Task<List<(StockBalance Balance, decimal Quantity, decimal OwnReserved)>> AllocateAsync(
        StockDocumentLine line, Product product, long warehouseId, StockStatus status, bool useReservations, CancellationToken cancellationToken, bool allowShortage = true)
    {
        long? batchId = line.BatchId;
        if (batchId is null && line.BatchNumber is string batchNumber)
        {
            batchId = await _context.Batches.Where(b => b.ProductId == product.Id && b.BatchNumber == batchNumber).Select(b => (long?)b.Id)
                .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new DomainException($"Партида {batchNumber} на артикул {product.Code} не съществува.");
            line.AssignBatch(batchId.Value);
        }

        long? serialId = line.SerialNumberId;
        if (product.TracksSerialNumbers && serialId is null && line.Serial is string serialText)
        {
            serialId = await _context.SerialNumbers.Where(s => s.ProductId == product.Id && s.Serial == serialText).Select(s => (long?)s.Id)
                .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new DomainException($"Сериен номер {serialText} на артикул {product.Code} не е намерен.");
            line.AssignSerialNumber(serialId.Value);
        }

        List<StockBalance> balances = await _ledger.FindBalancesAsync(warehouseId, product.Id, status, line.SourceLocationId, batchId, serialId, cancellationToken)
            .ConfigureAwait(false);
        Dictionary<StockKey, decimal> ownReserved = useReservations
            ? await OwnReservationsAsync(warehouseId, product.Id, cancellationToken).ConfigureAwait(false)
            : new Dictionary<StockKey, decimal>();

        List<long> batchIds = balances.Where(b => b.BatchId is not null).Select(b => b.BatchId!.Value).Distinct().ToList();
        Dictionary<long, Batch> batches = await _context.Batches.Where(b => batchIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, cancellationToken)
            .ConfigureAwait(false);
        List<long> locationIds = balances.Where(b => b.LocationId is not null).Select(b => b.LocationId!.Value).Distinct().ToList();
        Dictionary<long, string> locationCodes = await _context.StorageLocations.Where(l => locationIds.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, l => l.FullCode, cancellationToken).ConfigureAwait(false);

        List<AllocationCandidate> candidates = balances
            .Select(b =>
            {
                Batch? batch = b.BatchId is long id ? batches[id] : null;
                decimal free = b.Quantity - b.ReservedQuantity + ownReserved.GetValueOrDefault(b.Key);
                return new AllocationCandidate(b.Key, free, batch?.ExpiryDate, batch?.ReceivedAtUtc, b.LocationId is long l ? locationCodes[l] : null);
            })
            .ToList();

        // Автоматичното разпределение не взема стока с изтекъл срок. Тя се изписва само при изрично избрана партида
        // (с право по П06) или с документи, за които правилото не важи (бракуване, корекция, преместване и др.).
        bool includeExpired = line.BatchId is not null || ExpiryRuleExempt(_document.Type);
        AllocationResult result = StockAllocator.Allocate(candidates, line.BaseQuantity, _document.DocumentDate, product.TracksExpiry, includeExpired);
        foreach (StockAllocation allocation in result.Allocations)
        {
            EnsureExpiryAllowed(product, allocation);
        }

        var parts = result.Allocations
            .Select(a => (balances.Single(b => b.Key == a.Key), a.Quantity, ownReserved.GetValueOrDefault(a.Key)))
            .ToList();

        if (!result.IsComplete)
        {
            decimal available = line.BaseQuantity - result.Shortage;
            if (!allowShortage || !_ledger.AllowNegative)
            {
                throw new DomainException(
                    $"Недостатъчна наличност на {product.Code} „{product.Name}“. Налично за изписване: {available:0.####}, искано: {line.BaseQuantity:0.####}.");
            }

            // Разрешена отрицателна наличност: недостигът се записва върху посочената в реда наличност.
            var shortageKey = new StockKey(warehouseId, line.SourceLocationId, product.Id, batchId, serialId, status);
            StockBalance shortageBalance = parts.Select(p => p.Item1).FirstOrDefault(b => b.Key == shortageKey)
                ?? await _ledger.GetOrCreateBalanceAsync(shortageKey, cancellationToken).ConfigureAwait(false);
            int index = parts.FindIndex(p => p.Item1 == shortageBalance);
            if (index >= 0)
            {
                parts[index] = (shortageBalance, parts[index].Item2 + result.Shortage, parts[index].Item3);
            }
            else
            {
                parts.Add((shortageBalance, result.Shortage, 0m));
            }
        }

        return parts;
    }

    private async Task<Dictionary<StockKey, decimal>> OwnReservationsAsync(long warehouseId, long productId, CancellationToken cancellationToken)
    {
        if (_document.PartnerId is not long customerId)
        {
            return new Dictionary<StockKey, decimal>();
        }

        List<Reservation> reservations = await _context.Reservations
            .Where(r => r.WarehouseId == warehouseId && r.ProductId == productId && r.CustomerId == customerId && r.Status == ReservationStatus.Active)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return reservations
            .GroupBy(r => new StockKey(r.WarehouseId, r.LocationId, r.ProductId, r.BatchId, r.SerialNumberId, StockStatus.Available))
            .ToDictionary(g => g.Key, g => g.Sum(r => r.OpenQuantity));
    }

    /// <summary>Отчита изписаното срещу резервациите на клиента за тази наличност, най-старите първо.</summary>
    private async Task FulfillReservationsAsync(StockKey key, decimal quantity, CancellationToken cancellationToken)
    {
        long customerId = _document.PartnerId!.Value;
        List<Reservation> reservations = (await _context.Reservations
                .Where(r => r.WarehouseId == key.WarehouseId && r.ProductId == key.ProductId && r.CustomerId == customerId
                    && r.LocationId == key.LocationId && r.BatchId == key.BatchId && r.SerialNumberId == key.SerialNumberId
                    && r.Status == ReservationStatus.Active)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .OrderBy(r => r.Id)
            .ToList();
        decimal remaining = quantity;
        foreach (Reservation reservation in reservations)
        {
            if (remaining == 0)
            {
                break;
            }

            decimal taken = Math.Min(reservation.OpenQuantity, remaining);
            reservation.Fulfill(taken);
            remaining -= taken;
        }
    }

    /// <summary>Правило П03: блокирана, повредена и „за проверка“ стока се изписва само с бракуване, връщане към доставчик, корекция или преместване.</summary>
    private void EnsureStatusAllowed(StockStatus status)
    {
        if (status == StockStatus.Available)
        {
            return;
        }

        bool allowed = _document.Type is DocumentType.Scrap or DocumentType.SupplierReturn or DocumentType.StockCorrection;
        if (!allowed)
        {
            throw new DomainException("Блокирана, повредена или непроверена стока не може да се изписва като нормална стока. Използвайте бракуване, връщане към доставчик или преместване със смяна на статуса.");
        }
    }

    private static bool ExpiryRuleExempt(DocumentType type) =>
        type is DocumentType.Scrap or DocumentType.StockCorrection or DocumentType.LocationMove or DocumentType.Transfer or DocumentType.SupplierReturn;

    /// <summary>Правило П06: изтекъл срок изисква право; бракуването и корекциите са винаги разрешени.</summary>
    private void EnsureExpiryAllowed(Product product, StockAllocation allocation)
    {
        if (allocation.ExpiryDate is not DateOnly expiry || expiry >= _document.DocumentDate)
        {
            return;
        }

        if (ExpiryRuleExempt(_document.Type))
        {
            return;
        }

        if (!_access.Has(Code(Resources.Stock, Operations.IssueExpired)))
        {
            throw new DomainException($"Партидата на {product.Code} е с изтекъл срок ({expiry:dd.MM.yyyy}). Изписването изисква специално право.");
        }
    }

    private async Task IssueSerialAsync(long? serialId, CancellationToken cancellationToken)
    {
        if (serialId is not long id)
        {
            return;
        }

        SerialNumber serial = await _context.SerialNumbers.SingleAsync(s => s.Id == id, cancellationToken).ConfigureAwait(false);
        if (_document.Type == DocumentType.Scrap)
        {
            serial.Scrap();
        }
        else
        {
            serial.Issue();
        }

        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task MoveSerialAsync(long? serialId, long warehouseId, long? locationId, CancellationToken cancellationToken)
    {
        if (serialId is not long id)
        {
            return;
        }

        SerialNumber serial = await _context.SerialNumbers.SingleAsync(s => s.Id == id, cancellationToken).ConfigureAwait(false);
        serial.MoveTo(warehouseId, locationId);
        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
