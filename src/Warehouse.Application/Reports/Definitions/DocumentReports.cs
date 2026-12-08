using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Domain.Enums;

namespace Warehouse.Application.Reports.Definitions;

internal sealed record DocumentLineRow(
    long DocumentId, string? Number, DocumentType Type, DateOnly DocumentDate, long? SourceWarehouseId, long? TargetWarehouseId, long? PartnerId,
    string? Notes, long LineId, long ProductId, decimal BaseQuantity, decimal LineNetAmount, string? BatchNumber, decimal CostValue);

/// <summary>Редове на приключени документи за период; сторнираните документи не се включват, защото са анулирани по същество.</summary>
internal static class DocumentLineQuery
{
    public static async Task<List<DocumentLineRow>> LoadAsync(
        ReportContext context, ReportParameters parameters, IReadOnlyCollection<DocumentType> types, CancellationToken cancellationToken)
    {
        DateOnly from = context.From(parameters);
        DateOnly to = context.To(parameters);
        List<long> warehouses = context.WarehouseIds(parameters);
        Func<long, bool> productFilter = await context.ProductFilterAsync(parameters, cancellationToken).ConfigureAwait(false);
        long? partnerId = parameters.PartnerId;
        DocumentType[] typeArray = types.ToArray();

        var documents = await context.Db.StockDocuments.AsNoTracking()
            .Where(d => d.Status == DocumentStatus.Posted && typeArray.Contains(d.Type) && d.DocumentDate >= from && d.DocumentDate <= to)
            .Where(d => (d.SourceWarehouseId != null && warehouses.Contains(d.SourceWarehouseId.Value))
                || (d.TargetWarehouseId != null && warehouses.Contains(d.TargetWarehouseId.Value)))
            .Where(d => partnerId == null || d.PartnerId == partnerId)
            .Select(d => new { d.Id, d.Number, d.Type, d.DocumentDate, d.SourceWarehouseId, d.TargetWarehouseId, d.PartnerId, d.Notes })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var result = new List<DocumentLineRow>();
        foreach (var chunk in documents.Chunk(400))
        {
            long[] ids = chunk.Select(d => d.Id).ToArray();
            var lines = await context.Db.StockDocumentLines.AsNoTracking()
                .Where(l => ids.Contains(l.DocumentId))
                .Select(l => new { l.Id, l.DocumentId, l.ProductId, l.BaseQuantity, l.LineNetAmount, l.BatchNumber })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var costs = (await context.Db.StockMovements.AsNoTracking()
                    .Where(m => ids.Contains(m.DocumentId))
                    .Select(m => new { m.DocumentLineId, m.InValue, m.OutValue, m.Direction })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .GroupBy(m => m.DocumentLineId)
                .ToDictionary(g => g.Key, g => (In: g.Sum(m => m.InValue), Out: g.Sum(m => m.OutValue)));
            var byId = chunk.ToDictionary(d => d.Id);
            foreach (var line in lines.Where(l => productFilter(l.ProductId)))
            {
                var d = byId[line.DocumentId];
                (decimal inValue, decimal outValue) = costs.GetValueOrDefault(line.Id);
                result.Add(new DocumentLineRow(
                    d.Id, d.Number, d.Type, d.DocumentDate, d.SourceWarehouseId, d.TargetWarehouseId, d.PartnerId, d.Notes,
                    line.Id, line.ProductId, line.BaseQuantity, line.LineNetAmount, line.BatchNumber, Math.Max(inValue, outValue)));
            }
        }

        return result.OrderBy(r => r.DocumentDate).ThenBy(r => r.Number, StringComparer.Ordinal).ToList();
    }
}

/// <summary>10. Доставки (всички видове заприхождаване от външен източник или вътрешно) за период.</summary>
internal sealed class DeliveriesReport : IReportDefinition
{
    private static readonly DocumentType[] Types =
        { DocumentType.SupplierDelivery, DocumentType.WarehouseReceipt, DocumentType.CustomerReturn, DocumentType.InternalReceipt };

