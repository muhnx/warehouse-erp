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
using Warehouse.Application.Security;
using Warehouse.Application.Settings;
using Warehouse.Domain.Administration;
using Warehouse.Domain.Common;
using Warehouse.Domain.Settings;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Application.Labels;

/// <summary>Шаблони за етикети и подготовка на етикетите за печат (код, наименование, цена, партида, срок и баркод).</summary>
public interface ILabelService
{
    /// <summary>Записаните шаблони; ако няма нито един, се връща вграденият шаблон (Id 0).</summary>
    Task<IReadOnlyList<LabelTemplateDto>> GetTemplatesAsync(CancellationToken cancellationToken = default);

    Task<long> SaveTemplateAsync(LabelTemplateModel model, CancellationToken cancellationToken = default);

    Task DeleteTemplateAsync(long templateId, long expectedVersion, CancellationToken cancellationToken = default);

    /// <summary>Артикулите с по един етикет.</summary>
    Task<IReadOnlyList<LabelItemDto>> GetProductItemsAsync(IReadOnlyCollection<long> productIds, CancellationToken cancellationToken = default);

    /// <summary>Редовете на документ: по един етикет на единица от основното количество (най-много 1000 на ред).</summary>
    Task<IReadOnlyList<LabelItemDto>> GetDocumentItemsAsync(long documentId, CancellationToken cancellationToken = default);

    /// <summary>Подготвя етикетите по подадения шаблон (може да съдържа незаписани промени от редактора).</summary>
    Task<LabelSheet> BuildAsync(LabelTemplateDto labelTemplate, IReadOnlyList<LabelItemRequest> items, CancellationToken cancellationToken = default);
}

internal sealed class LabelService : ILabelService
{
    private const string EntityType = "Шаблон за етикет";

    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly IPermissionService _permissions;
    private readonly IAuditWriter _audit;
    private readonly IDocumentService _documents;
    private readonly ISettingsService _settings;

    public LabelService(
        IWarehouseDbContextFactory contextFactory,
        IPermissionService permissions,
        IAuditWriter audit,
        IDocumentService documents,
        ISettingsService settings)
    {
        _contextFactory = contextFactory;
        _permissions = permissions;
        _audit = audit;
        _documents = documents;
        _settings = settings;
    }

    /// <summary>Вграденият шаблон: 58×40 мм, всички полета, автоматичен вид баркод, по един етикет на страница.</summary>
    public static LabelTemplateDto BuiltInTemplate { get; } = new(0, 0, "Стандартен етикет", 58m, 40m, new LabelLayout(), true);

    public async Task<IReadOnlyList<LabelTemplateDto>> GetTemplatesAsync(CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        List<LabelTemplate> templates = await context.LabelTemplates.AsNoTracking().OrderByDescending(t => t.IsDefault).ThenBy(t => t.Name)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return templates.Count == 0 ? new[] { BuiltInTemplate } : templates.Select(ToDto).ToList();
    }

