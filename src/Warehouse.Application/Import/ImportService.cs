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
using Warehouse.Application.Posting;
using Warehouse.Application.Reports;
using Warehouse.Application.Security;
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Common;
using Warehouse.Domain.Documents;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Partners;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Application.Import;

/// <summary>
/// Импорт на категории, артикули, контрагенти, начални наличности, цени и баркодове от CSV и Excel.
/// Преди записа всички редове се проверяват. Записът е „всичко или нищо“: при грешка по време на записа
/// транзакцията се отменя и в базата не остават частични данни.
/// </summary>
public interface IImportService
{
    IReadOnlyList<ImportField> GetFields(ImportKind kind);

    /// <summary>Проверява данните без да записва нищо.</summary>
    Task<ImportCheckResult> ValidateAsync(ImportRequest request, CancellationToken cancellationToken = default);

    /// <summary>Проверява и записва данните. Ако проверката не позволява импорт, не записва нищо.</summary>
    Task<ImportResult> ImportAsync(ImportRequest request, CancellationToken cancellationToken = default);
}

internal sealed class ImportService : IImportService
{
    private const string StatusCreated = "Създаден";
    private const string StatusUpdated = "Обновен";
    private const string StatusUnchanged = "Без промяна";
    private const string StatusError = "Грешка";
    private const string StatusSkipped = "Пропуснат";

    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly IPermissionService _permissions;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUserContext _currentUser;
    private readonly IStockPostingService _posting;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ImportService> _logger;

