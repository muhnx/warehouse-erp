using System;
using System.Collections.Generic;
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
using Warehouse.Domain.Security;
using static Warehouse.Domain.Security.PermissionCatalog;

// Изразите с ToLower() в LINQ заявките не се изпълняват в .NET, а се превеждат до SQL функцията lower(),
// която инфраструктурата подменя с версия по инвариантната култура. Затова CA1304/CA1311/CA1862 не са приложими
// (Contains с StringComparison не се превежда до SQL).
#pragma warning disable CA1304, CA1311, CA1862

namespace Warehouse.Application.Catalog;

internal sealed class ProductService : IProductService
{
    private const string EntityType = "Артикул";

    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly IPermissionService _permissions;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUserContext _currentUser;
    private readonly TimeProvider _timeProvider;

    public ProductService(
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

    public async Task<PagedResult<ProductListItemDto>> SearchAsync(ProductSearch search, PageRequest page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(page);
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Products, Operations.View), cancellationToken).ConfigureAwait(false);
        bool showCost = access.Has(Code(Resources.Reports, Operations.ViewCost));
        bool showSale = access.Has(Code(Resources.Reports, Operations.ViewSalePrice));

        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        IQueryable<Product> query = context.Products.AsNoTracking();
        if (!search.IncludeInactive)
        {
            query = query.Where(p => p.IsActive);
        }

        if (search.CategoryId is long categoryId)
        {
            query = query.Where(p => p.CategoryId == categoryId);
        }

        if (search.SupplierId is long supplierId)
        {
            query = query.Where(p => p.DefaultSupplierId == supplierId);
        }

        if (!string.IsNullOrWhiteSpace(search.Manufacturer))
        {
            string manufacturer = search.Manufacturer.Trim().ToLowerInvariant();
            query = query.Where(p => p.Manufacturer != null && p.Manufacturer.ToLower().Contains(manufacturer));
        }

        if (!string.IsNullOrWhiteSpace(search.Text))
        {
            string text = search.Text.Trim().ToLowerInvariant();
            string normalized = Codes.Normalize(search.Text.Trim());
            // ToLower() се превежда до lower(), който инфраструктурата подменя с версия за целия Unicode (и кирилица).
            query = query.Where(p =>
                p.NormalizedCode.Contains(normalized)
                || p.Name.ToLower().Contains(text)
                || (p.ShortName != null && p.ShortName.ToLower().Contains(text))
                || (p.CatalogNumber != null && p.CatalogNumber.ToLower().Contains(text))
                || (p.Manufacturer != null && p.Manufacturer.ToLower().Contains(text))
                || context.ProductBarcodes.Any(b => b.ProductId == p.Id && b.Code.ToLower().Contains(text))
                || context.Batches.Any(b => b.ProductId == p.Id && b.BatchNumber.ToLower().Contains(text))
                || context.SerialNumbers.Any(s => s.ProductId == p.Id && s.Serial.ToLower().Contains(text)));
        }