    public ReportDescriptor Descriptor { get; } = new(
        "deliveries", "Доставки по период", ReportCategories.Documents,
        "Приключени доставки, разписки, връщания от клиенти и вътрешни заприхождавания.",
        ReportParameterKinds.Period | ReportParameterKinds.Warehouse | ReportParameterKinds.Partner | ReportParameterKinds.Product | ReportParameterKinds.Category,
        ReportCategories.ViewReports, "partner");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<object?[]>();
        foreach (DocumentLineRow l in await DocumentLineQuery.LoadAsync(context, parameters, Types, cancellationToken).ConfigureAwait(false))
        {
            ReportProduct product = products[l.ProductId];
            rows.Add(new object?[]
            {
                l.DocumentDate, l.Number, ReportContext.DocumentTypeName(l.Type),
                await context.WarehouseAsync(l.TargetWarehouseId, cancellationToken).ConfigureAwait(false),
                await context.PartnerAsync(l.PartnerId, cancellationToken).ConfigureAwait(false),
                product.Code, product.Name, l.BatchNumber, l.BaseQuantity, product.UnitCode,
                l.BaseQuantity == 0 ? null : Math.Round(l.CostValue / l.BaseQuantity, 4), l.CostValue,
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Date("date", "Дата"), ReportColumn.Text("number", "Документ"), ReportColumn.Text("type", "Вид"),
            ReportColumn.Text("warehouse", "Склад"), ReportColumn.Text("partner", "Доставчик/клиент"), ReportColumn.Text("code", "Код"),
            ReportColumn.Text("name", "Артикул"), ReportColumn.Text("batch", "Партида"), ReportColumn.Quantity("quantity", "Количество"),
            ReportColumn.Text("unit", "М.ед."), ReportColumn.UnitCost("unitCost", "Ед. цена"), ReportColumn.Cost("value", "Стойност"),
        }, rows);
    }
}

/// <summary>11. Изписвания (продажби, вътрешни изписвания, връщания към доставчик) за период.</summary>
internal sealed class IssuesReport : IReportDefinition
{
    private static readonly DocumentType[] Types = { DocumentType.Sale, DocumentType.InternalIssue, DocumentType.SupplierReturn };

    public ReportDescriptor Descriptor { get; } = new(
        "issues", "Изписвания по период", ReportCategories.Documents,
        "Приключени продажби, вътрешни изписвания и връщания към доставчик със себестойност и продажна стойност.",
        ReportParameterKinds.Period | ReportParameterKinds.Warehouse | ReportParameterKinds.Partner | ReportParameterKinds.Product | ReportParameterKinds.Category,
        ReportCategories.ViewReports, "type");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<object?[]>();
        foreach (DocumentLineRow l in await DocumentLineQuery.LoadAsync(context, parameters, Types, cancellationToken).ConfigureAwait(false))
        {
            ReportProduct product = products[l.ProductId];
            rows.Add(new object?[]
            {
                l.DocumentDate, l.Number, ReportContext.DocumentTypeName(l.Type),
                await context.WarehouseAsync(l.SourceWarehouseId, cancellationToken).ConfigureAwait(false),
                await context.PartnerAsync(l.PartnerId, cancellationToken).ConfigureAwait(false),
                product.Code, product.Name, l.BaseQuantity, product.UnitCode, l.CostValue,
                l.Type == DocumentType.Sale ? l.LineNetAmount : null,
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Date("date", "Дата"), ReportColumn.Text("number", "Документ"), ReportColumn.Text("type", "Вид"),
            ReportColumn.Text("warehouse", "Склад"), ReportColumn.Text("partner", "Контрагент"), ReportColumn.Text("code", "Код"),
            ReportColumn.Text("name", "Артикул"), ReportColumn.Quantity("quantity", "Количество"), ReportColumn.Text("unit", "М.ед."),
            ReportColumn.Cost("cost", "Себестойност"), ReportColumn.SaleAmount("saleAmount", "Продажна стойност"),
        }, rows);
    }
}

/// <summary>12. Трансфери между складове и премествания между места.</summary>
internal sealed class TransfersReport : IReportDefinition
{
    private static readonly DocumentType[] Types = { DocumentType.Transfer, DocumentType.LocationMove };

