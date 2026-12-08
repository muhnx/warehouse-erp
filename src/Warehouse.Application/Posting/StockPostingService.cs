using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Audit;
using Warehouse.Application.Common;
using Warehouse.Application.Documents;
using Warehouse.Application.Security;
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Common;
using Warehouse.Domain.Documents;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Settings;
using Warehouse.Domain.Stock;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Application.Posting;

internal sealed class StockPostingService : IStockPostingService
{
    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly IPermissionService _permissions;
    private readonly IAuditWriter _audit;
    private readonly DocumentService _documents;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<StockPostingService> _logger;

    public StockPostingService(
        IWarehouseDbContextFactory contextFactory,
        IPermissionService permissions,
        IAuditWriter audit,
        DocumentService documents,
        TimeProvider timeProvider,
        ILogger<StockPostingService> logger)
    {
        _contextFactory = contextFactory;
        _permissions = permissions;
        _audit = audit;
        _documents = documents;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<string> PostAsync(long documentId, long expectedVersion, CancellationToken cancellationToken = default)
    {
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StockDocument document = await DocumentService.LoadAsync(context, documentId, expectedVersion, includeLines: true, cancellationToken)
                .ConfigureAwait(false);
            if (document.Type == DocumentType.Inventory)
            {
                throw new DomainException("Инвентаризацията се приключва чрез одобрение в модула „Инвентаризации“.");
            }

            if (document.Type == DocumentType.Reversal)
            {
                throw new DomainException("Сторниращият документ се приключва автоматично при сторниране.");
            }

            UserAccess access = await DocumentAccess.EnsureAsync(_permissions, document.Type, Operations.Post, cancellationToken).ConfigureAwait(false);
            DocumentAccess.EnsureWarehouses(access, document);
            if (document.Status == DocumentStatus.Draft)
            {
                await DocumentAccess.EnsureAsync(_permissions, document.Type, Operations.Edit, cancellationToken).ConfigureAwait(false);
                await _documents.ConfirmLoadedAsync(context, document, access.UserId, cancellationToken).ConfigureAwait(false);
            }

            // Записва потвърждаването и проверява версията преди да се пипне наличността (защита от двойно приключване).
            await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
            await PostLoadedAsync(context, document, access, bypassInventoryLock: false, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Приключен документ {Number} ({DocumentId})", document.Number, document.Id);
            return document.Number!;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException(ConcurrencyConflictException.DefaultMessage, ex);
        }
    }

    public async Task<long> ReverseAsync(long documentId, long expectedVersion, string reason, CancellationToken cancellationToken = default)
    {
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Documents, Operations.Reverse), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            StockDocument original = await DocumentService.LoadAsync(context, documentId, expectedVersion, includeLines: true, cancellationToken)
                .ConfigureAwait(false);
            DocumentAccess.EnsureWarehouses(access, original);
            if (original.Type is DocumentType.Reservation or DocumentType.ReservationRelease)
            {
                throw new DomainException("Резервация не се сторнира. Използвайте документ „Освобождаване на резервация“.");
            }

            if (original.Type == DocumentType.Inventory)
            {
                throw new DomainException("Инвентаризацията не се сторнира. Сторнирайте създадените от нея корекции.");
            }

            DateOnly today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
            StockDocument reversal = original.CreateReversal(today, access.UserId, reason);
            await EnsurePeriodOpenAsync(context, today, cancellationToken).ConfigureAwait(false);
            context.StockDocuments.Add(reversal);
            await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
            await _documents.ConfirmLoadedAsync(context, reversal, access.UserId, cancellationToken).ConfigureAwait(false);
            await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);

            StockLedger ledger = await CreateLedgerAsync(context, access, bypassInventoryLock: false, cancellationToken).ConfigureAwait(false);
            await PostReversalMovementsAsync(context, ledger, original, reversal, cancellationToken).ConfigureAwait(false);