        int total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var rows = await query
            .OrderBy(p => p.Code)
            .Skip(page.SafePageIndex * page.SafePageSize)
            .Take(page.SafePageSize)
            .Select(p => new
            {
                p.Id,
                p.Code,
                p.Name,
                CategoryName = context.ProductCategories.Where(c => c.Id == p.CategoryId).Select(c => c.Name).FirstOrDefault(),
                UnitCode = context.UnitsOfMeasure.Where(u => u.Id == p.BaseUnitId).Select(u => u.Code).First(),
                Barcode = context.ProductBarcodes.Where(b => b.ProductId == p.Id && b.IsPrimary).Select(b => b.Code).FirstOrDefault(),
                p.Manufacturer,
                p.PurchasePrice,
                p.SalePrice,
                p.IsActive,
                p.Version,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<ProductListItemDto> items = rows
            .Select(r => new ProductListItemDto(
                r.Id,
                r.Code,
                r.Name,
                r.CategoryName,
                r.UnitCode,
                r.Barcode,
                r.Manufacturer,
                showCost ? r.PurchasePrice : null,
                showSale ? r.SalePrice : null,
                r.IsActive,
                r.Version))
            .ToList();
        return new PagedResult<ProductListItemDto>(items, total, page.SafePageIndex, page.SafePageSize);
    }

    public async Task<ProductDetailsDto> GetAsync(long productId, CancellationToken cancellationToken = default)
    {
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Products, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        Product product = (await context.Products
                .AsNoTracking()
                .Include(p => p.Units)
                .Include(p => p.Barcodes)
                .FirstOrDefaultAsync(p => p.Id == productId, cancellationToken)
                .ConfigureAwait(false))
            .OrNotFound("Артикулът не е намерен.");

        Dictionary<long, UnitOfMeasure> units = await context.UnitsOfMeasure.AsNoTracking()
            .ToDictionaryAsync(u => u.Id, cancellationToken)
            .ConfigureAwait(false);
        bool hasMovements = await HasMovementsAsync(context, productId, cancellationToken).ConfigureAwait(false);

        return new ProductDetailsDto
        {
            Id = product.Id,
            Version = product.Version,
            Data = ToModel(product),
            PurchasePrice = access.Has(Code(Resources.Reports, Operations.ViewCost)) ? product.PurchasePrice : null,
            SalePrice = access.Has(Code(Resources.Reports, Operations.ViewSalePrice)) ? product.SalePrice : null,
            IsActive = product.IsActive,
            HasMovements = hasMovements,
            BaseUnitDecimalPlaces = units[product.BaseUnitId].DecimalPlaces,
            Units = product.Units
                .Select(u => new ProductUnitDto(u.UnitId, units[u.UnitId].Code, u.Factor, u.IsDefaultForPurchase, u.IsDefaultForSale, u.Id))
                .ToList(),
            Barcodes = product.Barcodes.Select(b => new ProductBarcodeDto(b.Code, b.ProductUnitId, b.IsPrimary)).ToList(),
            CreatedAtUtc = product.CreatedAtUtc,
            ModifiedAtUtc = product.ModifiedAtUtc,
        };
    }

    public async Task<BarcodeLookupDto?> FindByBarcodeAsync(string barcode, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return null;
        }

        await _permissions.EnsureAsync(Code(Resources.Products, Operations.View), cancellationToken).ConfigureAwait(false);
        string code = barcode.Trim();
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        var match = await context.ProductBarcodes
            .AsNoTracking()
            .Where(b => b.Code == code)
            .Join(context.Products, b => b.ProductId, p => p.Id, (b, p) => new { Barcode = b, Product = p })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (match is null)
        {
            return null;
        }

        long unitId = match.Product.BaseUnitId;
        decimal factor = 1m;
        if (match.Barcode.ProductUnitId is long productUnitId)
        {
            ProductUnit unit = await context.ProductUnits.AsNoTracking()
                .SingleAsync(u => u.Id == productUnitId, cancellationToken)
                .ConfigureAwait(false);
            unitId = unit.UnitId;
            factor = unit.Factor;
        }

        string unitCode = await context.UnitsOfMeasure.Where(u => u.Id == unitId).Select(u => u.Code)
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        Product p = match.Product;
        return new BarcodeLookupDto(p.Id, p.Code, p.Name, unitId, unitCode, factor, p.TracksBatches, p.TracksSerialNumbers, p.TracksExpiry);
    }