    public ReportDescriptor Descriptor { get; } = new(
        "transfers", "Трансфери", ReportCategories.Documents,
        "Приключени трансфери между складове и премествания между складови места.",
        ReportParameterKinds.Period | ReportParameterKinds.Warehouse | ReportParameterKinds.Product | ReportParameterKinds.Category,
        ReportCategories.ViewReports);

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<object?[]>();
        foreach (DocumentLineRow l in await DocumentLineQuery.LoadAsync(context, parameters, Types, cancellationToken).ConfigureAwait(false))
        {
            ReportProduct product = products[l.ProductId];
            rows.Add(new object?[]
            {
                l.DocumentDate, l.Number, ReportContext.DocumentTypeName(l.Type),
                await context.WarehouseAsync(l.SourceWarehouseId, cancellationToken).ConfigureAwait(false),
                await context.WarehouseAsync(l.TargetWarehouseId ?? l.SourceWarehouseId, cancellationToken).ConfigureAwait(false),
                product.Code, product.Name, l.BaseQuantity, product.UnitCode, l.Type == DocumentType.Transfer ? l.CostValue : null,
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Date("date", "Дата"), ReportColumn.Text("number", "Документ"), ReportColumn.Text("type", "Вид"),
            ReportColumn.Text("from", "От склад"), ReportColumn.Text("to", "Към склад"), ReportColumn.Text("code", "Код"),
            ReportColumn.Text("name", "Артикул"), ReportColumn.Quantity("quantity", "Количество"), ReportColumn.Text("unit", "М.ед."),
            ReportColumn.Cost("value", "Стойност"),
        }, rows);
    }
}

/// <summary>14. Бракувани стоки с причината от документа.</summary>
internal sealed class ScrappedGoodsReport : IReportDefinition
{
    private static readonly DocumentType[] Types = { DocumentType.Scrap };

