using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Security;
using Warehouse.Domain.Documents;
using Warehouse.Domain.Enums;

namespace Warehouse.Application.Reports;

/// <summary>Данни за артикул, нужни на справките.</summary>
internal sealed record ReportProduct(
    long Id,
    string Code,
    string Name,
    long? CategoryId,
    string CategoryName,
    string UnitCode,
    decimal MinQuantity,
    decimal ReorderPoint,
    decimal? MaxQuantity,
    decimal PurchasePrice,
    decimal SalePrice,
    long? DefaultSupplierId,
    bool IsActive);

/// <summary>
/// Обща среда на една справка: контекст на базата, права, достъпни складове и справочници (артикули, складове, места,
/// партиди, контрагенти, потребители), заредени еднократно при поискване.
/// </summary>
internal sealed class ReportContext
{
    private Dictionary<long, ReportProduct>? _products;
    private Dictionary<long, string>? _warehouses;
    private Dictionary<long, string>? _locations;
    private Dictionary<long, (string Number, DateOnly? Expiry)>? _batches;
    private Dictionary<long, string>? _serials;
    private Dictionary<long, string>? _partners;
    private Dictionary<long, string>? _users;
    private Dictionary<long, long?>? _categoryParents;

    public ReportContext(IWarehouseDbContext db, UserAccess access, IReadOnlyList<long> accessibleWarehouseIds, DateOnly today, TimeZoneInfo timeZone)
    {
        Db = db;
        Access = access;
        AccessibleWarehouseIds = accessibleWarehouseIds;
        Today = today;
        TimeZone = timeZone;
    }

    public IWarehouseDbContext Db { get; }

    public UserAccess Access { get; }

    public IReadOnlyList<long> AccessibleWarehouseIds { get; }

    public DateOnly Today { get; }

    public TimeZoneInfo TimeZone { get; }

    /// <summary>Складовете, по които се прави справката: избраният (ако е достъпен) или всички достъпни.</summary>
    public List<long> WarehouseIds(ReportParameters parameters)
    {
        if (parameters.WarehouseId is long id)
        {
            return AccessibleWarehouseIds.Contains(id) ? new List<long> { id } : new List<long>();
        }

        return AccessibleWarehouseIds.ToList();
    }

    public DateOnly From(ReportParameters parameters) => parameters.FromDate ?? new DateOnly(Today.Year, Today.Month, 1);

    public DateOnly To(ReportParameters parameters) => parameters.ToDate ?? Today;

    public DateTime ToLocal(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZone);

    public async Task<IReadOnlyDictionary<long, ReportProduct>> ProductsAsync(CancellationToken cancellationToken)
    {
        if (_products is null)
        {
            var categories = await Db.ProductCategories.AsNoTracking().Select(c => new { c.Id, c.Name, c.ParentId }).ToListAsync(cancellationToken).ConfigureAwait(false);
            _categoryParents = categories.ToDictionary(c => c.Id, c => c.ParentId);
            Dictionary<long, string> categoryNames = categories.ToDictionary(c => c.Id, c => c.Name);
            Dictionary<long, string> units = await Db.UnitsOfMeasure.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Code, cancellationToken).ConfigureAwait(false);
            var rows = await Db.Products.AsNoTracking()
                .Select(p => new
                {
                    p.Id, p.Code, p.Name, p.CategoryId, p.BaseUnitId, p.MinQuantity, p.ReorderPoint, p.MaxQuantity,
                    p.PurchasePrice, p.SalePrice, p.DefaultSupplierId, p.IsActive,
                })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            _products = rows.ToDictionary(
                p => p.Id,
                p => new ReportProduct(
                    p.Id, p.Code, p.Name, p.CategoryId,
                    p.CategoryId is long c && categoryNames.TryGetValue(c, out string? name) ? name : string.Empty,
                    units.GetValueOrDefault(p.BaseUnitId, string.Empty),
                    p.MinQuantity, p.ReorderPoint, p.MaxQuantity, p.PurchasePrice, p.SalePrice, p.DefaultSupplierId, p.IsActive));
        }

