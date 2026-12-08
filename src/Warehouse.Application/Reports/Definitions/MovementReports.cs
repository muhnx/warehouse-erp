using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;

namespace Warehouse.Application.Reports.Definitions;

internal sealed record MovementRow(
    long Id, long DocumentId, DateTime MovementDateUtc, DateOnly DocumentDate, long WarehouseId, long ProductId,
    MovementDirection Direction, decimal Quantity, decimal UnitCost, decimal InValue, decimal OutValue);

internal sealed record DocumentInfo(long Id, string? Number, DocumentType Type, long? PartnerId);

internal static class MovementQuery
{
    public static async Task<List<MovementRow>> LoadAsync(
        ReportContext context, List<long> warehouses, DateOnly? from, DateOnly to, Func<long, bool> productFilter, CancellationToken cancellationToken)
    {
        var query = context.Db.StockMovements.AsNoTracking().Where(m => warehouses.Contains(m.WarehouseId) && m.DocumentDate <= to);
        if (from is DateOnly start)
        {
            query = query.Where(m => m.DocumentDate >= start);
        }

        List<MovementRow> rows = await query
            .Select(m => new MovementRow(m.Id, m.DocumentId, m.MovementDateUtc, m.DocumentDate, m.WarehouseId, m.ProductId, m.Direction, m.Quantity, m.UnitCost, m.InValue, m.OutValue))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows.Where(r => productFilter(r.ProductId)).ToList();
    }

    public static async Task<Dictionary<long, DocumentInfo>> DocumentsAsync(ReportContext context, IEnumerable<long> ids, CancellationToken cancellationToken)
    {
        List<long> list = ids.Distinct().ToList();
        var documents = new Dictionary<long, DocumentInfo>();

        // SQLite ограничава броя параметри в една заявка, затова идентификаторите се подават на части.
        foreach (long[] chunk in list.Chunk(500))
        {
            foreach (DocumentInfo document in await context.Db.StockDocuments.AsNoTracking()
                         .Where(d => chunk.Contains(d.Id))
                         .Select(d => new DocumentInfo(d.Id, d.Number, d.Type, d.PartnerId))
                         .ToListAsync(cancellationToken)
                         .ConfigureAwait(false))
            {
                documents[document.Id] = document;
            }
        }

        return documents;
    }
}

/// <summary>7. Движения на артикули за период.</summary>
internal sealed class ProductMovementsReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "product-movements", "Движения на артикул", ReportCategories.Movements,
        "Всички приключени движения за периода с документ, посока, количество и стойност.",
        ReportParameterKinds.Period | ReportParameterKinds.Warehouse | ReportParameterKinds.Product | ReportParameterKinds.Category,
        ReportCategories.ViewReports, "name");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        Func<long, bool> productFilter = await context.ProductFilterAsync(parameters, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        List<MovementRow> movements = await MovementQuery.LoadAsync(
            context, context.WarehouseIds(parameters), context.From(parameters), context.To(parameters), productFilter, cancellationToken).ConfigureAwait(false);
        Dictionary<long, DocumentInfo> documents = await MovementQuery.DocumentsAsync(context, movements.Select(m => m.DocumentId), cancellationToken).ConfigureAwait(false);

        var rows = new List<object?[]>();
        foreach (MovementRow m in movements.OrderBy(m => m.DocumentDate).ThenBy(m => m.MovementDateUtc).ThenBy(m => m.Id))
        {
            ReportProduct product = products[m.ProductId];
            DocumentInfo document = documents[m.DocumentId];
            bool incoming = m.Direction == MovementDirection.In;
            rows.Add(new object?[]
            {
                m.DocumentDate, document.Number, ReportContext.DocumentTypeName(document.Type),
                await context.WarehouseAsync(m.WarehouseId, cancellationToken).ConfigureAwait(false),
                await context.PartnerAsync(document.PartnerId, cancellationToken).ConfigureAwait(false),
                product.Code, product.Name,
                incoming ? m.Quantity : 0m, incoming ? 0m : m.Quantity, product.UnitCode, m.UnitCost, m.InValue, m.OutValue,
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Date("date", "Дата"), ReportColumn.Text("number", "Документ"), ReportColumn.Text("type", "Вид"),
            ReportColumn.Text("warehouse", "Склад"), ReportColumn.Text("partner", "Контрагент"), ReportColumn.Text("code", "Код"),
            ReportColumn.Text("name", "Артикул"), ReportColumn.Quantity("in", "Приход"), ReportColumn.Quantity("out", "Разход"),
            ReportColumn.Text("unit", "М.ед."), ReportColumn.UnitCost("unitCost", "Ед. себестойност"),
            ReportColumn.Cost("inValue", "Стойност приход"), ReportColumn.Cost("outValue", "Стойност разход"),
        }, rows);
    }
}