    public async Task<string> SuggestCodeAsync(CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        return await NextCodeAsync(context, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string?> SuggestBarcodeAsync(CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        return await AutoCodes.IsAutoBarcodeEnabledAsync(context, cancellationToken).ConfigureAwait(false)
            ? await AutoCodes.NextBarcodeAsync(context, cancellationToken).ConfigureAwait(false)
            : null;
    }

    public async Task<string> GenerateBarcodeAsync(long productId, CancellationToken cancellationToken = default)
    {
        await EnsureBarcodePermissionAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        Product product = await LoadWithChildrenAsync(context, productId, cancellationToken).ConfigureAwait(false);
        string barcode = await AutoCodes.NextBarcodeAsync(context, cancellationToken).ConfigureAwait(false);
        ProductBarcode added = product.AddBarcode(barcode, null, isPrimary: product.Barcodes.Count == 0);
        context.MarkChanged(product, _timeProvider.GetUtcNow().UtcDateTime, _currentUser.UserId);
        await _audit.AddAsync(context, AuditActions.Update, EntityType, Id(productId),
            newValues: new { AddedBarcode = barcode, Generated = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
        await SaveWithPrimarySwapAsync(context, added, cancellationToken).ConfigureAwait(false);
        return barcode;
    }

    public async Task<long> CreateAsync(ProductEditModel model, decimal purchasePrice, decimal salePrice, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.Edit), cancellationToken).ConfigureAwait(false);

        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);

        // Празен код = автоматичен код от поредицата (напр. ART-00001). Ръчно въведеният код трябва да е свободен.
        bool autoCode = AutoCodes.IsAuto(model.Code);
        string code = autoCode
            ? await NextCodeAsync(context, cancellationToken).ConfigureAwait(false)
            : model.Code;
        if (!autoCode)
        {
            await EnsureCodeIsFreeAsync(context, code, null, cancellationToken).ConfigureAwait(false);
        }

        int decimals = await GetUnitDecimalsAsync(context, model.BaseUnitId, cancellationToken).ConfigureAwait(false);
        await ValidateReferencesAsync(context, model, cancellationToken).ConfigureAwait(false);

        // Баркод: въведеният се проверява за уникалност, а при празен се дава автоматичен вътрешен EAN-13 (200…), ако е включено.
        string? barcode = string.IsNullOrWhiteSpace(model.Barcode) ? null : model.Barcode.Trim();
        bool autoBarcode = barcode is null && await AutoCodes.IsAutoBarcodeEnabledAsync(context, cancellationToken).ConfigureAwait(false);
        if (barcode is not null)
        {
            await EnsureBarcodeIsFreeAsync(context, barcode, cancellationToken).ConfigureAwait(false);
        }
        else if (autoBarcode)
        {
            barcode = await AutoCodes.NextBarcodeAsync(context, cancellationToken).ConfigureAwait(false);
        }

        var product = new Product(code, model.Name, model.BaseUnitId, model.CategoryId);
        Apply(product, model, decimals, hasMovements: false);
        if (barcode is not null)
        {
            product.AddBarcode(barcode, null, isPrimary: true);
        }

        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        IReadOnlyList<PriceHistory> history = product.ChangePrices(purchasePrice, salePrice, nowUtc, _currentUser.UserId, "Начални цени");
        context.Products.Add(product);
        await AutoCodes.SaveNewAsync(
                context,
                autoCode || autoBarcode,
                async () =>
                {
                    // Друг потребител е взел същия автоматичен код или баркод: вземат се следващите свободни.
                    if (autoCode)
                    {
                        product.ChangeCode(await NextCodeAsync(context, cancellationToken).ConfigureAwait(false));
                    }

                    if (autoBarcode && product.PrimaryBarcode is string taken)
                    {
                        product.RemoveBarcode(taken);
                        product.AddBarcode(await AutoCodes.NextBarcodeAsync(context, cancellationToken).ConfigureAwait(false), null, isPrimary: true);
                    }
                },
                cancellationToken)
            .ConfigureAwait(false);

        foreach (PriceHistory entry in history)
        {
            context.PriceHistory.Add(new PriceHistory(
                product.Id, entry.Kind, entry.OldPrice, entry.NewPrice, entry.ChangedAtUtc, entry.ChangedByUserId, entry.Reason));
        }

        await _audit.AddAsync(context, AuditActions.Create, EntityType, product.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            newValues: new { product.Code, product.Name, Barcode = product.PrimaryBarcode, purchasePrice, salePrice }, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        return product.Id;
    }

    public async Task UpdateAsync(long productId, long expectedVersion, ProductEditModel model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.Edit), cancellationToken).ConfigureAwait(false);

        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        Product product = await LoadAsync(context, productId, expectedVersion, cancellationToken).ConfigureAwait(false);
        ProductEditModel before = ToModel(product);

        // Изтрит код при редакция означава „без промяна“, а не нов автоматичен код.
        if (AutoCodes.IsAuto(model.Code))
        {
            model = model with { Code = product.Code };
        }

        await EnsureCodeIsFreeAsync(context, model.Code, productId, cancellationToken).ConfigureAwait(false);
        await ValidateReferencesAsync(context, model, cancellationToken).ConfigureAwait(false);
        bool hasMovements = await HasMovementsAsync(context, productId, cancellationToken).ConfigureAwait(false);

        if (model.BaseUnitId != product.BaseUnitId)
        {
            product.ChangeBaseUnit(model.BaseUnitId, hasMovements);
        }

        int decimals = await GetUnitDecimalsAsync(context, model.BaseUnitId, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(Codes.Normalize(model.Code), product.NormalizedCode, StringComparison.Ordinal) || model.Code.Trim() != product.Code)
        {
            product.ChangeCode(model.Code);
        }

        Apply(product, model, decimals, hasMovements);
        await _audit.AddAsync(context, AuditActions.Update, EntityType, Id(productId), before, model, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ChangePricesAsync(long productId, long expectedVersion, decimal purchasePrice, decimal salePrice, string? reason, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        Product product = await LoadAsync(context, productId, expectedVersion, cancellationToken).ConfigureAwait(false);
        var before = new { product.PurchasePrice, product.SalePrice };
        IReadOnlyList<PriceHistory> history = product.ChangePrices(
            purchasePrice, salePrice, _timeProvider.GetUtcNow().UtcDateTime, _currentUser.UserId, reason);
        if (history.Count == 0)
        {
            return;
        }

        context.PriceHistory.AddRange(history);
        await _audit.AddAsync(context, AuditActions.PriceChange, EntityType, Id(productId), before,
            new { product.PurchasePrice, product.SalePrice }, reason, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task AddUnitAsync(long productId, long unitId, decimal factor, bool isDefaultForPurchase, bool isDefaultForSale, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        await GetUnitDecimalsAsync(context, unitId, cancellationToken).ConfigureAwait(false);
        Product product = await LoadWithChildrenAsync(context, productId, cancellationToken).ConfigureAwait(false);
        product.AddUnit(unitId, factor, isDefaultForPurchase, isDefaultForSale);
        context.MarkChanged(product, _timeProvider.GetUtcNow().UtcDateTime, _currentUser.UserId);
        await _audit.AddAsync(context, AuditActions.Update, EntityType, Id(productId),
            newValues: new { AddedUnitId = unitId, factor }, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveUnitAsync(long productId, long unitId, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        Product product = await LoadWithChildrenAsync(context, productId, cancellationToken).ConfigureAwait(false);
        ProductUnit? unit = product.Units.FirstOrDefault(u => u.UnitId == unitId);
        if (unit is not null && await context.StockDocumentLines.AnyAsync(l => l.ProductUnitId == unit.Id, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException("Мерната единица е използвана в складови документи и не може да бъде премахната.");
        }

        product.RemoveUnit(unitId);
        context.MarkChanged(product, _timeProvider.GetUtcNow().UtcDateTime, _currentUser.UserId);
        await _audit.AddAsync(context, AuditActions.Update, EntityType, Id(productId),
            oldValues: new { RemovedUnitId = unitId }, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task AddBarcodeAsync(long productId, string barcode, long? productUnitId, bool isPrimary, CancellationToken cancellationToken = default)
    {
        await EnsureBarcodePermissionAsync(cancellationToken).ConfigureAwait(false);
        ArgumentException.ThrowIfNullOrWhiteSpace(barcode);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        string code = barcode.Trim();
        var owner = await context.ProductBarcodes
            .Where(b => b.Code == code)
            .Join(context.Products, b => b.ProductId, p => p.Id, (_, p) => new { p.Id, p.Code })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (owner is not null)
        {
            throw new DomainException($"Баркодът {code} вече се използва от артикул {owner.Code}.");
        }

        Product product = await LoadWithChildrenAsync(context, productId, cancellationToken).ConfigureAwait(false);
        if (productUnitId is long unitRowId && product.Units.All(u => u.Id != unitRowId))
        {
            throw new DomainException("Мерната единица на баркода не принадлежи на артикула.");
        }

        ProductBarcode added = product.AddBarcode(code, productUnitId, isPrimary);
        context.MarkChanged(product, _timeProvider.GetUtcNow().UtcDateTime, _currentUser.UserId);
        await _audit.AddAsync(context, AuditActions.Update, EntityType, Id(productId),
            newValues: new { AddedBarcode = code }, cancellationToken: cancellationToken).ConfigureAwait(false);
        await SaveWithPrimarySwapAsync(context, added, cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveBarcodeAsync(long productId, string barcode, CancellationToken cancellationToken = default)
    {
        await EnsureBarcodePermissionAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        Product product = await LoadWithChildrenAsync(context, productId, cancellationToken).ConfigureAwait(false);
        product.RemoveBarcode(barcode);
        context.MarkChanged(product, _timeProvider.GetUtcNow().UtcDateTime, _currentUser.UserId);
        await _audit.AddAsync(context, AuditActions.Update, EntityType, Id(productId),
            oldValues: new { RemovedBarcode = barcode }, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetPrimaryBarcodeAsync(long productId, string barcode, CancellationToken cancellationToken = default)
    {
        await EnsureBarcodePermissionAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        Product product = await LoadWithChildrenAsync(context, productId, cancellationToken).ConfigureAwait(false);
        product.SetPrimaryBarcode(barcode);
        context.MarkChanged(product, _timeProvider.GetUtcNow().UtcDateTime, _currentUser.UserId);
        ProductBarcode primary = product.Barcodes.Single(b => b.IsPrimary);
        await SaveWithPrimarySwapAsync(context, primary, cancellationToken).ConfigureAwait(false);
    }

    public async Task SetActiveAsync(long productId, long expectedVersion, bool isActive, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        Product product = await LoadAsync(context, productId, expectedVersion, cancellationToken).ConfigureAwait(false);
        if (isActive)
        {
            product.Activate();
        }
        else
        {
            product.Deactivate(await HasOpenOperationsAsync(context, productId, cancellationToken).ConfigureAwait(false));
        }

        await _audit.AddAsync(context, isActive ? AuditActions.Activate : AuditActions.Deactivate, EntityType, Id(productId),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(long productId, long expectedVersion, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        Product product = await LoadWithChildrenAsync(context, productId, cancellationToken).ConfigureAwait(false);
        context.ExpectVersion(product, expectedVersion);
        string inUseMessage = $"Артикул {product.Code} „{product.Name}“ вече е използван в складови документи или наличности и не може да бъде изтрит, " +
                              "за да се запази историята на движенията. Можете да го деактивирате.";
        if (await IsUsedAsync(context, productId, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException(inUseMessage);
        }

        // Мерните единици и баркодовете са част от самия артикул. Историята на цените се премахва изрично (без каскада),
        // а журналът пази описание на изтрития артикул.
        List<PriceHistory> prices = await context.PriceHistory.Where(p => p.ProductId == productId).ToListAsync(cancellationToken).ConfigureAwait(false);
        context.PriceHistory.RemoveRange(prices);
        context.Products.Remove(product);
        await _audit.AddAsync(context, AuditActions.Delete, EntityType, Id(productId),
            oldValues: new { product.Code, product.Name, product.CategoryId, Barcodes = product.Barcodes.Select(b => b.Code).ToList() },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveDeletionAsync(inUseMessage, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Истина, ако артикулът участва в каквато и да е складова история.</summary>
    internal static async Task<bool> IsUsedAsync(IWarehouseDbContext context, long productId, CancellationToken cancellationToken) =>
        await context.StockDocumentLines.AnyAsync(l => l.ProductId == productId, cancellationToken).ConfigureAwait(false)
        || await context.StockMovements.AnyAsync(m => m.ProductId == productId, cancellationToken).ConfigureAwait(false)
        || await context.StockBalances.AnyAsync(b => b.ProductId == productId, cancellationToken).ConfigureAwait(false)
        || await context.CostLayers.AnyAsync(c => c.ProductId == productId, cancellationToken).ConfigureAwait(false)
        || await context.Reservations.AnyAsync(r => r.ProductId == productId, cancellationToken).ConfigureAwait(false)
        || await context.Batches.AnyAsync(b => b.ProductId == productId, cancellationToken).ConfigureAwait(false)
        || await context.SerialNumbers.AnyAsync(n => n.ProductId == productId, cancellationToken).ConfigureAwait(false)
        || await context.InventoryLines.AnyAsync(l => l.ProductId == productId, cancellationToken).ConfigureAwait(false);

    /// <summary>Правило П10: незавършени документи, активни резервации или ненулева наличност.</summary>
    internal static async Task<bool> HasOpenOperationsAsync(IWarehouseDbContext context, long productId, CancellationToken cancellationToken)
    {
        bool openDocuments = await context.StockDocumentLines
            .Where(l => l.ProductId == productId)
            .Join(context.StockDocuments, l => l.DocumentId, d => d.Id, (_, d) => d.Status)
            .AnyAsync(s => s == DocumentStatus.Draft || s == DocumentStatus.Confirmed, cancellationToken)
            .ConfigureAwait(false);
        if (openDocuments)
        {
            return true;
        }

        bool activeReservations = await context.Reservations
            .AnyAsync(r => r.ProductId == productId && r.Status == ReservationStatus.Active, cancellationToken)
            .ConfigureAwait(false);
        if (activeReservations)
        {
            return true;
        }

        List<decimal> quantities = await context.StockBalances
            .Where(b => b.ProductId == productId)
            .Select(b => b.Quantity)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return quantities.Any(q => q != 0);
    }

    internal static Task<bool> HasMovementsAsync(IWarehouseDbContext context, long productId, CancellationToken cancellationToken) =>
        context.StockMovements.AnyAsync(m => m.ProductId == productId, cancellationToken);

    private static void Apply(Product product, ProductEditModel model, int baseUnitDecimals, bool hasMovements)
    {
        product.UpdateDetails(
            model.Name,
            model.ShortName,
            model.Description,
            model.CategoryId,
            model.CatalogNumber,
            model.Manufacturer,
            model.DefaultSupplierId,
            model.TaxGroupId);
        product.SetImage(model.ImagePath);
        product.SetStockLimits(model.MinQuantity, model.MaxQuantity, model.ReorderPoint);
        product.ConfigureTracking(model.TracksBatches, model.TracksSerialNumbers, model.TracksExpiry, hasMovements, baseUnitDecimals);
    }

    private static ProductEditModel ToModel(Product product) => new()
    {
        Code = product.Code,
        Name = product.Name,
        ShortName = product.ShortName,
        Description = product.Description,
        CategoryId = product.CategoryId,
        BaseUnitId = product.BaseUnitId,
        CatalogNumber = product.CatalogNumber,
        Manufacturer = product.Manufacturer,
        DefaultSupplierId = product.DefaultSupplierId,
        TaxGroupId = product.TaxGroupId,
        MinQuantity = product.MinQuantity,
        MaxQuantity = product.MaxQuantity,
        ReorderPoint = product.ReorderPoint,
        ImagePath = product.ImagePath,
        TracksBatches = product.TracksBatches,
        TracksSerialNumbers = product.TracksSerialNumbers,
        TracksExpiry = product.TracksExpiry,
    };

    private static Task<string> NextCodeAsync(IWarehouseDbContext context, CancellationToken cancellationToken) =>
        AutoCodes.NextAsync(context, CodeSeries.Products, context.Products.Select(p => p.NormalizedCode), cancellationToken);

    private static async Task EnsureBarcodeIsFreeAsync(IWarehouseDbContext context, string barcode, CancellationToken cancellationToken)
    {
        Guard.Required(barcode, "Баркод", ProductBarcode.MaxCodeLength);
        var owner = await context.ProductBarcodes
            .Where(b => b.Code == barcode)
            .Join(context.Products, b => b.ProductId, p => p.Id, (_, p) => new { p.Code, p.Name })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (owner is not null)
        {
            throw new DomainException($"Баркодът {barcode} вече се използва от артикул {owner.Code} „{owner.Name}“.");
        }
    }

    private static async Task EnsureCodeIsFreeAsync(IWarehouseDbContext context, string code, long? exceptId, CancellationToken cancellationToken)
    {
        string normalized = Codes.Normalize(Guard.Required(code, "Код", Product.MaxCodeLength));
        bool taken = await context.Products
            .AnyAsync(p => p.NormalizedCode == normalized && p.Id != exceptId, cancellationToken)
            .ConfigureAwait(false);
        if (taken)
        {
            throw new DomainException($"Вече има артикул с код {code.Trim()}.");
        }
    }

    private static async Task<int> GetUnitDecimalsAsync(IWarehouseDbContext context, long unitId, CancellationToken cancellationToken)
    {
        var unit = await context.UnitsOfMeasure
            .Where(u => u.Id == unitId)
            .Select(u => new { u.DecimalPlaces, u.IsActive })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (unit is null || !unit.IsActive)
        {
            throw new DomainException("Мерната единица не съществува или е неактивна.");
        }

        return unit.DecimalPlaces;
    }

    private static async Task ValidateReferencesAsync(IWarehouseDbContext context, ProductEditModel model, CancellationToken cancellationToken)
    {
        if (model.CategoryId is long categoryId
            && !await context.ProductCategories.AnyAsync(c => c.Id == categoryId, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException("Категорията не съществува.");
        }

        if (model.DefaultSupplierId is long supplierId
            && !await context.BusinessPartners.AnyAsync(p => p.Id == supplierId && p.IsSupplier, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException("Доставчикът по подразбиране не съществува или не е доставчик.");
        }

        if (model.TaxGroupId is long taxGroupId
            && !await context.TaxGroups.AnyAsync(t => t.Id == taxGroupId, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException("Данъчната група не съществува.");
        }
    }

    private static async Task<Product> LoadAsync(IWarehouseDbContext context, long productId, long expectedVersion, CancellationToken cancellationToken)
    {
        Product product = (await context.Products.FirstOrDefaultAsync(p => p.Id == productId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Артикулът не е намерен.");
        context.ExpectVersion(product, expectedVersion);
        return product;
    }

    private static async Task<Product> LoadWithChildrenAsync(IWarehouseDbContext context, long productId, CancellationToken cancellationToken) =>
        (await context.Products
            .Include(p => p.Units)
            .Include(p => p.Barcodes)
            .FirstOrDefaultAsync(p => p.Id == productId, cancellationToken)
            .ConfigureAwait(false))
        .OrNotFound("Артикулът не е намерен.");

    /// <summary>
    /// Уникалният индекс „един основен баркод на артикул“ се проверява за всяка SQL команда поотделно.
    /// Затова първо се записва премахването на стария основен баркод, а после маркирането на новия, в една транзакция.
    /// </summary>
    private static async Task SaveWithPrimarySwapAsync(IWarehouseDbContext context, ProductBarcode barcode, CancellationToken cancellationToken)
    {
        if (!barcode.IsPrimary)
        {
            await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var isPrimary = context.Entry(barcode).Property(b => b.IsPrimary);
        isPrimary.CurrentValue = false;
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        isPrimary.CurrentValue = true;
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task EnsureBarcodePermissionAsync(CancellationToken cancellationToken)
    {
        UserAccess access = await _permissions.GetAccessAsync(cancellationToken).ConfigureAwait(false);
        if (!access.Has(Code(Resources.Products, Operations.Edit)) && !access.Has(Code(Resources.Products, Operations.ManageBarcodes)))
        {
            throw new AccessDeniedException("Нямате право да променяте баркодовете.");
        }
    }

    private static string Id(long id) => id.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
