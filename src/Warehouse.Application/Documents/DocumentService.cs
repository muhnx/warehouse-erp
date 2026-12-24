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
using Warehouse.Domain.Documents;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Partners;
using Warehouse.Domain.Stock;
using Warehouse.Domain.Warehousing;
using static Warehouse.Domain.Security.PermissionCatalog;

// Изразите с ToLower() в LINQ заявките не се изпълняват в .NET, а се превеждат до SQL функцията lower(),
// която инфраструктурата подменя с версия по инвариантната култура. Затова CA1304/CA1311/CA1862 не са приложими
// (Contains с StringComparison не се превежда до SQL).
#pragma warning disable CA1304, CA1311, CA1862

namespace Warehouse.Application.Documents;

internal sealed class DocumentService : IDocumentService
{
    internal const string EntityType = "Складов документ";

    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly IPermissionService _permissions;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUserContext _currentUser;
    private readonly TimeProvider _timeProvider;

    public DocumentService(
        IWarehouseDbContextFactory contextFactory,
        IPermissionService permissions,
        IAuditWriter audit,
        ICurrentUserContext currentUser,
        TimeProvider timeProvider)
    {
        _contextFactory = contextFactory;
        _permissions = permissions;
        _audit = audit;
        _currentUser = currentUser;
        _timeProvider = timeProvider;
    }