/// <summary>8. Складов картон: начално салдо, движенията с текущ остатък и крайно салдо за един артикул.</summary>
internal sealed class StockCardReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "stock-card", "Складов картон", ReportCategories.Movements,
        "Начален остатък, всяко движение с текущия остатък и краен остатък за избран артикул.",
        ReportParameterKinds.Period | ReportParameterKinds.Warehouse | ReportParameterKinds.Product,
        ReportCategories.ViewReports);

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        long productId = parameters.ProductId ?? throw new DomainException("Изберете артикул за складовия картон.");
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        ReportProduct product = products.TryGetValue(productId, out ReportProduct? found) ? found : throw new DomainException("Артикулът не е намерен.");
        DateOnly from = context.From(parameters);
        DateOnly to = context.To(parameters);
        List<MovementRow> all = await MovementQuery.LoadAsync(context, context.WarehouseIds(parameters), null, to, id => id == productId, cancellationToken).ConfigureAwait(false);

        decimal balanceQuantity = all.Where(m => m.DocumentDate < from).Sum(Signed);
        decimal balanceValue = all.Where(m => m.DocumentDate < from).Sum(m => m.InValue - m.OutValue);
        List<MovementRow> period = all.Where(m => m.DocumentDate >= from).OrderBy(m => m.DocumentDate).ThenBy(m => m.MovementDateUtc).ThenBy(m => m.Id).ToList();
        Dictionary<long, DocumentInfo> documents = await MovementQuery.DocumentsAsync(context, period.Select(m => m.DocumentId), cancellationToken).ConfigureAwait(false);

        var rows = new List<object?[]>
        {
            new object?[] { from, null, "Начален остатък", null, null, null, null, balanceQuantity, null, null, balanceValue },
        };
        foreach (MovementRow m in period)
        {
            DocumentInfo document = documents[m.DocumentId];
            balanceQuantity += Signed(m);
            balanceValue += m.InValue - m.OutValue;
            bool incoming = m.Direction == MovementDirection.In;
            rows.Add(new object?[]
            {
                m.DocumentDate, document.Number, ReportContext.DocumentTypeName(document.Type),
                await context.WarehouseAsync(m.WarehouseId, cancellationToken).ConfigureAwait(false),
                await context.PartnerAsync(document.PartnerId, cancellationToken).ConfigureAwait(false),
                incoming ? m.Quantity : null, incoming ? null : m.Quantity, balanceQuantity,
                incoming ? m.InValue : null, incoming ? null : m.OutValue, balanceValue,
            });
        }

        rows.Add(new object?[] { to, null, "Краен остатък", null, null, null, null, balanceQuantity, null, null, balanceValue });
        return new ReportTable($"{Descriptor.Title}: {product.Code} – {product.Name} ({product.UnitCode})", new[]
        {
            ReportColumn.Date("date", "Дата"), ReportColumn.Text("number", "Документ"), ReportColumn.Text("type", "Вид"),
            ReportColumn.Text("warehouse", "Склад"), ReportColumn.Text("partner", "Контрагент"),
            ReportColumn.Quantity("in", "Приход", summable: false), ReportColumn.Quantity("out", "Разход", summable: false),
            ReportColumn.Quantity("balance", "Остатък", summable: false),
            ReportColumn.Cost("inValue", "Стойност приход", summable: false), ReportColumn.Cost("outValue", "Стойност разход", summable: false),
            ReportColumn.Cost("balanceValue", "Остатъчна стойност", summable: false),
        }, rows);
    }

    private static decimal Signed(MovementRow m) => m.Direction == MovementDirection.In ? m.Quantity : -m.Quantity;
}