    public ReportDescriptor Descriptor { get; } = new(
        "scrapped", "Бракувани стоки", ReportCategories.Documents,
        "Приключени документи за брак със стойност и причина.",
        ReportParameterKinds.Period | ReportParameterKinds.Warehouse | ReportParameterKinds.Product | ReportParameterKinds.Category,
        ReportCategories.ViewReports);

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<object?[]>();
        foreach (DocumentLineRow l in await DocumentLineQuery.LoadAsync(context, parameters, Types, cancellationToken).ConfigureAwait(false))
        {
            ReportProduct product = products[l.ProductId];
            rows.Add(new object?[]
            {
                l.DocumentDate, l.Number, await context.WarehouseAsync(l.SourceWarehouseId, cancellationToken).ConfigureAwait(false),
                product.Code, product.Name, l.BatchNumber, l.BaseQuantity, product.UnitCode, l.CostValue, l.Notes,
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Date("date", "Дата"), ReportColumn.Text("number", "Документ"), ReportColumn.Text("warehouse", "Склад"),
            ReportColumn.Text("code", "Код"), ReportColumn.Text("name", "Артикул"), ReportColumn.Text("batch", "Партида"),
            ReportColumn.Quantity("quantity", "Количество"), ReportColumn.Text("unit", "М.ед."), ReportColumn.Cost("value", "Стойност"),
            ReportColumn.Text("reason", "Причина"),
        }, rows);
    }
}

/// <summary>13. Липси и излишъци от одобрени инвентаризации.</summary>
internal sealed class ShortagesSurplusesReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "shortages-surpluses", "Липси и излишъци", ReportCategories.Documents,
        "Разликите от одобрените инвентаризации за периода.",
        ReportParameterKinds.Period | ReportParameterKinds.Warehouse | ReportParameterKinds.Product | ReportParameterKinds.Category,
        ReportCategories.ViewReports, "inventory");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        DateOnly from = context.From(parameters);
        DateOnly to = context.To(parameters);
        List<long> warehouses = context.WarehouseIds(parameters);
        Func<long, bool> productFilter = await context.ProductFilterAsync(parameters, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        var inventories = await context.Db.InventoryDocuments.AsNoTracking()
            .Where(i => (i.Stage == InventoryStage.Approved || i.Stage == InventoryStage.Closed) && warehouses.Contains(i.WarehouseId))
            .Join(context.Db.StockDocuments.AsNoTracking(), i => i.StockDocumentId, d => d.Id, (i, d) => new { i.Id, i.WarehouseId, d.Number, d.DocumentDate })
            .Where(x => x.DocumentDate >= from && x.DocumentDate <= to)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        long[] ids = inventories.Select(i => i.Id).ToArray();
        var lines = await context.Db.InventoryLines.AsNoTracking()
            .Where(l => ids.Contains(l.InventoryDocumentId))
            .Select(l => new { l.InventoryDocumentId, l.ProductId, l.LocationId, l.BatchId, l.BookQuantity, l.FinalQuantity, l.Difference, l.DifferenceValue })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var byId = inventories.ToDictionary(i => i.Id);
        var rows = new List<object?[]>();
        foreach (var l in lines.Where(l => l.Difference is decimal d && d != 0 && productFilter(l.ProductId)))
        {
            var inventory = byId[l.InventoryDocumentId];
            ReportProduct product = products[l.ProductId];
            decimal difference = l.Difference!.Value;
            decimal value = l.DifferenceValue ?? 0m;
            rows.Add(new object?[]
            {
                inventory.DocumentDate, inventory.Number, await context.WarehouseAsync(inventory.WarehouseId, cancellationToken).ConfigureAwait(false),
                await context.LocationAsync(l.LocationId, cancellationToken).ConfigureAwait(false), product.Code, product.Name,
                (await context.BatchAsync(l.BatchId, cancellationToken).ConfigureAwait(false)).Number,
                l.BookQuantity, l.FinalQuantity, difference < 0 ? -difference : 0m, difference > 0 ? difference : 0m,
                value < 0 ? -value : 0m, value > 0 ? value : 0m,
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Date("date", "Дата"), ReportColumn.Text("inventory", "Инвентаризация"), ReportColumn.Text("warehouse", "Склад"),
            ReportColumn.Text("location", "Място"), ReportColumn.Text("code", "Код"), ReportColumn.Text("name", "Артикул"),
            ReportColumn.Text("batch", "Партида"), ReportColumn.Quantity("book", "Отчетно", summable: false),
            ReportColumn.Quantity("counted", "Преброено", summable: false), ReportColumn.Quantity("shortage", "Липса"),
            ReportColumn.Quantity("surplus", "Излишък"), ReportColumn.Cost("shortageValue", "Стойност липса"),
            ReportColumn.Cost("surplusValue", "Стойност излишък"),
        }, rows.OrderBy(r => (DateOnly)r[0]!).ToList());
    }
}

/// <summary>21. Доставки и връщания по доставчици.</summary>
internal sealed class SupplierReport : IReportDefinition
{
    private static readonly DocumentType[] Types = { DocumentType.SupplierDelivery, DocumentType.WarehouseReceipt, DocumentType.SupplierReturn };