            DateTime nowUtc = ledger.NowUtc;
            reversal.MarkPosted(nowUtc, access.UserId);
            original.MarkReversed(reversal.Id);
            await _audit.AddAsync(context, AuditActions.Reverse, DocumentService.EntityType, Id(original.Id),
                new { original.Number, Status = DocumentStatus.Posted },
                new { ReversalNumber = reversal.Number, Status = DocumentStatus.Reversed }, reason, cancellationToken: cancellationToken).ConfigureAwait(false);
            await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Документ {Number} е сторниран с {ReversalNumber}", original.Number, reversal.Number);
            return reversal.Id;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException(ConcurrencyConflictException.DefaultMessage, ex);
        }
    }

    /// <summary>
    /// Приключва потвърден документ в текущата транзакция: движения, наличности, слоеве, серийни номера, резервации, журнал.
    /// Използва се и от инвентаризацията за коригиращите документи.
    /// </summary>
    internal async Task PostLoadedAsync(IWarehouseDbContext context, StockDocument document, UserAccess access, bool bypassInventoryLock, CancellationToken cancellationToken)
    {
        if (document.Status != DocumentStatus.Confirmed)
        {
            // Доменният метод дава точното съобщение (вече приключен, анулиран, непотвърден).
            document.MarkPosted(_timeProvider.GetUtcNow().UtcDateTime, access.UserId);
        }

        await EnsurePeriodOpenAsync(context, document.DocumentDate, cancellationToken).ConfigureAwait(false);
        StockLedger ledger = await CreateLedgerAsync(context, access, bypassInventoryLock, cancellationToken).ConfigureAwait(false);
        List<long> productIds = document.Lines.Select(l => l.ProductId).Distinct().ToList();
        Dictionary<long, Product> products = await context.Products
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken)
            .ConfigureAwait(false);

        var poster = new LinePoster(context, ledger, document, access, products);
        foreach (StockDocumentLine line in document.Lines.OrderBy(l => l.LineNo))
        {
            await poster.PostAsync(line, cancellationToken).ConfigureAwait(false);
        }

        document.MarkPosted(ledger.NowUtc, access.UserId);
        await _audit.AddAsync(context, AuditActions.Post, DocumentService.EntityType, Id(document.Id),
            newValues: new { document.Number, document.Type, Lines = document.Lines.Count }, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    internal async Task<StockLedger> CreateLedgerAsync(IWarehouseDbContext context, UserAccess access, bool bypassInventoryLock, CancellationToken cancellationToken)
    {
        Dictionary<string, string> settings = await context.ApplicationSettings
            .Where(s => s.Key == SettingKeys.ValuationMethod || s.Key == SettingKeys.AllowNegativeStock || s.Key == SettingKeys.ReservationValidityDays)
            .ToDictionaryAsync(s => s.Key, s => s.Value, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);
        ValuationMethod method = Enum.TryParse(Setting(settings, SettingKeys.ValuationMethod), ignoreCase: true, out ValuationMethod parsed)
            ? parsed
            : ValuationMethod.WeightedAverage;
        bool negativeEnabled = bool.TryParse(Setting(settings, SettingKeys.AllowNegativeStock), out bool enabled) && enabled;
        bool allowNegative = negativeEnabled && (access.AllowNegativeStock || access.Has(Code(Resources.Stock, Operations.AllowNegative)));
        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        int validityDays = int.TryParse(Setting(settings, SettingKeys.ReservationValidityDays), NumberStyles.Integer, CultureInfo.InvariantCulture, out int days) ? days : 0;
        return new StockLedger(context, method, nowUtc, allowNegative, bypassInventoryLock)
        {
            ReservationExpiresAtUtc = validityDays > 0 ? nowUtc.AddDays(validityDays) : null,
        };
    }

    private static async Task EnsurePeriodOpenAsync(IWarehouseDbContext context, DateOnly documentDate, CancellationToken cancellationToken)
    {
        string? lockedUntil = await context.ApplicationSettings
            .Where(s => s.Key == SettingKeys.StockLockedUntil)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (DateOnly.TryParseExact(lockedUntil, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly locked) && documentDate <= locked)
        {
            throw new DomainException($"Периодът до {locked:dd.MM.yyyy} е заключен. Изберете по-късна дата на документа.");
        }
    }

    private static async Task PostReversalMovementsAsync(
        IWarehouseDbContext context, StockLedger ledger, StockDocument original, StockDocument reversal, CancellationToken cancellationToken)
    {
        List<StockMovement> movements = await context.StockMovements
            .Where(m => m.DocumentId == original.Id)
            .OrderByDescending(m => m.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        Dictionary<int, long> reversalLineIds = reversal.Lines.ToDictionary(l => l.LineNo, l => l.Id);
        Dictionary<long, int> originalLineNos = original.Lines.ToDictionary(l => l.Id, l => l.LineNo);
        var serialFinalMovement = new Dictionary<long, (MovementDirection Direction, StockKey Key)>();

        foreach (StockMovement movement in movements)
        {
            long lineId = reversalLineIds[originalLineNos[movement.DocumentLineId]];
            var key = new StockKey(movement.WarehouseId, movement.LocationId, movement.ProductId, movement.BatchId, movement.SerialNumberId, movement.StockStatus);
            if (movement.Direction == MovementDirection.In)
            {
                // Сторно на вход: стоката трябва още да е налична; при FIFO слоят на входа трябва да е неизразходван.
                if (ledger.Method == ValuationMethod.Fifo)
                {
                    CostLayer? layer = await context.CostLayers.FirstOrDefaultAsync(l => l.MovementId == movement.Id, cancellationToken).ConfigureAwait(false);
                    if (layer is not null)
                    {
                        if (layer.RemainingQuantity < movement.Quantity)
                        {
                            throw new DomainException($"Част от стоката по {original.Number} вече е изписана. Сторнирайте първо изписването.");
                        }

                        layer.Consume(movement.Quantity);
                    }
                }

                StockBalance balance = await ledger.GetOrCreateBalanceAsync(key, cancellationToken).ConfigureAwait(false);
                if (balance.Quantity - balance.ReservedQuantity < movement.Quantity && !ledger.AllowNegative)
                {
                    throw new DomainException($"Стоката по {original.Number} вече е изписана или резервирана и документът не може да бъде сторниран.");
                }

                await ledger.DecreaseAsync(balance, movement.Quantity, movement.InValue, 0m, reversal.Id, lineId, reversal.DocumentDate,
                    cancellationToken, movement.Id).ConfigureAwait(false);
                if (movement.SerialNumberId is long serialId)
                {
                    serialFinalMovement[serialId] = (MovementDirection.Out, key);
                }
            }
            else
            {
                StockMovement added = await ledger.IncreaseAsync(key, movement.Quantity, movement.OutValue, reversal.Id, lineId, reversal.DocumentDate,
                    cancellationToken, movement.Id, movement.MovementDateUtc).ConfigureAwait(false);
                _ = added;
                if (movement.SerialNumberId is long serialId)
                {
                    serialFinalMovement[serialId] = (MovementDirection.In, key);
                }
            }
        }

        foreach ((long serialId, (MovementDirection direction, StockKey key)) in serialFinalMovement)
        {
            SerialNumber serial = await context.SerialNumbers.SingleAsync(s => s.Id == serialId, cancellationToken).ConfigureAwait(false);
            if (direction == MovementDirection.In)
            {
                if (serial.Status == SerialNumberStatus.InStock)
                {
                    serial.MoveTo(key.WarehouseId, key.LocationId);
                }
                else
                {
                    serial.RestoreByReversal(key.WarehouseId, key.LocationId);
                }
            }
            else if (serial.Status == SerialNumberStatus.InStock)
            {
                serial.Issue();
            }
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string? Setting(Dictionary<string, string> settings, string key) =>
        settings.TryGetValue(key, out string? value) ? value : DefaultSettings.Values.GetValueOrDefault(key);

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
}