/// <summary>9. Оборотна ведомост: начален остатък, приход, разход и краен остатък по артикул и склад.</summary>
internal sealed class TurnoverSheetReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "turnover-sheet", "Оборотна ведомост", ReportCategories.Movements,
        "Начален остатък, приход, разход и краен остатък в количество и стойност за периода.",
        ReportParameterKinds.Period | ReportParameterKinds.Warehouse | ReportParameterKinds.Product | ReportParameterKinds.Category,
        ReportCategories.ViewReports, "warehouse");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        DateOnly from = context.From(parameters);
        Func<long, bool> productFilter = await context.ProductFilterAsync(parameters, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        List<MovementRow> all = await MovementQuery.LoadAsync(context, context.WarehouseIds(parameters), null, context.To(parameters), productFilter, cancellationToken)
            .ConfigureAwait(false);

        var rows = new List<object?[]>();
        foreach (var group in all.GroupBy(m => (m.ProductId, m.WarehouseId)))
        {
            List<MovementRow> before = group.Where(m => m.DocumentDate < from).ToList();
            List<MovementRow> during = group.Where(m => m.DocumentDate >= from).ToList();
            decimal openingQuantity = before.Sum(m => m.Direction == MovementDirection.In ? m.Quantity : -m.Quantity);
            decimal openingValue = before.Sum(m => m.InValue - m.OutValue);
            decimal inQuantity = during.Where(m => m.Direction == MovementDirection.In).Sum(m => m.Quantity);
            decimal outQuantity = during.Where(m => m.Direction == MovementDirection.Out).Sum(m => m.Quantity);
            decimal inValue = during.Sum(m => m.InValue);
            decimal outValue = during.Sum(m => m.OutValue);
            if (openingQuantity == 0 && inQuantity == 0 && outQuantity == 0)
            {
                continue;
            }

            ReportProduct product = products[group.Key.ProductId];
            rows.Add(new object?[]
            {
                await context.WarehouseAsync(group.Key.WarehouseId, cancellationToken).ConfigureAwait(false),
                product.Code, product.Name, product.UnitCode,
                openingQuantity, openingValue, inQuantity, inValue, outQuantity, outValue,
                openingQuantity + inQuantity - outQuantity, openingValue + inValue - outValue,
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Text("warehouse", "Склад"), ReportColumn.Text("code", "Код"), ReportColumn.Text("name", "Артикул"),
            ReportColumn.Text("unit", "М.ед."),
            ReportColumn.Quantity("openingQuantity", "Нач. к-во"), ReportColumn.Cost("openingValue", "Нач. стойност"),
            ReportColumn.Quantity("inQuantity", "Приход к-во"), ReportColumn.Cost("inValue", "Приход стойност"),
            ReportColumn.Quantity("outQuantity", "Разход к-во"), ReportColumn.Cost("outValue", "Разход стойност"),
            ReportColumn.Quantity("closingQuantity", "Краен к-во"), ReportColumn.Cost("closingValue", "Крайна стойност"),
        }, rows.OrderBy(r => (string)r[0]!, StringComparer.Ordinal).ThenBy(r => (string)r[1]!, StringComparer.Ordinal).ToList());
    }
}