    public async Task<long> SaveTemplateAsync(LabelTemplateModel model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.Edit), cancellationToken).ConfigureAwait(false);
        ValidateLayout(model.Layout, model.WidthMm, model.HeightMm);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);

        string name = Guard.Required(model.Name, "Наименование", 100);
        bool nameTaken = await context.LabelTemplates.AnyAsync(t => t.Name == name && t.Id != (model.Id ?? 0), cancellationToken).ConfigureAwait(false);
        if (nameTaken)
        {
            throw new DomainException($"Вече има шаблон с име „{name}“.");
        }

        bool isFirst = !await context.LabelTemplates.AnyAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        LabelTemplate template;
        if (model.Id is long id && id > 0)
        {
            template = (await context.LabelTemplates.FirstOrDefaultAsync(t => t.Id == id, cancellationToken).ConfigureAwait(false))
                .OrNotFound("Шаблонът не е намерен.");
            context.ExpectVersion(template, model.Version);
            template.Update(name, model.WidthMm, model.HeightMm, model.Layout.ToJson());
        }
        else
        {
            template = new LabelTemplate(name, model.WidthMm, model.HeightMm, model.Layout.ToJson());
            context.LabelTemplates.Add(template);
        }

        bool makeDefault = model.IsDefault || isFirst;
        if (makeDefault)
        {
            // Уникалният индекс допуска един шаблон по подразбиране: първо се премахва старият.
            foreach (LabelTemplate other in await context.LabelTemplates.Where(t => t.IsDefault && t.Id != template.Id).ToListAsync(cancellationToken).ConfigureAwait(false))
            {
                other.SetDefault(false);
            }

            template.SetDefault(false);
            await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
            template.SetDefault(true);
        }
        else
        {
            template.SetDefault(false);
        }

        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        await _audit.AddAsync(context, model.Id is > 0 ? AuditActions.Update : AuditActions.Create, EntityType,
            template.Id.ToString(CultureInfo.InvariantCulture), newValues: new { template.Name, template.WidthMm, template.HeightMm, template.IsDefault },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return template.Id;
    }

    public async Task DeleteTemplateAsync(long templateId, long expectedVersion, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        LabelTemplate template = (await context.LabelTemplates.FirstOrDefaultAsync(t => t.Id == templateId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Шаблонът не е намерен.");
        context.ExpectVersion(template, expectedVersion);
        context.LabelTemplates.Remove(template);
        await _audit.AddAsync(context, AuditActions.Delete, EntityType, templateId.ToString(CultureInfo.InvariantCulture),
            oldValues: new { template.Name }, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<LabelItemDto>> GetProductItemsAsync(IReadOnlyCollection<long> productIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(productIds);
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        var result = new List<LabelItemDto>();
        foreach (long[] chunk in productIds.Distinct().Chunk(500))
        {
            result.AddRange(await context.Products.AsNoTracking().Where(p => chunk.Contains(p.Id))
                .Select(p => new LabelItemDto(p.Id, p.Code, p.Name, 1, null, null))
                .ToListAsync(cancellationToken).ConfigureAwait(false));
        }

        var order = productIds.Select((id, index) => (id, index)).GroupBy(x => x.id).ToDictionary(g => g.Key, g => g.First().index);
        return result.OrderBy(i => order[i.ProductId]).ToList();
    }

    public async Task<IReadOnlyList<LabelItemDto>> GetDocumentItemsAsync(long documentId, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.View), cancellationToken).ConfigureAwait(false);
        DocumentDto document = await _documents.GetAsync(documentId, cancellationToken).ConfigureAwait(false);
        return document.Lines
            .Select(l => new LabelItemDto(
                l.ProductId,
                l.ProductCode,
                l.ProductName,
                (int)Math.Clamp(decimal.Ceiling(Math.Abs(l.BaseQuantity)), 1m, LabelLimits.MaxCopiesPerLine),
                l.BatchNumber,
                l.ExpiryDate))
            .ToList();
    }

    public async Task<LabelSheet> BuildAsync(LabelTemplateDto labelTemplate, IReadOnlyList<LabelItemRequest> items, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(labelTemplate);
        ArgumentNullException.ThrowIfNull(items);
        LabelTemplateDto template = labelTemplate;
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Products, Operations.View), cancellationToken).ConfigureAwait(false);
        if (items.Count == 0)
        {
            throw new DomainException("Добавете поне един артикул за етикети.");
        }

        if (items.Any(i => i.Copies < 1 || i.Copies > LabelLimits.MaxCopiesPerLine))
        {
            throw new DomainException($"Броят етикети на ред трябва да е между 1 и {LabelLimits.MaxCopiesPerLine}.");
        }

        int total = items.Sum(i => i.Copies);
        if (total > LabelLimits.MaxLabels)
        {
            throw new DomainException($"Избрани са {total} етикета. Най-много {LabelLimits.MaxLabels} етикета могат да се отпечатат наведнъж.");
        }

        if (template.WidthMm <= 0 || template.HeightMm <= 0 || template.WidthMm > 300 || template.HeightMm > 300)
        {
            throw new DomainException("Размерите на етикета трябва да са между 0 и 300 мм.");
        }

        ValidateLayout(template.Layout, template.WidthMm, template.HeightMm);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);

        long[] ids = items.Select(i => i.ProductId).Distinct().ToArray();
        var products = new Dictionary<long, (string Code, string Name, decimal SalePrice, string? Barcode)>();
        foreach (long[] chunk in ids.Chunk(500))
        {
            var found = await context.Products.AsNoTracking().Where(p => chunk.Contains(p.Id))
                .Select(p => new
                {
                    p.Id,
                    p.Code,
                    p.Name,
                    p.SalePrice,
                    Barcode = p.Barcodes.Where(b => b.IsPrimary).Select(b => b.Code).FirstOrDefault(),
                })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var product in found)
            {
                products[product.Id] = (product.Code, product.Name, product.SalePrice, product.Barcode);
            }
        }

        bool showPrice = template.Layout.ShowPrice && access.Has(Code(Resources.Reports, Operations.ViewSalePrice));
        string currency = CurrencySymbol(await _settings.GetAsync(SettingKeys.BaseCurrency, cancellationToken).ConfigureAwait(false));
        CultureInfo culture = CultureInfo.GetCultureInfo("bg-BG");
        var labels = new List<LabelData>(total);
        var barcodeCache = new Dictionary<long, (BarcodePattern? Pattern, string? Error)>();

        foreach (LabelItemRequest item in items)
        {
            if (!products.TryGetValue(item.ProductId, out var product))
            {
                throw new DomainException("Един от артикулите не е намерен.");
            }

            if (!barcodeCache.TryGetValue(item.ProductId, out var barcode))
            {
                barcode = EncodeBarcode(product.Barcode ?? product.Code, template.Layout.Barcode);
                barcodeCache[item.ProductId] = barcode;
            }

            string? price = showPrice ? product.SalePrice.ToString("N2", culture) + " " + currency : null;
            var label = new LabelData(
                product.Code,
                product.Name,
                price,
                template.Layout.ShowBatch ? item.BatchNumber : null,
                template.Layout.ShowExpiry ? item.ExpiryDate : null,
                barcode.Pattern,
                barcode.Error);
            labels.AddRange(Enumerable.Repeat(label, item.Copies));
        }

        return new LabelSheet(template, labels);
    }

    internal static void ValidateLayout(LabelLayout layout, decimal widthMm, decimal heightMm)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.FontSize < 5m || layout.FontSize > 36m)
        {
            throw new DomainException("Размерът на шрифта трябва да е между 5 и 36 пункта.");
        }

        if (layout.SheetColumns < 0 || layout.SheetRows < 0 || layout.SheetColumns > 10 || layout.SheetRows > 30)
        {
            throw new DomainException("Етикетите на лист A4 трябва да са до 10 колони и до 30 реда (0 – по един етикет на страница).");
        }

        if (layout.SheetColumns > 0 != layout.SheetRows > 0)
        {
            throw new DomainException("Посочете и колоните, и редовете на листа или оставете и двете 0.");
        }

        if (layout.SheetMarginMm < 0m || layout.SheetMarginMm > 30m)
        {
            throw new DomainException("Полето на листа трябва да е между 0 и 30 мм.");
        }

        if (layout.UsesSheet
            && ((layout.SheetColumns * widthMm) + (2 * layout.SheetMarginMm) > 210m || (layout.SheetRows * heightMm) + (2 * layout.SheetMarginMm) > 297m))
        {
            throw new DomainException("Етикетите не се побират на лист A4 (210×297 мм) при тези размери, колони, редове и поле.");
        }
    }

    private static (BarcodePattern? Pattern, string? Error) EncodeBarcode(string value, BarcodeSymbology symbology)
    {
        if (symbology == BarcodeSymbology.None)
        {
            return (null, null);
        }

        try
        {
            return (BarcodeEncoder.Encode(value, symbology), null);
        }
        catch (DomainException ex)
        {
            return (null, ex.Message);
        }
    }

    private static string CurrencySymbol(string? code) => code?.ToUpperInvariant() switch
    {
        "EUR" => "€",
        "BGN" => "лв.",
        null or "" => "€",
        { } other => other,
    };

    private static LabelTemplateDto ToDto(LabelTemplate template) =>
        new(template.Id, template.Version, template.Name, template.WidthMm, template.HeightMm, LabelLayout.FromJson(template.LayoutJson), template.IsDefault);
}