    public ImportService(
        IWarehouseDbContextFactory contextFactory,
        IPermissionService permissions,
        IAuditWriter audit,
        ICurrentUserContext currentUser,
        IStockPostingService posting,
        TimeProvider timeProvider,
        ILogger<ImportService> logger)
    {
        _contextFactory = contextFactory;
        _permissions = permissions;
        _audit = audit;
        _currentUser = currentUser;
        _posting = posting;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public IReadOnlyList<ImportField> GetFields(ImportKind kind) => ImportKinds.Fields(kind);

    public async Task<ImportCheckResult> ValidateAsync(ImportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        UserAccess access = await EnsurePermissionsAsync(request.Kind, cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        ImportPlan plan = await PrepareAsync(context, request, access, cancellationToken).ConfigureAwait(false);
        return plan.ToCheck(request.Options.SkipInvalidRows);
    }

    public async Task<ImportResult> ImportAsync(ImportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        UserAccess access = await EnsurePermissionsAsync(request.Kind, cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        ImportPlan plan = await PrepareAsync(context, request, access, cancellationToken).ConfigureAwait(false);
        ImportCheckResult check = plan.ToCheck(request.Options.SkipInvalidRows);
        if (!check.CanImport)
        {
            if (check.Errors.Count == 0)
            {
                plan.Critical("Във файла няма редове за импорт.");
            }

            return BuildResult(request, plan, imported: false, documentNumber: null);
        }

        string? documentNumber;
        try
        {
            if (plan.UsesOwnTransaction)
            {
                documentNumber = await plan.Apply(context, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                documentNumber = await plan.Apply(context, cancellationToken).ConfigureAwait(false);
                await WriteAuditAsync(context, request, plan, documentNumber, cancellationToken).ConfigureAwait(false);
                await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(ex, "Импортът на {Kind} от {Source} е прекъснат при записа.", request.Kind, request.Data.SourceName);
            throw new DomainException("Импортът е прекъснат при записа в базата данни. Нищо не е записано. " + ex.GetBaseException().Message, ex);
        }

        _logger.LogInformation("Импорт на {Kind} от {Source}: {Created} нови, {Updated} обновени, {Skipped} пропуснати.",
            request.Kind, request.Data.SourceName, plan.Created, plan.Updated, plan.InvalidRowCount);
        return BuildResult(request, plan, imported: true, documentNumber);
    }

    private async Task<UserAccess> EnsurePermissionsAsync(ImportKind kind, CancellationToken cancellationToken)
    {
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Import, Operations.Run), cancellationToken).ConfigureAwait(false);
        switch (kind)
        {
            case ImportKind.Categories:
            case ImportKind.Products:
            case ImportKind.Prices:
                await _permissions.EnsureAsync(Code(Resources.Products, Operations.Edit), cancellationToken).ConfigureAwait(false);
                break;
            case ImportKind.Partners:
                await _permissions.EnsureAsync(Code(Resources.Partners, Operations.Edit), cancellationToken).ConfigureAwait(false);
                break;
            case ImportKind.Barcodes:
                if (!access.Has(Code(Resources.Products, Operations.Edit)) && !access.Has(Code(Resources.Products, Operations.ManageBarcodes)))
                {
                    throw new AccessDeniedException("Нямате право да променяте баркодовете.");
                }

                break;
            case ImportKind.OpeningStock:
                await DocumentAccess.EnsureAsync(_permissions, DocumentType.InternalReceipt, Operations.Edit, cancellationToken).ConfigureAwait(false);
                await DocumentAccess.EnsureAsync(_permissions, DocumentType.InternalReceipt, Operations.Post, cancellationToken).ConfigureAwait(false);
                break;
            default:
                throw new DomainException("Непознат вид импорт.");
        }

        return access;
    }

    private async Task<ImportPlan> PrepareAsync(IWarehouseDbContext context, ImportRequest request, UserAccess access, CancellationToken cancellationToken)
    {
        var plan = new ImportPlan(request.Data.Rows.Count);
        List<ImportRow> rows = ReadRows(request, plan);
        if (plan.HasCritical)
        {
            return plan;
        }

        switch (request.Kind)
        {
            case ImportKind.Categories:
                await PrepareCategoriesAsync(context, rows, plan, cancellationToken).ConfigureAwait(false);
                break;
            case ImportKind.Products:
                await PrepareProductsAsync(context, rows, plan, cancellationToken).ConfigureAwait(false);
                break;
            case ImportKind.Partners:
                await PreparePartnersAsync(context, rows, plan, cancellationToken).ConfigureAwait(false);
                break;
            case ImportKind.Prices:
                await PreparePricesAsync(context, rows, plan, cancellationToken).ConfigureAwait(false);
                break;
            case ImportKind.Barcodes:
                await PrepareBarcodesAsync(context, rows, plan, cancellationToken).ConfigureAwait(false);
                break;
            case ImportKind.OpeningStock:
                await PrepareOpeningStockAsync(context, request, rows, plan, access, cancellationToken).ConfigureAwait(false);
                break;
            default:
                plan.Critical("Непознат вид импорт.");
                break;
        }

        return plan;
    }

    /// <summary>Чете редовете според съпоставянето и проверява задължителните полета.</summary>
    private static List<ImportRow> ReadRows(ImportRequest request, ImportPlan plan)
    {
        IReadOnlyList<ImportField> fields = ImportKinds.Fields(request.Kind);
        TabularData data = request.Data;
        if (data.Rows.Count == 0)
        {
            plan.Critical("Във файла няма редове с данни.");
        }

        if (data.Rows.Count > TabularData.MaxRows)
        {
            plan.Critical($"Файлът съдържа {data.Rows.Count} реда. Най-много {TabularData.MaxRows} реда могат да се импортират наведнъж.");
        }

        var mapping = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach ((string key, int index) in request.Mapping)
        {
            if (fields.All(f => f.Key != key))
            {
                continue;
            }

            if (index < 0 || index >= data.Headers.Count)
            {
                plan.Critical($"Колоната за полето „{fields.First(f => f.Key == key).Header}“ не съществува във файла.");
                continue;
            }

            mapping[key] = index;
        }

        foreach (ImportField field in fields.Where(f => f.Required && !mapping.ContainsKey(f.Key)))
        {
            plan.Critical($"Задължителното поле „{field.Header}“ не е съпоставено с колона от файла.");
        }

        foreach (IGrouping<int, KeyValuePair<string, int>> duplicate in mapping.GroupBy(m => m.Value).Where(g => g.Count() > 1))
        {
            plan.Critical($"Колоната „{data.Headers[duplicate.Key]}“ е съпоставена с повече от едно поле.");
        }

        var rows = new List<ImportRow>(data.Rows.Count);
        if (plan.HasCritical)
        {
            return rows;
        }

        for (int i = 0; i < data.Rows.Count; i++)
        {
            var values = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach ((string key, int index) in mapping)
            {
                values[key] = data.Cell(i, index);
            }

            if (values.Values.All(v => v is null))
            {
                // Напълно празен ред (напр. в края на Excel лист) се пропуска без грешка.
                plan.IgnoreEmptyRow();
                continue;
            }

            var row = new ImportRow(TabularData.FileRowNumber(i), values);
            foreach (ImportField field in fields.Where(f => f.Required && row.Get(f.Key) is null))
            {
                plan.Error(row.Number, field.Header, $"Полето „{field.Header}“ е задължително.");
            }

            rows.Add(row);
        }

        return rows;
    }

    // ---------------- Категории ----------------

    private static async Task PrepareCategoriesAsync(IWarehouseDbContext context, List<ImportRow> rows, ImportPlan plan, CancellationToken cancellationToken)
    {
        CategoryLookup existing = await CategoryLookup.LoadAsync(context, cancellationToken).ConfigureAwait(false);
        var pending = new List<CategoryEntry>();
        foreach (ImportRow row in rows.Where(r => plan.IsValid(r.Number)))
        {
            string name = row.Get(ImportKinds.Name)!;
            string? description = row.Get(ImportKinds.Description);
            try
            {
                _ = new ProductCategory(name, null, description);
            }
            catch (DomainException ex)
            {
                plan.Error(row.Number, "Наименование", ex.Message);
                continue;
            }

            if (name.Contains('/', StringComparison.Ordinal))
            {
                plan.Error(row.Number, "Наименование", "Името на категорията не може да съдържа „/“.");
                continue;
            }

            pending.Add(new CategoryEntry(row, name.Trim(), row.Get(ImportKinds.Parent), description));
        }

        var resolved = new List<CategoryEntry>();
        var newPaths = new Dictionary<string, CategoryEntry>(StringComparer.Ordinal);
        bool progress = true;
        while (progress)
        {
            progress = false;
            foreach (CategoryEntry entry in pending.Where(e => !e.Resolved && !e.Failed))
            {
                string? parentPath = null;
                if (entry.ParentText is null)
                {
                    parentPath = string.Empty;
                }
                else
                {
                    (long? existingId, string? existingError) = existing.Resolve(entry.ParentText);
                    if (existingId is long id)
                    {
                        entry.ParentId = id;
                        parentPath = existing.PathOf(id);
                    }
                    else if (FindNewParent(entry.ParentText, resolved) is { } parentEntry)
                    {
                        entry.ParentEntry = parentEntry;
                        parentPath = parentEntry.Path;
                    }
                    else if (existingError is not null)
                    {
                        plan.Error(entry.Row.Number, "Родителска категория", existingError);
                        entry.Failed = true;
                        continue;
                    }
                    else if (pending.Any(p => !p.Resolved && !p.Failed && p != entry && CategoryLookup.Matches(CategoryLookup.LastSegment(entry.ParentText), p.Name)))
                    {
                        // Родителят е ред от файла, който още не е разрешен; ще се опита отново.
                        continue;
                    }
                }

                if (parentPath is null)
                {
                    plan.Error(entry.Row.Number, "Родителска категория", $"Родителската категория „{entry.ParentText}“ не е намерена.");
                    entry.Failed = true;
                    continue;
                }

                entry.Path = parentPath.Length == 0 ? entry.Name : parentPath + CategoryLookup.Separator + entry.Name;
                string key = CategoryLookup.NormalizePath(entry.Path);
                if (existing.HasPath(key) || newPaths.ContainsKey(key))
                {
                    plan.Error(entry.Row.Number, "Наименование", $"Категория „{entry.Path}“ вече съществува.");
                    entry.Failed = true;
                    continue;
                }

                newPaths[key] = entry;
                entry.Resolved = true;
                resolved.Add(entry);
                progress = true;
            }
        }

        foreach (CategoryEntry entry in pending.Where(e => !e.Resolved && !e.Failed))
        {
            plan.Error(entry.Row.Number, "Родителска категория", $"Родителската категория „{entry.ParentText}“ не е намерена или е с грешка.");
        }

        foreach (CategoryEntry entry in resolved)
        {
            plan.Planned(entry.Row.Number, entry.Path, StatusCreated);
        }

        plan.Apply = async (ctx, ct) =>
        {
            foreach (CategoryEntry entry in resolved.Where(e => plan.IsValid(e.Row.Number) && (e.ParentEntry is null || e.ParentEntry.CreatedId is not null)))
            {
                long? parentId = entry.ParentId ?? entry.ParentEntry?.CreatedId;
                var category = new ProductCategory(entry.Name, parentId, entry.Description);
                ctx.ProductCategories.Add(category);
                await ctx.SaveWithConcurrencyAsync(ct).ConfigureAwait(false);
                entry.CreatedId = category.Id;
                plan.Created++;
            }

            return null;
        };
    }

    private static CategoryEntry? FindNewParent(string parentText, List<CategoryEntry> resolved)
    {
        string key = CategoryLookup.NormalizePath(parentText);
        CategoryEntry? byPath = resolved.FirstOrDefault(r => CategoryLookup.NormalizePath(r.Path) == key);
        if (byPath is not null)
        {
            return byPath;
        }

        var byName = resolved.Where(r => CategoryLookup.Matches(parentText, r.Name)).ToList();
        return byName.Count == 1 ? byName[0] : null;
    }

    /// <summary>
    /// Разпределител на автоматични кодове за редовете без код. Кодовете, въведени във файла, се запазват предварително,
    /// за да не ги получи автоматично по-ранен ред.
    /// </summary>
    private static async Task<CodeAllocator> CreateAutoCodeAllocatorAsync(
        IWarehouseDbContext context, CodeSeries series, IQueryable<string> normalizedCodes, List<ImportRow> rows, CancellationToken cancellationToken)
    {
        CodeAllocator allocator = await AutoCodes.CreateAllocatorAsync(context, series, normalizedCodes, cancellationToken).ConfigureAwait(false);
        foreach (ImportRow row in rows)
        {
            if (row.Get(ImportKinds.Code) is { } code)
            {
                allocator.Reserve(Codes.Normalize(code));
            }
        }

        return allocator;
    }

    // ---------------- Артикули ----------------

    private async Task PrepareProductsAsync(IWarehouseDbContext context, List<ImportRow> rows, ImportPlan plan, CancellationToken cancellationToken)
    {
        var units = await context.UnitsOfMeasure.AsNoTracking().Where(u => u.IsActive)
            .Select(u => new { u.Id, u.Code, u.Name, u.DecimalPlaces }).ToListAsync(cancellationToken).ConfigureAwait(false);
        CategoryLookup categories = await CategoryLookup.LoadAsync(context, cancellationToken).ConfigureAwait(false);
        Dictionary<string, long> suppliers = (await context.BusinessPartners.AsNoTracking().Where(p => p.IsSupplier)
                .Select(p => new { p.Id, p.NormalizedCode }).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToDictionary(p => p.NormalizedCode, p => p.Id, StringComparer.Ordinal);
        Dictionary<string, long> taxGroups = (await context.TaxGroups.AsNoTracking().Where(t => t.IsActive)
                .Select(t => new { t.Id, t.Code }).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToDictionary(t => t.Code.ToUpperInvariant(), t => t.Id, StringComparer.Ordinal);
        var existingCodes = (await context.Products.AsNoTracking().Select(p => p.NormalizedCode).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToHashSet(StringComparer.Ordinal);
        var existingBarcodes = (await context.ProductBarcodes.AsNoTracking().Select(b => b.Code).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToHashSet(StringComparer.Ordinal);

        var fileCodes = new HashSet<string>(StringComparer.Ordinal);
        var fileBarcodes = new HashSet<string>(StringComparer.Ordinal);
        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var created = new List<(ImportRow Row, Product Product, IReadOnlyList<PriceHistory> History)>();
        CodeAllocator autoCodes = await CreateAutoCodeAllocatorAsync(
            context, CodeSeries.Products, context.Products.Select(p => p.NormalizedCode), rows, cancellationToken).ConfigureAwait(false);

        // Редовете без баркод получават автоматичен вътрешен EAN-13 (ако е включено), различен от баркодовете във файла.
        BarcodeAllocator? autoBarcodes = null;
        if (await AutoCodes.IsAutoBarcodeEnabledAsync(context, cancellationToken).ConfigureAwait(false))
        {
            autoBarcodes = await AutoCodes.CreateBarcodeAllocatorAsync(context, cancellationToken).ConfigureAwait(false);
            foreach (ImportRow row in rows)
            {
                if (row.Get(ImportKinds.Barcode) is { } fileBarcode)
                {
                    autoBarcodes.Reserve(fileBarcode);
                }
            }
        }

        foreach (ImportRow row in rows)
        {
            string? code = row.Get(ImportKinds.Code);
            string? normalized = code is null ? null : Codes.Normalize(code);
            if (normalized is not null)
            {
                if (existingCodes.Contains(normalized))
                {
                    plan.Error(row.Number, "Код", $"Вече има артикул с код {code}.");
                }
                else if (!fileCodes.Add(normalized))
                {
                    plan.Error(row.Number, "Код", $"Кодът {code} се повтаря във файла.");
                }
            }

            string? unitText = row.Get(ImportKinds.Unit);
            var unit = unitText is null
                ? null
                : units.FirstOrDefault(u => string.Equals(u.Code, unitText, StringComparison.OrdinalIgnoreCase))
                  ?? units.FirstOrDefault(u => string.Equals(u.Name, unitText, StringComparison.OrdinalIgnoreCase));
            if (unitText is not null && unit is null)
            {
                plan.Error(row.Number, "Мерна единица", $"Мерната единица „{unitText}“ не съществува или е неактивна.");
            }

            long? categoryId = null;
            if (row.Get(ImportKinds.Category) is { } categoryText)
            {
                (categoryId, string? error) = categories.Resolve(categoryText);
                if (categoryId is null)
                {
                    plan.Error(row.Number, "Категория", error ?? $"Категорията „{categoryText}“ не е намерена.");
                }
            }

            long? supplierId = null;
            if (row.Get(ImportKinds.Supplier) is { } supplierText)
            {
                if (suppliers.TryGetValue(Codes.Normalize(supplierText), out long id))
                {
                    supplierId = id;
                }
                else
                {
                    plan.Error(row.Number, "Доставчик", $"Няма доставчик с код {supplierText}.");
                }
            }

            long? taxGroupId = null;
            if (row.Get(ImportKinds.TaxGroup) is { } taxText)
            {
                if (taxGroups.TryGetValue(taxText.ToUpperInvariant(), out long id))
                {
                    taxGroupId = id;
                }
                else
                {
                    plan.Error(row.Number, "Данъчна група", $"Няма активна данъчна група с код {taxText}.");
                }
            }

            decimal purchase = ReadDecimal(plan, row, ImportKinds.PurchasePrice, "Доставна цена") ?? 0m;
            decimal sale = ReadDecimal(plan, row, ImportKinds.SalePrice, "Продажна цена") ?? 0m;
            decimal min = ReadDecimal(plan, row, ImportKinds.MinQuantity, "Минимално количество") ?? 0m;
            decimal? max = ReadDecimal(plan, row, ImportKinds.MaxQuantity, "Максимално количество");
            decimal reorder = ReadDecimal(plan, row, ImportKinds.ReorderPoint, "Точка за презареждане") ?? 0m;
            bool batches = ReadBool(plan, row, ImportKinds.TracksBatches, "Партиди") ?? false;
            bool expiry = ReadBool(plan, row, ImportKinds.TracksExpiry, "Срок на годност") ?? false;
            bool serials = ReadBool(plan, row, ImportKinds.TracksSerials, "Серийни номера") ?? false;

            string? barcode = row.Get(ImportKinds.Barcode);
            if (barcode is not null)
            {
                if (existingBarcodes.Contains(barcode))
                {
                    plan.Error(row.Number, "Баркод", $"Баркодът {barcode} вече се използва.");
                }
                else if (!fileBarcodes.Add(barcode))
                {
                    plan.Error(row.Number, "Баркод", $"Баркодът {barcode} се повтаря във файла.");
                }
            }

            if (!plan.IsValid(row.Number) || unit is null)
            {
                continue;
            }

            try
            {
                var product = new Product(code ?? autoCodes.Next(), row.Get(ImportKinds.Name)!, unit.Id, categoryId);
                product.UpdateDetails(row.Get(ImportKinds.Name)!, row.Get(ImportKinds.ShortName), row.Get(ImportKinds.Description), categoryId,
                    row.Get(ImportKinds.CatalogNumber), row.Get(ImportKinds.Manufacturer), supplierId, taxGroupId);
                product.SetStockLimits(min, max, reorder);
                product.ConfigureTracking(batches, serials, expiry, hasMovements: false, unit.DecimalPlaces);
                IReadOnlyList<PriceHistory> history = product.ChangePrices(purchase, sale, nowUtc, _currentUser.UserId, "Импорт");
                string? primaryBarcode = barcode ?? autoBarcodes?.Next();
                if (primaryBarcode is not null)
                {
                    product.AddBarcode(primaryBarcode, null, isPrimary: true);
                }

                created.Add((row, product, history));
                plan.Planned(row.Number, product.Code, StatusCreated);
            }
            catch (DomainException ex)
            {
                plan.Error(row.Number, null, ex.Message);
            }
        }

        plan.Apply = async (ctx, ct) =>
        {
            var items = created.Where(c => plan.IsValid(c.Row.Number)).ToList();
            foreach ((ImportRow _, Product product, IReadOnlyList<PriceHistory> _) in items)
            {
                ctx.Products.Add(product);
            }

            await ctx.SaveWithConcurrencyAsync(ct).ConfigureAwait(false);
            foreach ((ImportRow _, Product product, IReadOnlyList<PriceHistory> history) in items)
            {
                foreach (PriceHistory entry in history)
                {
                    ctx.PriceHistory.Add(new PriceHistory(product.Id, entry.Kind, entry.OldPrice, entry.NewPrice, entry.ChangedAtUtc, entry.ChangedByUserId, entry.Reason));
                }
            }

            await ctx.SaveWithConcurrencyAsync(ct).ConfigureAwait(false);
            plan.Created += items.Count;
            return null;
        };
    }

    // ---------------- Контрагенти ----------------

    private static async Task PreparePartnersAsync(IWarehouseDbContext context, List<ImportRow> rows, ImportPlan plan, CancellationToken cancellationToken)
    {
        var existingCodes = (await context.BusinessPartners.AsNoTracking().Select(p => p.NormalizedCode).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToHashSet(StringComparer.Ordinal);
        var fileCodes = new HashSet<string>(StringComparer.Ordinal);
        var created = new List<(ImportRow Row, BusinessPartner Partner)>();
        CodeAllocator autoCodes = await CreateAutoCodeAllocatorAsync(
            context, CodeSeries.Partners, context.BusinessPartners.Select(p => p.NormalizedCode), rows, cancellationToken).ConfigureAwait(false);

        foreach (ImportRow row in rows)
        {
            string? code = row.Get(ImportKinds.Code);
            if (code is not null)
            {
                string normalized = Codes.Normalize(code);
                if (existingCodes.Contains(normalized))
                {
                    plan.Error(row.Number, "Код", $"Вече има контрагент с код {code}.");
                }
                else if (!fileCodes.Add(normalized))
                {
                    plan.Error(row.Number, "Код", $"Кодът {code} се повтаря във файла.");
                }
            }

            PartnerType type = PartnerType.LegalEntity;
            if (row.Get(ImportKinds.PartnerType) is { } typeText)
            {
                PartnerType? parsed = ParsePartnerType(typeText);
                if (parsed is null)
                {
                    plan.Error(row.Number, "Вид", $"Непознат вид „{typeText}“. Използвайте „юридическо лице“ или „физическо лице“.");
                }
                else
                {
                    type = parsed.Value;
                }
            }

            bool isSupplier = true;
            bool isCustomer = true;
            if (row.Get(ImportKinds.Role) is { } roleText)
            {
                string upper = roleText.ToUpperInvariant();
                isSupplier = upper.Contains("ДОСТАВ", StringComparison.Ordinal) || upper.Contains("SUPPL", StringComparison.Ordinal);
                isCustomer = upper.Contains("КЛИЕН", StringComparison.Ordinal) || upper.Contains("CUSTOM", StringComparison.Ordinal);
                if (!isSupplier && !isCustomer)
                {
                    plan.Error(row.Number, "Роля", $"Непозната роля „{roleText}“. Използвайте „доставчик“, „клиент“ или „доставчик и клиент“.");
                }
            }

            if (!plan.IsValid(row.Number))
            {
                continue;
            }

            try
            {
                string name = row.Get(ImportKinds.Name)!;
                var partner = new BusinessPartner(code ?? autoCodes.Next(), type, name, isSupplier, isCustomer);
                partner.Update(type, name, row.Get(ImportKinds.Eik), row.Get(ImportKinds.VatNumber), row.Get(ImportKinds.Notes));
                partner.UpdateContacts(row.Get(ImportKinds.Address), row.Get(ImportKinds.City), row.Get(ImportKinds.ContactPerson),
                    row.Get(ImportKinds.Phone), row.Get(ImportKinds.Email));
                partner.UpdateBankDetails(row.Get(ImportKinds.BankName), row.Get(ImportKinds.Iban), row.Get(ImportKinds.Bic));
                created.Add((row, partner));
                plan.Planned(row.Number, partner.Code, StatusCreated);
            }
            catch (DomainException ex)
            {
                plan.Error(row.Number, null, ex.Message);
            }
        }

        plan.Apply = async (ctx, ct) =>
        {
            var items = created.Where(c => plan.IsValid(c.Row.Number)).Select(c => c.Partner).ToList();
            ctx.BusinessPartners.AddRange(items);
            await ctx.SaveWithConcurrencyAsync(ct).ConfigureAwait(false);
            plan.Created += items.Count;
            return null;
        };
    }

    private static PartnerType? ParsePartnerType(string text)
    {
        string upper = text.Trim().ToUpperInvariant();
        if (upper.StartsWith("ЮР", StringComparison.Ordinal) || upper == "ЮЛ" || upper.StartsWith("ФИРМА", StringComparison.Ordinal)
            || upper.StartsWith("LEGAL", StringComparison.Ordinal) || upper.StartsWith("COMPANY", StringComparison.Ordinal))
        {
            return PartnerType.LegalEntity;
        }

        if (upper.StartsWith("ФИЗ", StringComparison.Ordinal) || upper == "ФЛ" || upper.StartsWith("INDIVIDUAL", StringComparison.Ordinal)
            || upper.StartsWith("PERSON", StringComparison.Ordinal))
        {
            return PartnerType.Individual;
        }

        return null;
    }

    // ---------------- Цени ----------------

    private async Task PreparePricesAsync(IWarehouseDbContext context, List<ImportRow> rows, ImportPlan plan, CancellationToken cancellationToken)
    {
        Dictionary<string, ProductRef> products = await LoadProductRefsAsync(context, rows, cancellationToken).ConfigureAwait(false);
        var seen = new HashSet<long>();
        var changes = new List<(ImportRow Row, long ProductId, decimal? Purchase, decimal? Sale, string? Reason)>();

        foreach (ImportRow row in rows)
        {
            string? code = row.Get(ImportKinds.Code);
            ProductRef? product = null;
            if (code is not null && !products.TryGetValue(Codes.Normalize(code), out product))
            {
                plan.Error(row.Number, "Код на артикул", $"Няма артикул с код {code}.");
            }

            if (product is not null && !seen.Add(product.Id))
            {
                plan.Error(row.Number, "Код на артикул", $"Артикул {code} се повтаря във файла.");
            }

            decimal? purchase = ReadDecimal(plan, row, ImportKinds.PurchasePrice, "Доставна цена");
            decimal? sale = ReadDecimal(plan, row, ImportKinds.SalePrice, "Продажна цена");
            if (purchase is null && sale is null && row.Get(ImportKinds.PurchasePrice) is null && row.Get(ImportKinds.SalePrice) is null)
            {
                plan.Error(row.Number, null, "Посочете доставна или продажна цена.");
            }

            if (!plan.IsValid(row.Number) || product is null)
            {
                continue;
            }

            bool changed = (purchase is decimal p && DecimalPrecision.Price(p) != product.PurchasePrice)
                || (sale is decimal s && DecimalPrecision.Price(s) != product.SalePrice);
            changes.Add((row, product.Id, purchase, sale, row.Get(ImportKinds.Reason)));
            plan.Planned(row.Number, product.Code, changed ? StatusUpdated : StatusUnchanged);
        }

        plan.Apply = async (ctx, ct) =>
        {
            var items = changes.Where(c => plan.IsValid(c.Row.Number)).ToList();
            DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
            foreach (long[] chunk in items.Select(i => i.ProductId).Chunk(500))
            {
                Dictionary<long, Product> loaded = await ctx.Products.Where(p => chunk.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct).ConfigureAwait(false);
                foreach (var item in items.Where(i => chunk.Contains(i.ProductId)))
                {
                    Product product = loaded[item.ProductId];
                    IReadOnlyList<PriceHistory> history = product.ChangePrices(
                        item.Purchase ?? product.PurchasePrice, item.Sale ?? product.SalePrice, nowUtc, _currentUser.UserId, item.Reason ?? "Импорт на цени");
                    if (history.Count > 0)
                    {
                        ctx.PriceHistory.AddRange(history);
                        plan.Updated++;
                    }
                }
            }

            await ctx.SaveWithConcurrencyAsync(ct).ConfigureAwait(false);
            return null;
        };
    }

    // ---------------- Баркодове ----------------

    private static async Task PrepareBarcodesAsync(IWarehouseDbContext context, List<ImportRow> rows, ImportPlan plan, CancellationToken cancellationToken)
    {
        Dictionary<string, ProductRef> products = await LoadProductRefsAsync(context, rows, cancellationToken).ConfigureAwait(false);
        long[] productIds = products.Values.Select(p => p.Id).ToArray();
        var productUnits = new List<(long ProductId, long ProductUnitId, string UnitCode)>();
        foreach (long[] chunk in productIds.Chunk(500))
        {
            var units = await context.ProductUnits.AsNoTracking().Where(u => chunk.Contains(u.ProductId))
                .Join(context.UnitsOfMeasure, pu => pu.UnitId, u => u.Id, (pu, u) => new { pu.ProductId, pu.Id, u.Code })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            productUnits.AddRange(units.Select(u => (u.ProductId, u.Id, u.Code)));
        }

        string[] fileBarcodeValues = rows.Select(r => r.Get(ImportKinds.Barcode)).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        var usedBarcodes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string[] chunk in fileBarcodeValues.Chunk(500))
        {
            var used = await context.ProductBarcodes.AsNoTracking().Where(b => chunk.Contains(b.Code))
                .Join(context.Products, b => b.ProductId, p => p.Id, (b, p) => new { b.Code, ProductCode = p.Code })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var item in used)
            {
                usedBarcodes[item.Code] = item.ProductCode;
            }
        }

        var fileBarcodes = new HashSet<string>(StringComparer.Ordinal);
        var primaryProducts = new HashSet<long>();
        var additions = new List<(ImportRow Row, long ProductId, string Barcode, long? ProductUnitId, bool IsPrimary)>();

        foreach (ImportRow row in rows)
        {
            string? code = row.Get(ImportKinds.Code);
            ProductRef? product = null;
            if (code is not null && !products.TryGetValue(Codes.Normalize(code), out product))
            {
                plan.Error(row.Number, "Код на артикул", $"Няма артикул с код {code}.");
            }

            string? barcode = row.Get(ImportKinds.Barcode);
            if (barcode is not null)
            {
                if (barcode.Length > ProductBarcode.MaxCodeLength || barcode.Any(char.IsWhiteSpace))
                {
                    plan.Error(row.Number, "Баркод", $"Баркодът трябва да е до {ProductBarcode.MaxCodeLength} знака без интервали.");
                }
                else if (usedBarcodes.TryGetValue(barcode, out string? owner))
                {
                    plan.Error(row.Number, "Баркод", $"Баркодът {barcode} вече се използва от артикул {owner}.");
                }
                else if (!fileBarcodes.Add(barcode))
                {
                    plan.Error(row.Number, "Баркод", $"Баркодът {barcode} се повтаря във файла.");
                }
            }

            long? productUnitId = null;
            if (row.Get(ImportKinds.Unit) is { } unitText && product is not null)
            {
                var match = productUnits.FirstOrDefault(u => u.ProductId == product.Id && string.Equals(u.UnitCode, unitText, StringComparison.OrdinalIgnoreCase));
                if (match.ProductUnitId == 0)
                {
                    plan.Error(row.Number, "Мерна единица", $"Мерната единица „{unitText}“ не е зададена като допълнителна за артикул {product.Code}.");
                }
                else
                {
                    productUnitId = match.ProductUnitId;
                }
            }

            bool isPrimary = ReadBool(plan, row, ImportKinds.IsPrimary, "Основен") ?? false;
            if (isPrimary && product is not null && !primaryProducts.Add(product.Id))
            {
                plan.Error(row.Number, "Основен", $"За артикул {product.Code} във файла има повече от един основен баркод.");
            }

            if (!plan.IsValid(row.Number) || product is null)
            {
                continue;
            }

            additions.Add((row, product.Id, barcode!, productUnitId, isPrimary));
            plan.Planned(row.Number, $"{product.Code} · {barcode}", StatusCreated);
        }

        plan.Apply = async (ctx, ct) =>
        {
            var items = additions.Where(a => plan.IsValid(a.Row.Number)).ToList();
            var primaries = new List<ProductBarcode>();
            foreach (long[] chunk in items.Select(i => i.ProductId).Distinct().Chunk(500))
            {
                Dictionary<long, Product> loaded = await ctx.Products.Include(p => p.Barcodes).Where(p => chunk.Contains(p.Id))
                    .ToDictionaryAsync(p => p.Id, ct).ConfigureAwait(false);
                foreach (var item in items.Where(i => chunk.Contains(i.ProductId)))
                {
                    ProductBarcode added = loaded[item.ProductId].AddBarcode(item.Barcode, item.ProductUnitId, item.IsPrimary);
                    if (added.IsPrimary)
                    {
                        primaries.Add(added);
                    }

                    plan.Created++;
                }
            }

            // Уникалният индекс позволява един основен баркод на артикул: първо се записва премахването на стария основен,
            // после се маркират новите (в същата транзакция).
            foreach (ProductBarcode barcode in primaries)
            {
                ctx.Entry(barcode).Property(b => b.IsPrimary).CurrentValue = false;
            }

            await ctx.SaveWithConcurrencyAsync(ct).ConfigureAwait(false);
            foreach (ProductBarcode barcode in primaries)
            {
                ctx.Entry(barcode).Property(b => b.IsPrimary).CurrentValue = true;
            }

            await ctx.SaveWithConcurrencyAsync(ct).ConfigureAwait(false);
            return null;
        };
    }

    // ---------------- Начални наличности ----------------

    private async Task PrepareOpeningStockAsync(
        IWarehouseDbContext context, ImportRequest request, List<ImportRow> rows, ImportPlan plan, UserAccess access, CancellationToken cancellationToken)
    {
        if (request.Options.WarehouseId is not long warehouseId)
        {
            plan.Critical("Изберете склад за началните наличности.");
            return;
        }

        var warehouse = await context.Warehouses.AsNoTracking().Where(w => w.Id == warehouseId)
            .Select(w => new { w.Id, w.Code, w.IsActive }).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (warehouse is null || !warehouse.IsActive)
        {
            plan.Critical("Избраният склад не съществува или е неактивен.");
            return;
        }

        if (!access.CanAccessWarehouse(warehouseId))
        {
            plan.Critical($"Нямате достъп до склад {warehouse.Code}.");
            return;
        }

        DateOnly documentDate = request.Options.DocumentDate ?? DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        long userId = access.UserId;

        var codes = rows.Select(r => r.Get(ImportKinds.Code)).OfType<string>().Select(Codes.Normalize).Distinct(StringComparer.Ordinal).ToArray();
        var products = new Dictionary<string, Product>(StringComparer.Ordinal);
        foreach (string[] chunk in codes.Chunk(500))
        {
            foreach (Product product in await context.Products.AsNoTracking().Where(p => chunk.Contains(p.NormalizedCode)).ToListAsync(cancellationToken).ConfigureAwait(false))
            {
                products[product.NormalizedCode] = product;
            }
        }

        Dictionary<long, int> unitDecimals = await context.UnitsOfMeasure.AsNoTracking()
            .ToDictionaryAsync(u => u.Id, u => u.DecimalPlaces, cancellationToken).ConfigureAwait(false);
        Dictionary<string, long> locations = (await context.StorageLocations.AsNoTracking().Where(l => l.WarehouseId == warehouseId && l.IsActive)
                .Select(l => new { l.Id, l.FullCode }).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToDictionary(l => l.FullCode.ToUpperInvariant(), l => l.Id, StringComparer.Ordinal);

        string[] serials = rows.Select(r => r.Get(ImportKinds.Serial)).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        var serialsInStock = new HashSet<(long, string)>();
        foreach (string[] chunk in serials.Chunk(500))
        {
            var found = await context.SerialNumbers.AsNoTracking()
                .Where(s => chunk.Contains(s.Serial) && s.Status == SerialNumberStatus.InStock)
                .Select(s => new { s.ProductId, s.Serial }).ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var item in found)
            {
                serialsInStock.Add((item.ProductId, item.Serial));
            }
        }

        var fileSerials = new HashSet<(long, string)>();
        var scratch = new StockDocument(DocumentType.InternalReceipt, documentDate, null, warehouseId, null, userId);
        var lines = new List<(ImportRow Row, Product Product, StockDocumentLineData Data)>();

        foreach (ImportRow row in rows)
        {
            string? code = row.Get(ImportKinds.Code);
            Product? product = null;
            if (code is not null && !products.TryGetValue(Codes.Normalize(code), out product))
            {
                plan.Error(row.Number, "Код на артикул", $"Няма артикул с код {code}.");
            }

            decimal? quantity = ReadDecimal(plan, row, ImportKinds.Quantity, "Количество");
            if (quantity is decimal q && q <= 0)
            {
                plan.Error(row.Number, "Количество", "Количеството трябва да е по-голямо от нула.");
            }

            decimal? unitCost = ReadDecimal(plan, row, ImportKinds.UnitCost, "Единична цена");
            long? locationId = null;
            if (row.Get(ImportKinds.Location) is { } locationText)
            {
                if (locations.TryGetValue(locationText.ToUpperInvariant(), out long id))
                {
                    locationId = id;
                }
                else
                {
                    plan.Error(row.Number, "Складово място", $"Няма активно складово място „{locationText}“ в склад {warehouse.Code}.");
                }
            }

            DateOnly? expiry = ReadDate(plan, row, ImportKinds.ExpiryDate, "Срок на годност");
            string? serial = row.Get(ImportKinds.Serial);
            if (serial is not null && product is not null)
            {
                if (serialsInStock.Contains((product.Id, serial)))
                {
                    plan.Error(row.Number, "Сериен номер", $"Серийният номер {serial} вече е в наличност.");
                }
                else if (!fileSerials.Add((product.Id, serial)))
                {
                    plan.Error(row.Number, "Сериен номер", $"Серийният номер {serial} се повтаря във файла.");
                }
            }

            int decimals = product is null ? 0 : unitDecimals.GetValueOrDefault(product.BaseUnitId);
            if (product is not null && quantity is decimal exact && decimal.Round(exact, decimals) != exact)
            {
                plan.Error(row.Number, "Количество", decimals == 0
                    ? $"Артикул {product.Code} се води в цели бройки; количеството {exact.ToString(CultureInfo.InvariantCulture)} не е цяло число."
                    : $"Количеството на артикул {product.Code} може да има най-много {decimals} знака след десетичния знак.");
            }

            if (!plan.IsValid(row.Number) || product is null || quantity is null)
            {
                continue;
            }

            var data = new StockDocumentLineData
            {
                ProductId = product.Id,
                Quantity = quantity.Value,
                UnitId = product.BaseUnitId,
                Factor = 1m,
                UnitPrice = unitCost ?? product.PurchasePrice,
                BatchNumber = row.Get(ImportKinds.BatchNumber),
                ExpiryDate = expiry,
                Serial = serial,
                TargetLocationId = locationId,
                StockStatus = StockStatus.Available,
                Note = "Начална наличност",
            };

            try
            {
                // Проверка на правилата за партида, срок и сериен номер върху временен документ.
                scratch.AddLine(product, unitDecimals.GetValueOrDefault(product.BaseUnitId), data);
                lines.Add((row, product, data));
                plan.Planned(row.Number, product.Code, StatusCreated);
            }
            catch (DomainException ex)
            {
                plan.Error(row.Number, null, ex.Message);
            }
        }

        plan.UsesOwnTransaction = true;
        plan.Apply = async (ctx, ct) =>
        {
            var items = lines.Where(l => plan.IsValid(l.Row.Number)).ToList();
            var document = new StockDocument(DocumentType.InternalReceipt, documentDate, null, warehouseId, null, userId);
            string source = request.Data.SourceName.Length > 150 ? request.Data.SourceName[..150] : request.Data.SourceName;
            document.UpdateHeader(documentDate, null, warehouseId, null, null, null, $"Начални наличности – импорт от {source}");
            foreach ((ImportRow _, Product product, StockDocumentLineData data) in items)
            {
                document.AddLine(product, unitDecimals.GetValueOrDefault(product.BaseUnitId), data);
            }

            ctx.StockDocuments.Add(document);
            await ctx.SaveWithConcurrencyAsync(ct).ConfigureAwait(false);
            long version = await ctx.StockDocuments.AsNoTracking().Where(d => d.Id == document.Id).Select(d => d.Version)
                .SingleAsync(ct).ConfigureAwait(false);

            string number;
            try
            {
                number = await _posting.PostAsync(document.Id, version, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is DomainException or DbUpdateException or AccessDeniedException or OperationCanceledException)
            {
                await DeleteUnpostedDraftAsync(document.Id).ConfigureAwait(false);
                throw new DomainException("Началните наличности не са заприходени и нищо не е записано: " + ex.Message, ex);
            }

            plan.Created += items.Count;
            await WriteAuditAsync(ctx, request, plan, number, ct).ConfigureAwait(false);
            await ctx.SaveWithConcurrencyAsync(ct).ConfigureAwait(false);
            return number;
        };
    }

    /// <summary>Премахва черновата, ако приключването е отказано, за да не остане частичен резултат от импорта.</summary>
    private async Task DeleteUnpostedDraftAsync(long documentId)
    {
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(CancellationToken.None).ConfigureAwait(false);
        StockDocument? document = await context.StockDocuments.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == documentId).ConfigureAwait(false);
        if (document is not null && document.Status == DocumentStatus.Draft && document.Number is null)
        {
            context.StockDocuments.Remove(document);
            await context.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        }
        else if (document is not null)
        {
            _logger.LogWarning("Документ {DocumentId} от неуспешен импорт на начални наличности не може да бъде изтрит (статус {Status}).", documentId, document.Status);
        }
    }

    // ---------------- Общи помощни методи ----------------

    private async Task WriteAuditAsync(IWarehouseDbContext context, ImportRequest request, ImportPlan plan, string? documentNumber, CancellationToken cancellationToken) =>
        await _audit.AddAsync(context, AuditActions.Import, ImportKinds.Title(request.Kind), null,
            newValues: new
            {
                File = request.Data.SourceName,
                Rows = plan.TotalRows,
                plan.Created,
                plan.Updated,
                Skipped = plan.InvalidRowCount,
                Document = documentNumber,
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

    private static async Task<Dictionary<string, ProductRef>> LoadProductRefsAsync(IWarehouseDbContext context, List<ImportRow> rows, CancellationToken cancellationToken)
    {
        var codes = rows.Select(r => r.Get(ImportKinds.Code)).OfType<string>().Select(Codes.Normalize).Distinct(StringComparer.Ordinal).ToArray();
        var result = new Dictionary<string, ProductRef>(StringComparer.Ordinal);
        foreach (string[] chunk in codes.Chunk(500))
        {
            var found = await context.Products.AsNoTracking().Where(p => chunk.Contains(p.NormalizedCode))
                .Select(p => new ProductRef(p.Id, p.Code, p.NormalizedCode, p.PurchasePrice, p.SalePrice))
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (ProductRef product in found)
            {
                result[product.NormalizedCode] = product;
            }
        }

        return result;
    }

    private static decimal? ReadDecimal(ImportPlan plan, ImportRow row, string key, string label)
    {
        string? text = row.Get(key);
        if (text is null)
        {
            return null;
        }

        if (!ImportValues.TryDecimal(text, out decimal value))
        {
            plan.Error(row.Number, label, $"„{text}“ не е число.");
            return null;
        }

        if (value < 0)
        {
            plan.Error(row.Number, label, $"Полето „{label}“ не може да е отрицателно.");
            return null;
        }

        return value;
    }

    private static bool? ReadBool(ImportPlan plan, ImportRow row, string key, string label)
    {
        string? text = row.Get(key);
        if (text is null)
        {
            return null;
        }

        if (!ImportValues.TryBool(text, out bool value))
        {
            plan.Error(row.Number, label, $"„{text}“ не е „да“ или „не“.");
            return null;
        }

        return value;
    }

    private static DateOnly? ReadDate(ImportPlan plan, ImportRow row, string key, string label)
    {
        string? text = row.Get(key);
        if (text is null)
        {
            return null;
        }

        if (!ImportValues.TryDate(text, out DateOnly value))
        {
            plan.Error(row.Number, label, $"„{text}“ не е дата (използвайте дд.ММ.гггг или гггг-ММ-дд).");
            return null;
        }

        return value;
    }

    private static ImportResult BuildResult(ImportRequest request, ImportPlan plan, bool imported, string? documentNumber)
    {
        var columns = new[]
        {
            ReportColumn.Text("row", "Ред"),
            ReportColumn.Text("status", "Статус"),
            ReportColumn.Text("record", "Запис"),
            ReportColumn.Text("field", "Поле"),
            ReportColumn.Text("message", "Съобщение"),
        };

        var rows = new List<(int Order, object?[] Values)>();
        foreach (ImportRowError error in plan.Errors)
        {
            string status = error.IsCritical ? StatusError : imported ? StatusSkipped : StatusError;
            rows.Add((error.RowNumber, new object?[] { error.RowText, status, null, error.Field, error.Message }));
        }

        foreach (PlannedRow planned in plan.PlannedRows.Where(p => plan.IsValid(p.RowNumber)))
        {
            string status = imported ? planned.Status : "Готов за импорт";
            rows.Add((planned.RowNumber, new object?[] { planned.RowNumber.ToString(CultureInfo.InvariantCulture), status, planned.Record, null, null }));
        }

        int skipped = imported ? plan.InvalidRowCount : 0;
        var result = new ImportResult(request.Kind, imported, plan.TotalRows, plan.Created, plan.Updated, skipped, plan.Errors, documentNumber,
            new ReportTable($"Отчет за импорт – {ImportKinds.Title(request.Kind)}", columns, rows.OrderBy(r => r.Order).Select(r => r.Values).ToList()));
        return result with
        {
            Report = result.Report.WithSubtitle($"Файл: {request.Data.SourceName} · {result.Summary}"),
        };
    }

    private sealed record ProductRef(long Id, string Code, string NormalizedCode, decimal PurchasePrice, decimal SalePrice);

    private sealed record PlannedRow(int RowNumber, string Record, string Status);

    private sealed class ImportRow
    {
        private readonly Dictionary<string, string?> _values;

        public ImportRow(int number, Dictionary<string, string?> values)
        {
            Number = number;
            _values = values;
        }

        public int Number { get; }

        public string? Get(string key) => _values.GetValueOrDefault(key);
    }

    /// <summary>Резултат от подготовката: грешки, планирани записи и действието за запис.</summary>
    private sealed class ImportPlan
    {
        private readonly HashSet<int> _invalidRows = new();
        private readonly List<ImportRowError> _errors = new();
        private readonly List<PlannedRow> _planned = new();
        private int _emptyRows;

        public ImportPlan(int totalRows)
        {
            FileRows = totalRows;
        }

        public int FileRows { get; }

        public int TotalRows => FileRows - _emptyRows;

        public IReadOnlyList<ImportRowError> Errors => _errors;

        public IReadOnlyList<PlannedRow> PlannedRows => _planned;

        public bool HasCritical => _errors.Any(e => e.IsCritical);

        public int InvalidRowCount => _invalidRows.Count;

        public int Created { get; set; }

        public int Updated { get; set; }

        /// <summary>Записът използва собствени транзакции (приключване на документ) вместо обща транзакция.</summary>
        public bool UsesOwnTransaction { get; set; }

        public Func<IWarehouseDbContext, CancellationToken, Task<string?>> Apply { get; set; } = (_, _) => Task.FromResult<string?>(null);

        public bool IsValid(int rowNumber) => !_invalidRows.Contains(rowNumber);

        public void IgnoreEmptyRow() => _emptyRows++;

        public void Error(int rowNumber, string? field, string message)
        {
            _errors.Add(new ImportRowError(rowNumber, field, message));
            _invalidRows.Add(rowNumber);
        }

        public void Critical(string message) => _errors.Add(new ImportRowError(0, null, message));

        public void Planned(int rowNumber, string record, string status) => _planned.Add(new PlannedRow(rowNumber, record, status));

        public ImportCheckResult ToCheck(bool skipInvalidRows) =>
            new(TotalRows, HasCritical ? 0 : TotalRows - _invalidRows.Count, _errors.OrderBy(e => e.RowNumber).ToList(), skipInvalidRows);
    }

    private sealed class CategoryEntry
    {
        public CategoryEntry(ImportRow row, string name, string? parentText, string? description)
        {
            Row = row;
            Name = name;
            ParentText = parentText;
            Description = description;
        }

        public ImportRow Row { get; }

        public string Name { get; }

        public string? ParentText { get; }

        public string? Description { get; }

        public string Path { get; set; } = string.Empty;

        public long? ParentId { get; set; }

        public CategoryEntry? ParentEntry { get; set; }

        public long? CreatedId { get; set; }

        public bool Resolved { get; set; }

        public bool Failed { get; set; }
    }
}

/// <summary>Намиране на категория по пълен път („Родител / Дете“) или по уникално име.</summary>
internal sealed class CategoryLookup
{
    public const string Separator = " / ";

    private readonly Dictionary<long, string> _paths;
    private readonly Dictionary<string, long> _byPath;
    private readonly Dictionary<string, List<long>> _byName;

    private CategoryLookup(Dictionary<long, string> paths, Dictionary<string, List<long>> byName)
    {
        _paths = paths;
        _byPath = paths.ToDictionary(p => NormalizePath(p.Value), p => p.Key, StringComparer.Ordinal);
        _byName = byName;
    }

    public static async Task<CategoryLookup> LoadAsync(IWarehouseDbContext context, CancellationToken cancellationToken)
    {
        var categories = await context.ProductCategories.AsNoTracking()
            .Select(c => new { c.Id, c.Name, c.ParentId }).ToListAsync(cancellationToken).ConfigureAwait(false);
        var byId = categories.ToDictionary(c => c.Id);
        var paths = new Dictionary<long, string>();
        foreach (var category in categories)
        {
            var parts = new List<string>();
            var current = category;
            var visited = new HashSet<long>();
            while (current is not null && visited.Add(current.Id))
            {
                parts.Insert(0, current.Name);
                current = current.ParentId is long parentId ? byId.GetValueOrDefault(parentId) : null;
            }

            paths[category.Id] = string.Join(Separator, parts);
        }

        var byName = categories.GroupBy(c => c.Name.Trim().ToUpperInvariant(), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(c => c.Id).ToList(), StringComparer.Ordinal);
        return new CategoryLookup(paths, byName);
    }

    public static string NormalizePath(string path) =>
        string.Join("/", path.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToUpperInvariant();

    /// <summary>Последната част от пътя („Храни / Млечни“ → „Млечни“).</summary>
    public static string LastSegment(string path) =>
        path.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? path.Trim();

    public static bool Matches(string text, string name) =>
        string.Equals(text.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase);

    public string PathOf(long id) => _paths[id];

    public bool HasPath(string normalizedPath) => _byPath.ContainsKey(normalizedPath);

    /// <summary>Връща категорията или съобщение защо не може да се определи еднозначно (null, null – не е намерена).</summary>
    public (long? Id, string? Error) Resolve(string text)
    {
        if (_byPath.TryGetValue(NormalizePath(text), out long id))
        {
            return (id, null);
        }

        if (_byName.TryGetValue(text.Trim().ToUpperInvariant(), out List<long>? ids))
        {
            return ids.Count == 1
                ? (ids[0], null)
                : (null, $"Има {ids.Count} категории с име „{text}“. Посочете пълния път, напр. „{_paths[ids[0]]}“.");
        }

        return (null, null);
    }
}