    public ReportDescriptor Descriptor { get; } = new(
        "by-supplier", "Справка по доставчици", ReportCategories.Partners,
        "Доставени и върнати количества и стойности по доставчик и артикул.",
        ReportParameterKinds.Period | ReportParameterKinds.Warehouse | ReportParameterKinds.Partner | ReportParameterKinds.Product | ReportParameterKinds.Category,
        ReportCategories.ViewReports, "supplier");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        List<DocumentLineRow> lines = (await DocumentLineQuery.LoadAsync(context, parameters, Types, cancellationToken).ConfigureAwait(false))
            .Where(l => l.PartnerId is not null).ToList();
        var rows = new List<object?[]>();
        foreach (var group in lines.GroupBy(l => (l.PartnerId, l.ProductId)))
        {
            ReportProduct product = products[group.Key.ProductId];
            var received = group.Where(l => l.Type != DocumentType.SupplierReturn).ToList();
            var returned = group.Where(l => l.Type == DocumentType.SupplierReturn).ToList();
            rows.Add(new object?[]
            {
                await context.PartnerAsync(group.Key.PartnerId, cancellationToken).ConfigureAwait(false), product.Code, product.Name, product.UnitCode,
                group.Select(l => l.DocumentId).Distinct().Count(), received.Sum(l => l.BaseQuantity), received.Sum(l => l.CostValue),
                returned.Sum(l => l.BaseQuantity), returned.Sum(l => l.CostValue),
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Text("supplier", "Доставчик"), ReportColumn.Text("code", "Код"), ReportColumn.Text("name", "Артикул"),
            ReportColumn.Text("unit", "М.ед."), ReportColumn.Count("documents", "Документи", summable: true),
            ReportColumn.Quantity("received", "Доставено"), ReportColumn.Cost("receivedValue", "Стойност доставено"),
            ReportColumn.Quantity("returned", "Върнато"), ReportColumn.Cost("returnedValue", "Стойност върнато"),
        }, rows.OrderBy(r => (string)r[0]!, StringComparer.Ordinal).ThenBy(r => (string)r[1]!, StringComparer.Ordinal).ToList());
    }
}

/// <summary>22. Продажби и връщания по клиенти с марж.</summary>
internal sealed class CustomerReport : IReportDefinition
{
    private static readonly DocumentType[] Types = { DocumentType.Sale, DocumentType.CustomerReturn };

    public ReportDescriptor Descriptor { get; } = new(
        "by-customer", "Справка по клиенти", ReportCategories.Partners,
        "Продадени и върнати количества, продажна стойност, себестойност и марж по клиент и артикул.",
        ReportParameterKinds.Period | ReportParameterKinds.Warehouse | ReportParameterKinds.Partner | ReportParameterKinds.Product | ReportParameterKinds.Category,
        ReportCategories.ViewReports, "customer");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        List<DocumentLineRow> lines = (await DocumentLineQuery.LoadAsync(context, parameters, Types, cancellationToken).ConfigureAwait(false))
            .Where(l => l.PartnerId is not null).ToList();
        var rows = new List<object?[]>();
        foreach (var group in lines.GroupBy(l => (l.PartnerId, l.ProductId)))
        {
            ReportProduct product = products[group.Key.ProductId];
            var sold = group.Where(l => l.Type == DocumentType.Sale).ToList();
            var returned = group.Where(l => l.Type == DocumentType.CustomerReturn).ToList();
            decimal saleAmount = sold.Sum(l => l.LineNetAmount) - returned.Sum(l => l.LineNetAmount);
            decimal cost = sold.Sum(l => l.CostValue) - returned.Sum(l => l.CostValue);
            rows.Add(new object?[]
            {
                await context.PartnerAsync(group.Key.PartnerId, cancellationToken).ConfigureAwait(false), product.Code, product.Name, product.UnitCode,
                sold.Sum(l => l.BaseQuantity), returned.Sum(l => l.BaseQuantity), saleAmount, cost, saleAmount - cost,
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Text("customer", "Клиент"), ReportColumn.Text("code", "Код"), ReportColumn.Text("name", "Артикул"),
            ReportColumn.Text("unit", "М.ед."), ReportColumn.Quantity("sold", "Продадено"), ReportColumn.Quantity("returned", "Върнато"),
            ReportColumn.SaleAmount("saleAmount", "Продажна стойност (нето)"), ReportColumn.Cost("cost", "Себестойност (нето)"),
            new ReportColumn("margin", "Марж", ReportColumnKind.Money, true, PriceSensitivity.CostAndSalePrice),
        }, rows.OrderBy(r => (string)r[0]!, StringComparer.Ordinal).ThenBy(r => (string)r[1]!, StringComparer.Ordinal).ToList());
    }
}