    public async Task<PagedResult<DocumentListItemDto>> SearchAsync(DocumentSearch search, PageRequest page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(page);
        UserAccess access = await _permissions.GetAccessAsync(cancellationToken).ConfigureAwait(false);
        List<DocumentType> visibleTypes = Enum.GetValues<DocumentType>()
            .Where(t => access.Has(DocumentAccess.PermissionFor(t, Operations.View)))
            .Where(t => search.Types is null || search.Types.Count == 0 || search.Types.Contains(t))
            .ToList();

        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        IQueryable<StockDocument> query = context.StockDocuments.AsNoTracking().Where(d => visibleTypes.Contains(d.Type));
        if (!access.AllWarehouses)
        {
            List<long> allowed = access.WarehouseIds.ToList();
            query = query.Where(d => (d.SourceWarehouseId == null || allowed.Contains(d.SourceWarehouseId.Value))
                && (d.TargetWarehouseId == null || allowed.Contains(d.TargetWarehouseId.Value)));
        }

        if (search.Status is DocumentStatus status)
        {
            query = query.Where(d => d.Status == status);
        }

        if (search.WarehouseId is long warehouseId)
        {
            query = query.Where(d => d.SourceWarehouseId == warehouseId || d.TargetWarehouseId == warehouseId);
        }

        if (search.PartnerId is long partnerId)
        {
            query = query.Where(d => d.PartnerId == partnerId);
        }

        if (search.From is DateOnly from)
        {
            query = query.Where(d => d.DocumentDate >= from);
        }

        if (search.To is DateOnly to)
        {
            query = query.Where(d => d.DocumentDate <= to);
        }

        if (!string.IsNullOrWhiteSpace(search.Text))
        {
            string text = search.Text.Trim().ToLowerInvariant();
            query = query.Where(d => (d.Number != null && d.Number.ToLower().Contains(text))
                || (d.ExternalNumber != null && d.ExternalNumber.ToLower().Contains(text))
                || (d.Notes != null && d.Notes.ToLower().Contains(text)));
        }

        int total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var rows = await query
            .OrderByDescending(d => d.DocumentDate)
            .ThenByDescending(d => d.Id)
            .Skip(page.SafePageIndex * page.SafePageSize)
            .Take(page.SafePageSize)
            .Select(d => new
            {
                d.Id,
                d.Number,
                d.Type,
                d.DocumentDate,
                d.Status,
                Source = context.Warehouses.Where(w => w.Id == d.SourceWarehouseId).Select(w => w.Name).FirstOrDefault(),
                Target = context.Warehouses.Where(w => w.Id == d.TargetWarehouseId).Select(w => w.Name).FirstOrDefault(),
                Partner = context.BusinessPartners.Where(p => p.Id == d.PartnerId).Select(p => p.Name).FirstOrDefault(),
                d.ExternalNumber,
                d.Version,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<DocumentListItemDto> items = rows
            .Select(r => new DocumentListItemDto(r.Id, r.Number, r.Type, DocumentTypeRules.For(r.Type).DisplayName, r.DocumentDate, r.Status,
                r.Source, r.Target, r.Partner, r.ExternalNumber, r.Version))
            .ToList();
        return new PagedResult<DocumentListItemDto>(items, total, page.SafePageIndex, page.SafePageSize);
    }

    public async Task<DocumentDto> GetAsync(long documentId, CancellationToken cancellationToken = default)
    {
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        StockDocument document = (await context.StockDocuments.AsNoTracking().Include(d => d.Lines)
                .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Документът не е намерен.");
        UserAccess access = await DocumentAccess.EnsureAsync(_permissions, document.Type, Operations.View, cancellationToken).ConfigureAwait(false);
        DocumentAccess.EnsureWarehouses(access, document);
        bool showPrices = DocumentAccess.CanSeePrices(access, document.Type);

        List<long> productIds = document.Lines.Select(l => l.ProductId).Distinct().ToList();
        Dictionary<long, (string Code, string Name)> products = (await context.Products.AsNoTracking()
                .Where(p => productIds.Contains(p.Id))
                .Select(p => new { p.Id, p.Code, p.Name })
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToDictionary(p => p.Id, p => (p.Code, p.Name));
        Dictionary<long, string> units = await context.UnitsOfMeasure.AsNoTracking()
            .ToDictionaryAsync(u => u.Id, u => u.Code, cancellationToken).ConfigureAwait(false);
        List<long> locationIds = document.Lines.SelectMany(l => new[] { l.SourceLocationId, l.TargetLocationId })
            .Where(id => id is not null).Select(id => id!.Value).Distinct().ToList();
        Dictionary<long, string> locations = await context.StorageLocations.AsNoTracking()
            .Where(l => locationIds.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, l => l.FullCode, cancellationToken).ConfigureAwait(false);

        List<DocumentLineDto> lines = document.Lines
            .OrderBy(l => l.LineNo)
            .Select(l => new DocumentLineDto(
                l.LineNo,
                l.ProductId,
                products[l.ProductId].Code,
                products[l.ProductId].Name,
                l.Quantity,
                units[l.UnitId],
                l.BaseQuantity,
                showPrices ? l.UnitPrice : null,
                l.DiscountPercent,
                l.TaxRatePercent,
                showPrices ? l.LineNetAmount : null,
                l.BatchNumber,
                l.ExpiryDate,
                l.Serial,
                l.SourceLocationId is long s ? locations[s] : null,
                l.TargetLocationId is long t ? locations[t] : null,
                l.StockStatus,
                l.TargetStockStatus,
                l.Direction,
                l.Note))
            .ToList();

        return new DocumentDto
        {
            Id = document.Id,
            Version = document.Version,
            Number = document.Number,
            TypeName = document.Rule.DisplayName,
            Status = document.Status,
            Header = new DocumentHeaderModel
            {
                Type = document.Type,
                DocumentDate = document.DocumentDate,
                SourceWarehouseId = document.SourceWarehouseId,
                TargetWarehouseId = document.TargetWarehouseId,
                PartnerId = document.PartnerId,
                ExternalNumber = document.ExternalNumber,
                ReferenceDocumentId = document.ReferenceDocumentId,
                ResponsibleUserId = document.ResponsibleUserId,
                Notes = document.Notes,
            },
            AuthorUserId = document.AuthorUserId,
            PostedAtUtc = document.PostedAtUtc,
            CancelledAtUtc = document.CancelledAtUtc,
            CancelReason = document.CancelReason,
            ReversedByDocumentId = document.ReversedByDocumentId,
            TotalNetAmount = showPrices ? document.TotalNetAmount : null,
            Lines = lines,
        };
    }

    public async Task<long> CreateDraftAsync(DocumentHeaderModel header, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(header);
        if (header.Type is DocumentType.Reversal or DocumentType.Inventory)
        {
            throw new DomainException("Сторниращ документ и инвентаризация не се създават ръчно. Използвайте „Сторниране“ или модула „Инвентаризации“.");
        }

        UserAccess access = await DocumentAccess.EnsureAsync(_permissions, header.Type, Operations.Edit, cancellationToken).ConfigureAwait(false);
        long userId = access.UserId;
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        var document = new StockDocument(header.Type, header.DocumentDate, header.SourceWarehouseId, header.TargetWarehouseId, header.PartnerId, userId);
        document.UpdateHeader(header.DocumentDate, header.SourceWarehouseId, header.TargetWarehouseId, header.PartnerId,
            header.ExternalNumber, header.ResponsibleUserId, header.Notes);
        document.SetReference(header.ReferenceDocumentId);
        await ValidateHeaderAsync(context, access, document, cancellationToken).ConfigureAwait(false);

        context.StockDocuments.Add(document);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        await _audit.AddAsync(context, AuditActions.Create, EntityType, Id(document.Id), newValues: header, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        return document.Id;
    }

    public async Task UpdateHeaderAsync(long documentId, long expectedVersion, DocumentHeaderModel header, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(header);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        (StockDocument document, UserAccess access) = await LoadForEditAsync(context, documentId, expectedVersion, includeLines: false, cancellationToken)
            .ConfigureAwait(false);
        if (header.Type != document.Type)
        {
            throw new DomainException("Видът на документа не може да се променя.");
        }

        document.UpdateHeader(header.DocumentDate, header.SourceWarehouseId, header.TargetWarehouseId, header.PartnerId,
            header.ExternalNumber, header.ResponsibleUserId, header.Notes);
        document.SetReference(header.ReferenceDocumentId);
        await ValidateHeaderAsync(context, access, document, cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> AddLineAsync(long documentId, long expectedVersion, DocumentLineModel line, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(line);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        (StockDocument document, _) = await LoadForEditAsync(context, documentId, expectedVersion, includeLines: true, cancellationToken)
            .ConfigureAwait(false);
        StockDocumentLine added = await AddLineToAsync(context, document, line, cancellationToken).ConfigureAwait(false);

        // Промяна на редовете увеличава версията на документа, за да се хванат паралелни редакции.
        context.MarkChanged(document, _timeProvider.GetUtcNow().UtcDateTime, _currentUser.UserId);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        return added.LineNo;
    }

    /// <summary>Добавя ред към зареден документ с подразбиращи се единица, цена и ДДС. Не записва. Използва се и от бързата продажба.</summary>
    internal static async Task<StockDocumentLine> AddLineToAsync(
        IWarehouseDbContext context, StockDocument document, DocumentLineModel line, CancellationToken cancellationToken)
    {
        Product product = (await context.Products.Include(p => p.Units).FirstOrDefaultAsync(p => p.Id == line.ProductId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Артикулът не е намерен.");
        int baseDecimals = await context.UnitsOfMeasure.Where(u => u.Id == product.BaseUnitId).Select(u => u.DecimalPlaces)
            .SingleAsync(cancellationToken).ConfigureAwait(false);

        long unitId = line.UnitId ?? product.BaseUnitId;
        decimal factor = 1m;
        long? productUnitId = null;
        if (unitId != product.BaseUnitId)
        {
            ProductUnit unit = product.Units.FirstOrDefault(u => u.UnitId == unitId)
                ?? throw new DomainException("Мерната единица не е зададена за този артикул.");
            factor = unit.Factor;
            productUnitId = unit.Id;
        }

        decimal taxRate = line.TaxRatePercent
            ?? (product.TaxGroupId is long taxGroupId
                ? await context.TaxGroups.Where(t => t.Id == taxGroupId).Select(t => t.RatePercent).SingleAsync(cancellationToken).ConfigureAwait(false)
                : 0m);
        decimal unitPrice = line.UnitPrice ?? DefaultPrice(document, product, line, factor);

        string? batchNumber = line.BatchNumber;
        DateOnly? expiry = line.ExpiryDate;
        if (line.BatchId is long batchId)
        {
            Batch batch = (await context.Batches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == batchId, cancellationToken).ConfigureAwait(false))
                .OrNotFound("Партидата не е намерена.");
            if (batch.ProductId != product.Id)
            {
                throw new DomainException("Партидата е на друг артикул.");
            }

            batchNumber = batch.BatchNumber;
            expiry = batch.ExpiryDate;
        }

        string? serial = line.Serial;
        if (line.SerialNumberId is long serialId)
        {
            SerialNumber serialNumber = (await context.SerialNumbers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == serialId, cancellationToken).ConfigureAwait(false))
                .OrNotFound("Серийният номер не е намерен.");
            if (serialNumber.ProductId != product.Id)
            {
                throw new DomainException("Серийният номер е на друг артикул.");
            }

            serial = serialNumber.Serial;
        }

        await ValidateLocationAsync(context, line.SourceLocationId, document.SourceWarehouseId, "мястото източник", cancellationToken).ConfigureAwait(false);
        long? targetWarehouse = document.Type == DocumentType.LocationMove ? document.SourceWarehouseId : document.TargetWarehouseId ?? document.SourceWarehouseId;
        await ValidateLocationAsync(context, line.TargetLocationId, targetWarehouse, "мястото получател", cancellationToken).ConfigureAwait(false);

        return document.AddLine(product, baseDecimals, new StockDocumentLineData
        {
            ProductId = product.Id,
            Quantity = line.Quantity,
            UnitId = unitId,
            ProductUnitId = productUnitId,
            Factor = factor,
            UnitPrice = unitPrice,
            DiscountPercent = line.DiscountPercent,
            TaxRatePercent = taxRate,
            BatchId = line.BatchId,
            BatchNumber = batchNumber,
            ExpiryDate = expiry,
            SerialNumberId = line.SerialNumberId,
            Serial = serial,
            SourceLocationId = line.SourceLocationId,
            TargetLocationId = line.TargetLocationId,
            StockStatus = line.StockStatus,
            TargetStockStatus = line.TargetStockStatus,
            Direction = line.Direction,
            Note = line.Note,
        });
    }

    public async Task ChangeLineQuantityAsync(long documentId, long expectedVersion, int lineNo, decimal quantity, CancellationToken cancellationToken = default)
    {
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        (StockDocument document, _) = await LoadForEditAsync(context, documentId, expectedVersion, includeLines: true, cancellationToken)
            .ConfigureAwait(false);
        StockDocumentLine line = document.Lines.FirstOrDefault(l => l.LineNo == lineNo) ?? throw new DomainException($"Ред {lineNo} не съществува.");
        int decimals = await context.Products.Where(p => p.Id == line.ProductId)
            .Join(context.UnitsOfMeasure, p => p.BaseUnitId, u => u.Id, (_, u) => u.DecimalPlaces)
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);
        document.ChangeLineQuantity(lineNo, quantity, decimals);
        context.MarkChanged(document, _timeProvider.GetUtcNow().UtcDateTime, _currentUser.UserId);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveLineAsync(long documentId, long expectedVersion, int lineNo, CancellationToken cancellationToken = default)
    {
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        (StockDocument document, _) = await LoadForEditAsync(context, documentId, expectedVersion, includeLines: true, cancellationToken)
            .ConfigureAwait(false);
        document.RemoveLine(lineNo);
        context.MarkChanged(document, _timeProvider.GetUtcNow().UtcDateTime, _currentUser.UserId);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> ConfirmAsync(long documentId, long expectedVersion, CancellationToken cancellationToken = default)
    {
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        (StockDocument document, UserAccess access) = await LoadForEditAsync(context, documentId, expectedVersion, includeLines: true, cancellationToken)
            .ConfigureAwait(false);
        string number = await ConfirmLoadedAsync(context, document, access.UserId, cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return number;
    }

    public async Task ReturnToDraftAsync(long documentId, long expectedVersion, CancellationToken cancellationToken = default)
    {
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        StockDocument document = await LoadAsync(context, documentId, expectedVersion, includeLines: false, cancellationToken).ConfigureAwait(false);
        UserAccess access = await DocumentAccess.EnsureAsync(_permissions, document.Type, Operations.Edit, cancellationToken).ConfigureAwait(false);
        DocumentAccess.EnsureWarehouses(access, document);
        document.ReturnToDraft();
        await _audit.AddAsync(context, AuditActions.ReturnToDraft, EntityType, Id(documentId), cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task CancelAsync(long documentId, long expectedVersion, string reason, CancellationToken cancellationToken = default)
    {
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        StockDocument document = await LoadAsync(context, documentId, expectedVersion, includeLines: false, cancellationToken).ConfigureAwait(false);
        UserAccess access = await DocumentAccess.EnsureAsync(_permissions, document.Type, Operations.Cancel, cancellationToken).ConfigureAwait(false);
        DocumentAccess.EnsureWarehouses(access, document);
        if (document.Type == DocumentType.Inventory)
        {
            throw new DomainException("Инвентаризацията се анулира от модула „Инвентаризации“.");
        }

        DocumentStatus before = document.Status;
        document.Cancel(reason, _timeProvider.GetUtcNow().UtcDateTime, access.UserId);
        await _audit.AddAsync(context, AuditActions.Cancel, EntityType, Id(documentId), new { Status = before, document.Number },
            new { document.Status }, reason, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteDraftAsync(long documentId, long expectedVersion, CancellationToken cancellationToken = default)
    {
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        StockDocument document = await LoadAsync(context, documentId, expectedVersion, includeLines: true, cancellationToken).ConfigureAwait(false);
        UserAccess access = await _permissions.GetAccessAsync(cancellationToken).ConfigureAwait(false);
        string resource = ResourceFor(document.Type);
        bool canDelete = access.Has(Code(resource, Operations.DeleteDraft))
            || (document.AuthorUserId == access.UserId && access.Has(Code(resource, Operations.DeleteOwnDraft)));
        if (!canDelete)
        {
            throw new AccessDeniedException("Нямате право да изтриете тази чернова.");
        }

        DocumentAccess.EnsureWarehouses(access, document);
        if (document.Status != DocumentStatus.Draft)
        {
            throw new DomainException("Може да се изтрие само чернова.");
        }

        if (document.Number is not null)
        {
            throw new DomainException($"Документ {document.Number} вече има номер и не може да бъде изтрит, за да няма пропуски в номерацията. Анулирайте го.");
        }

        if (document.Type == DocumentType.Inventory)
        {
            throw new DomainException("Инвентаризацията се изтрива от модула „Инвентаризации“.");
        }

        context.StockDocuments.Remove(document);
        await _audit.AddAsync(context, AuditActions.Delete, EntityType, Id(documentId),
            oldValues: new { document.Type, document.DocumentDate, Lines = document.Lines.Count }, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Потвърждава зареден документ в текущата транзакция. Използва се и при директно приключване.</summary>
    internal async Task<string> ConfirmLoadedAsync(IWarehouseDbContext context, StockDocument document, long userId, CancellationToken cancellationToken)
    {
        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        string? number = document.Number;
        if (number is null)
        {
            number = await DocumentNumberGenerator.NextAsync(context, document.Type, document.DocumentDate.Year, cancellationToken).ConfigureAwait(false);
        }

        document.Confirm(() => number, nowUtc, userId);
        await _audit.AddAsync(context, AuditActions.Confirm, EntityType, Id(document.Id), newValues: new { document.Number },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return number;
    }

    private async Task<(StockDocument Document, UserAccess Access)> LoadForEditAsync(
        IWarehouseDbContext context, long documentId, long expectedVersion, bool includeLines, CancellationToken cancellationToken)
    {
        StockDocument document = await LoadAsync(context, documentId, expectedVersion, includeLines, cancellationToken).ConfigureAwait(false);
        UserAccess access = await DocumentAccess.EnsureAsync(_permissions, document.Type, Operations.Edit, cancellationToken).ConfigureAwait(false);
        DocumentAccess.EnsureWarehouses(access, document);
        if (document.Status != DocumentStatus.Draft)
        {
            throw new DomainException("Документът не е чернова и не може да се редактира.");
        }

        return (document, access);
    }

    internal static async Task<StockDocument> LoadAsync(IWarehouseDbContext context, long documentId, long expectedVersion, bool includeLines, CancellationToken cancellationToken)
    {
        IQueryable<StockDocument> query = context.StockDocuments;
        if (includeLines)
        {
            query = query.Include(d => d.Lines);
        }

        StockDocument document = (await query.FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Документът не е намерен.");
        context.ExpectVersion(document, expectedVersion);
        return document;
    }

    internal static async Task ValidateHeaderAsync(IWarehouseDbContext context, UserAccess access, StockDocument document, CancellationToken cancellationToken)
    {
        foreach (long warehouseId in new[] { document.SourceWarehouseId, document.TargetWarehouseId }.Where(id => id is not null).Select(id => id!.Value))
        {
            if (!await context.Warehouses.AnyAsync(w => w.Id == warehouseId && w.IsActive, cancellationToken).ConfigureAwait(false))
            {
                throw new DomainException("Складът не съществува или е неактивен.");
            }
        }

        DocumentAccess.EnsureWarehouses(access, document);

        if (document.PartnerId is long partnerId)
        {
            BusinessPartner partner = (await context.BusinessPartners.AsNoTracking().FirstOrDefaultAsync(p => p.Id == partnerId, cancellationToken).ConfigureAwait(false))
                .OrNotFound("Контрагентът не е намерен.");
            if (!partner.IsActive)
            {
                throw new DomainException("Контрагентът е неактивен.");
            }

            PartnerRequirement requirement = document.Rule.Partner;
            if (requirement == PartnerRequirement.Supplier && !partner.IsSupplier)
            {
                throw new DomainException($"{partner.Name} не е отбелязан като доставчик.");
            }

            if (requirement == PartnerRequirement.Customer && !partner.IsCustomer)
            {
                throw new DomainException($"{partner.Name} не е отбелязан като клиент.");
            }
        }

        if (document.ReferenceDocumentId is long referenceId
            && !await context.StockDocuments.AnyAsync(d => d.Id == referenceId, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException("Референтният документ не съществува.");
        }
    }

    private static async Task ValidateLocationAsync(IWarehouseDbContext context, long? locationId, long? warehouseId, string label, CancellationToken cancellationToken)
    {
        if (locationId is not long id)
        {
            return;
        }

        StorageLocation location = (await context.StorageLocations.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Складовото място не е намерено.");
        if (location.WarehouseId != warehouseId)
        {
            throw new DomainException($"Избраното {label} не е в склада на документа.");
        }

        if (!location.IsActive)
        {
            throw new DomainException($"Избраното {label} е неактивно.");
        }
    }

    private static decimal DefaultPrice(StockDocument document, Product product, DocumentLineModel line, decimal factor)
    {
        if (DocumentAccess.UsesSalePrice(document.Type))
        {
            return product.SalePrice * factor;
        }

        // Корекция в плюс без въведена цена се остойностява по текущата средна себестойност при приключването (0 = „по себестойност“).
        bool purchaseLike = document.Type is DocumentType.WarehouseReceipt or DocumentType.SupplierDelivery or DocumentType.InternalReceipt;
        return purchaseLike ? product.PurchasePrice * factor : 0m;
    }

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
}