        return _products;
    }

    /// <summary>Филтър по артикул и категория (включително подкатегориите).</summary>
    public async Task<Func<long, bool>> ProductFilterAsync(ReportParameters parameters, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<long, ReportProduct> products = await ProductsAsync(cancellationToken).ConfigureAwait(false);
        if (parameters.ProductId is long productId)
        {
            return id => id == productId;
        }

        if (parameters.CategoryId is long categoryId)
        {
            return id => products.TryGetValue(id, out ReportProduct? product) && IsInCategory(product.CategoryId, categoryId);
        }

        return _ => true;
    }

    public async Task<string> WarehouseAsync(long? id, CancellationToken cancellationToken)
    {
        if (id is not long value)
        {
            return string.Empty;
        }

        _warehouses ??= await Db.Warehouses.AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.Code + " – " + w.Name, cancellationToken).ConfigureAwait(false);
        return _warehouses.GetValueOrDefault(value, string.Empty);
    }

    public async Task<string> LocationAsync(long? id, CancellationToken cancellationToken)
    {
        if (id is not long value)
        {
            return string.Empty;
        }

        _locations ??= await Db.StorageLocations.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.FullCode, cancellationToken).ConfigureAwait(false);
        return _locations.GetValueOrDefault(value, string.Empty);
    }

    public async Task<(string Number, DateOnly? Expiry)> BatchAsync(long? id, CancellationToken cancellationToken)
    {
        if (id is not long value)
        {
            return (string.Empty, null);
        }

        if (_batches is null)
        {
            var batches = await Db.Batches.AsNoTracking().Select(b => new { b.Id, b.BatchNumber, b.ExpiryDate }).ToListAsync(cancellationToken).ConfigureAwait(false);
            _batches = batches.ToDictionary(b => b.Id, b => (b.BatchNumber, b.ExpiryDate));
        }

        return _batches.GetValueOrDefault(value, (string.Empty, null));
    }

    public async Task<string> SerialAsync(long? id, CancellationToken cancellationToken)
    {
        if (id is not long value)
        {
            return string.Empty;
        }

        _serials ??= await Db.SerialNumbers.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Serial, cancellationToken).ConfigureAwait(false);
        return _serials.GetValueOrDefault(value, string.Empty);
    }

    public async Task<string> PartnerAsync(long? id, CancellationToken cancellationToken)
    {
        if (id is not long value)
        {
            return string.Empty;
        }

        _partners ??= await Db.BusinessPartners.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code + " – " + p.Name, cancellationToken).ConfigureAwait(false);
        return _partners.GetValueOrDefault(value, string.Empty);
    }

    public async Task<string> UserAsync(long? id, CancellationToken cancellationToken)
    {
        if (id is not long value)
        {
            return string.Empty;
        }

        _users ??= await Db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.UserName, cancellationToken).ConfigureAwait(false);
        return _users.GetValueOrDefault(value, string.Empty);
    }

    public static string DocumentTypeName(DocumentType type) => DocumentTypeRules.For(type).DisplayName;

    public static string DocumentStatusName(DocumentStatus status) => status switch
    {
        DocumentStatus.Draft => "Чернова",
        DocumentStatus.Confirmed => "Потвърден",
        DocumentStatus.Posted => "Приключен",
        DocumentStatus.Cancelled => "Анулиран",
        DocumentStatus.Reversed => "Сторниран",
        _ => status.ToString(),
    };

    public static string StatusName(StockStatus status) => status switch
    {
        StockStatus.Available => "Налична",
        StockStatus.Reserved => "Резервирана",
        StockStatus.Blocked => "Блокирана",
        StockStatus.Damaged => "Повредена",
        StockStatus.UnderInspection => "За проверка",
        StockStatus.Scrapped => "Бракувана",
        _ => status.ToString(),
    };

    public static string SerialStatusName(SerialNumberStatus status) => status switch
    {
        SerialNumberStatus.InStock => "В наличност",
        SerialNumberStatus.Issued => "Изписан",
        SerialNumberStatus.Scrapped => "Бракуван",
        _ => status.ToString(),
    };

    public static string Period(DateOnly from, DateOnly to) =>
        string.Create(CultureInfo.InvariantCulture, $"Период: {from:dd.MM.yyyy} – {to:dd.MM.yyyy}");

    private bool IsInCategory(long? categoryId, long root)
    {
        long? current = categoryId;
        var visited = new HashSet<long>();
        while (current is long id && visited.Add(id))
        {
            if (id == root)
            {
                return true;
            }

            current = _categoryParents!.GetValueOrDefault(id);
        }

        return false;
    }
}
