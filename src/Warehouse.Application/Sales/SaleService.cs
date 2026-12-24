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
using Warehouse.Application.Documents;
using Warehouse.Application.Posting;
using Warehouse.Application.Security;
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Common;
using Warehouse.Domain.Documents;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Partners;
using Warehouse.Domain.Stock;
using static Warehouse.Domain.Security.PermissionCatalog;

// ToLower() в LINQ заявките се превежда до SQL функцията lower() с поддръжка на кирилица (виж ProductService).
#pragma warning disable CA1304, CA1311, CA1862

namespace Warehouse.Application.Sales;

internal sealed class SaleService : ISaleService
{
    private const int MaxResults = 20;
    private const string RetailCustomerName = "Клиент на дребно";

    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly IPermissionService _permissions;
    private readonly IAuditWriter _audit;
    private readonly DocumentService _documents;
    private readonly StockPostingService _posting;
    private readonly TimeProvider _timeProvider;

    public SaleService(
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

    private DateOnly Today => DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);

    public async Task<IReadOnlyList<SaleItemDto>> FindItemsAsync(string text, long warehouseId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Array.Empty<SaleItemDto>();
        }

        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Products, Operations.View), cancellationToken).ConfigureAwait(false);
        await _permissions.EnsureWarehouseAsync(warehouseId, cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);

        string search = text.Trim();
        Match match = await FindExactAsync(context, search, warehouseId, cancellationToken).ConfigureAwait(false)
            ?? new Match(await FindByPartAsync(context, search, cancellationToken).ConfigureAwait(false));
        return await BuildItemsAsync(context, match, warehouseId, DocumentAccess.CanSeePrices(access, DocumentType.Sale), cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<SaleResultDto> SellAsync(SaleModel sale, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sale);
        if (sale.Lines.Count == 0)
        {
            throw new DomainException("Добавете поне един артикул.");
        }

        UserAccess access = await DocumentAccess.EnsureAsync(_permissions, DocumentType.Sale, Operations.Edit, cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            long customerId = sale.CustomerId ?? await GetRetailCustomerAsync(context, cancellationToken).ConfigureAwait(false);
            var document = new StockDocument(DocumentType.Sale, Today, sale.WarehouseId, null, customerId, access.UserId);
            await DocumentService.ValidateHeaderAsync(context, access, document, cancellationToken).ConfigureAwait(false);
            foreach (SaleLineModel line in sale.Lines)
            {
                await DocumentService.AddLineToAsync(
                        context,
                        document,
                        new DocumentLineModel
                        {
                            ProductId = line.ProductId,
                            UnitId = line.UnitId,
                            Quantity = line.Quantity,
                            UnitPrice = line.UnitPrice,
                            SerialNumberId = line.SerialNumberId,
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            context.StockDocuments.Add(document);
            await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
            await _audit.AddAsync(context, AuditActions.Create, DocumentService.EntityType, Id(document.Id), newValues: sale, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            bool canPost = access.Has(DocumentAccess.PermissionFor(DocumentType.Sale, Operations.Post));
            if (canPost)
            {
                await _documents.ConfirmLoadedAsync(context, document, access.UserId, cancellationToken).ConfigureAwait(false);
                await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
                await _posting.PostLoadedAsync(context, document, access, bypassInventoryLock: false, cancellationToken).ConfigureAwait(false);
            }

            await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new SaleResultDto(document.Id, document.Number, canPost);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException(ConcurrencyConflictException.DefaultMessage, ex);
        }
    }

    /// <summary>Служебният клиент за продажби без избран клиент; създава се при първата такава продажба, в нейната транзакция.</summary>
    private async Task<long> GetRetailCustomerAsync(IWarehouseDbContext context, CancellationToken cancellationToken)
    {
        string code = Codes.Normalize(ISaleService.RetailCustomerCode);
        long? existing = await context.BusinessPartners
            .Where(p => p.NormalizedCode == code)
            .Select(p => (long?)p.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (existing is long id)
        {
            return id;
        }

        var customer = new BusinessPartner(ISaleService.RetailCustomerCode, PartnerType.Individual, RetailCustomerName, isSupplier: false, isCustomer: true);
        context.BusinessPartners.Add(customer);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        await _audit.AddAsync(context, AuditActions.Create, "Контрагент", Id(customer.Id), newValues: new { customer.Code, customer.Name },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return customer.Id;
    }

    /// <summary>Точно съвпадение: баркод (с неговата мерна единица), наличен сериен номер или код на артикул.</summary>
    private static async Task<Match?> FindExactAsync(IWarehouseDbContext context, string text, long warehouseId, CancellationToken cancellationToken)
    {
        var barcode = await context.ProductBarcodes.AsNoTracking()
            .Where(b => b.Code == text && context.Products.Any(p => p.Id == b.ProductId && p.IsActive))
            .Select(b => new { b.ProductId, b.ProductUnitId })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (barcode is not null)
        {
            return new Match(new[] { barcode.ProductId }) { IsBarcode = true, ProductUnitId = barcode.ProductUnitId };
        }

        // Един и същ сериен номер може да съществува при различни артикули: тогава се показват всички.
        var serials = await context.SerialNumbers.AsNoTracking()
            .Where(s => s.Serial == text && context.Products.Any(p => p.Id == s.ProductId && p.IsActive)
                && context.StockBalances.Any(b => b.SerialNumberId == s.Id && b.WarehouseId == warehouseId && b.Status == StockStatus.Available))
            .Select(s => s.ProductId)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (serials.Count > 0)
        {
            return new Match(serials) { Serial = text };
        }

        string code = Codes.Normalize(text);
        long? productId = await context.Products.AsNoTracking()
            .Where(p => p.IsActive && p.NormalizedCode == code)
            .Select(p => (long?)p.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return productId is long id ? new Match(new[] { id }) : null;
    }

    private static async Task<IReadOnlyList<long>> FindByPartAsync(IWarehouseDbContext context, string text, CancellationToken cancellationToken)
    {
        string lower = text.ToLowerInvariant();
        string normalized = Codes.Normalize(text);
        return await context.Products.AsNoTracking()
            .Where(p => p.IsActive && (p.Name.ToLower().Contains(lower)
                || (p.ShortName != null && p.ShortName.ToLower().Contains(lower))
                || p.NormalizedCode.Contains(normalized)
                || context.ProductBarcodes.Any(b => b.ProductId == p.Id && b.Code.ToLower().Contains(lower))))
            .OrderBy(p => p.Name)
            .Take(MaxResults)
            .Select(p => p.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<SaleItemDto>> BuildItemsAsync(
        IWarehouseDbContext context, Match match, long warehouseId, bool showPrices, CancellationToken cancellationToken)
    {
        IReadOnlyList<long> ids = match.ProductIds;
        Dictionary<long, Product> products = await context.Products.AsNoTracking().Include(p => p.Units)
            .Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, cancellationToken).ConfigureAwait(false);
        Dictionary<long, UnitOfMeasure> units = await context.UnitsOfMeasure.AsNoTracking()
            .ToDictionaryAsync(u => u.Id, cancellationToken).ConfigureAwait(false);
        Dictionary<long, decimal> taxes = await context.TaxGroups.AsNoTracking()
            .ToDictionaryAsync(t => t.Id, t => t.RatePercent, cancellationToken).ConfigureAwait(false);
        DateOnly today = Today;

        // Същото правило като при приключването: стоката с изтекъл срок не се взема автоматично.
        // SQLite пази decimal като текст, затова сумите се смятат в паметта.
        var stock = (await context.StockBalances.AsNoTracking()
                .Where(b => b.WarehouseId == warehouseId && ids.Contains(b.ProductId) && b.Status == StockStatus.Available)
                .Select(b => new
                {
                    Balance = b,
                    Expiry = context.Batches.Where(x => x.Id == b.BatchId).Select(x => x.ExpiryDate).FirstOrDefault(),
                    Serial = context.SerialNumbers.Where(s => s.Id == b.SerialNumberId).Select(s => s.Serial).FirstOrDefault(),
                })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .Where(r => r.Balance.AvailableQuantity > 0 && (r.Expiry is not DateOnly expiry || expiry >= today))
            .ToLookup(r => r.Balance.ProductId);

        var items = new List<SaleItemDto>();
        foreach (Product product in ids.Where(products.ContainsKey).Select(id => products[id]))
        {
            // Баркодът определя единицата си (вкл. основната); при избор по име се взема единицата за продажба.
            // Серийният номер е винаги една основна единица.
            ProductUnit? unit = product.TracksSerialNumbers ? null
                : match.IsBarcode ? product.Units.FirstOrDefault(u => u.Id == match.ProductUnitId)
                : product.Units.FirstOrDefault(u => u.IsDefaultForSale);
            decimal factor = unit?.Factor ?? 1m;
            long unitId = unit?.UnitId ?? product.BaseUnitId;
            var item = new SaleItemDto(
                product.Id,
                product.Code,
                product.Name,
                unitId,
                units[unitId].Code,
                factor,
                units[product.BaseUnitId].DecimalPlaces,
                showPrices ? DecimalPrecision.Price(product.SalePrice * factor) : null,
                product.TaxGroupId is long taxGroupId ? taxes[taxGroupId] : 0m,
                decimal.Round(stock[product.Id].Sum(r => r.Balance.AvailableQuantity) / factor, DecimalPrecision.QuantityScale, MidpointRounding.ToZero),
                product.TracksSerialNumbers,
                null,
                null);

            List<SaleItemDto> serials = product.TracksSerialNumbers
                ? stock[product.Id]
                    .Where(r => r.Serial is not null && (match.Serial is null || r.Serial == match.Serial))
                    .OrderBy(r => r.Serial, StringComparer.Ordinal)
                    .Take(MaxResults)
                    .Select(r => item with { Available = 1m, SerialNumberId = r.Balance.SerialNumberId, Serial = r.Serial })
                    .ToList()
                : new List<SaleItemDto>();
            if (serials.Count > 0)
            {
                items.AddRange(serials);
            }
            else
            {
                items.Add(item);
            }
        }

        return items;
    }

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    /// <summary>Намерените артикули и какво точно е съвпаднало.</summary>
    private sealed record Match(IReadOnlyList<long> ProductIds)
    {
        public bool IsBarcode { get; init; }

        public long? ProductUnitId { get; init; }

        public string? Serial { get; init; }
    }
}
