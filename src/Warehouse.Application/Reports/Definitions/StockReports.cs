using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Domain.Enums;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Application.Reports.Definitions;

internal static class ReportCategories
{
    public const string Stock = "Наличности";
    public const string Movements = "Движения";
    public const string Documents = "Документи";
    public const string Planning = "Планиране и контрол";
    public const string Partners = "Контрагенти";
    public const string Audit = "Журнал";

    public static readonly string ViewReports = Code(Resources.Reports, Operations.View);
    public static readonly string ViewCost = Code(Resources.Reports, Operations.ViewCost);
}

/// <summary>Текущите остатъци по склад, място, артикул, партида, сериен номер и статус.</summary>
internal static class BalanceQuery
{
    public static async Task<List<BalanceRow>> LoadAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        List<long> warehouses = context.WarehouseIds(parameters);
        Func<long, bool> productFilter = await context.ProductFilterAsync(parameters, cancellationToken).ConfigureAwait(false);
        var rows = await context.Db.StockBalances.AsNoTracking()
            .Where(b => warehouses.Contains(b.WarehouseId))
            .Select(b => new BalanceRow(b.WarehouseId, b.LocationId, b.ProductId, b.BatchId, b.SerialNumberId, b.Status, b.Quantity, b.ReservedQuantity, b.TotalCost))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows.Where(r => productFilter(r.ProductId) && (parameters.IncludeZero || r.Quantity != 0)).ToList();
    }
}

internal sealed record BalanceRow(
    long WarehouseId, long? LocationId, long ProductId, long? BatchId, long? SerialNumberId, StockStatus Status, decimal Quantity, decimal Reserved, decimal Value);

/// <summary>1. Текуща наличност по артикул и склад.</summary>
internal sealed class CurrentStockReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "current-stock", "Текуща наличност", ReportCategories.Stock,
        "Количество, резервирано, свободно и стойност по артикул и склад.",
        ReportParameterKinds.Warehouse | ReportParameterKinds.Product | ReportParameterKinds.Category | ReportParameterKinds.IncludeZero,
        ReportCategories.ViewReports, "warehouse");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        List<BalanceRow> balances = await BalanceQuery.LoadAsync(context, parameters, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<object?[]>();
        foreach (var group in balances.GroupBy(b => (b.ProductId, b.WarehouseId)))
        {
            ReportProduct product = products[group.Key.ProductId];
            decimal quantity = group.Sum(b => b.Quantity);
            decimal reserved = group.Sum(b => b.Reserved);
            decimal available = group.Where(b => b.Status == StockStatus.Available).Sum(b => b.Quantity - b.Reserved);
            decimal blocked = group.Where(b => b.Status != StockStatus.Available).Sum(b => b.Quantity);
            decimal value = group.Sum(b => b.Value);
            rows.Add(new object?[]
            {
                product.Code, product.Name, product.CategoryName, product.UnitCode,
                await context.WarehouseAsync(group.Key.WarehouseId, cancellationToken).ConfigureAwait(false),
                quantity, reserved, available, blocked, quantity == 0 ? null : Math.Round(value / quantity, 4), value,
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Text("code", "Код"), ReportColumn.Text("name", "Артикул"), ReportColumn.Text("category", "Категория"),
            ReportColumn.Text("unit", "М.ед."), ReportColumn.Text("warehouse", "Склад"),
            ReportColumn.Quantity("quantity", "Количество"), ReportColumn.Quantity("reserved", "Резервирано"),
            ReportColumn.Quantity("available", "Свободно"), ReportColumn.Quantity("blocked", "Блокирано/повредено"),
            ReportColumn.UnitCost("unitCost", "Ср. цена"), ReportColumn.Cost("value", "Стойност"),
        }, rows.OrderBy(r => (string)r[0]!, StringComparer.Ordinal).ToList());
    }
}

/// <summary>2. Наличност към минала дата, изчислена от движенията.</summary>
internal sealed class StockAsOfDateReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "stock-as-of", "Наличност към дата", ReportCategories.Stock,
        "Количество и стойност към края на избрания ден, изчислени от приключените движения.",
        ReportParameterKinds.AsOfDate | ReportParameterKinds.Warehouse | ReportParameterKinds.Product | ReportParameterKinds.Category | ReportParameterKinds.IncludeZero,
        ReportCategories.ViewReports, "warehouse");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        DateOnly date = parameters.AsOfDate ?? context.Today;
        List<long> warehouses = context.WarehouseIds(parameters);
        Func<long, bool> productFilter = await context.ProductFilterAsync(parameters, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        var movements = await context.Db.StockMovements.AsNoTracking()
            .Where(m => warehouses.Contains(m.WarehouseId) && m.DocumentDate <= date)
            .Select(m => new { m.ProductId, m.WarehouseId, m.Direction, m.Quantity, m.InValue, m.OutValue })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var rows = new List<object?[]>();
        foreach (var group in movements.Where(m => productFilter(m.ProductId)).GroupBy(m => (m.ProductId, m.WarehouseId)))
        {
            decimal quantity = group.Sum(m => m.Direction == MovementDirection.In ? m.Quantity : -m.Quantity);
            decimal value = group.Sum(m => m.InValue - m.OutValue);
            if (quantity == 0 && !parameters.IncludeZero)
            {
                continue;
            }

            ReportProduct product = products[group.Key.ProductId];
            rows.Add(new object?[]
            {
                product.Code, product.Name, product.CategoryName, product.UnitCode,
                await context.WarehouseAsync(group.Key.WarehouseId, cancellationToken).ConfigureAwait(false), quantity, value,
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Text("code", "Код"), ReportColumn.Text("name", "Артикул"), ReportColumn.Text("category", "Категория"),
            ReportColumn.Text("unit", "М.ед."), ReportColumn.Text("warehouse", "Склад"),
            ReportColumn.Quantity("quantity", "Количество"), ReportColumn.Cost("value", "Стойност"),
        }, rows.OrderBy(r => (string)r[0]!, StringComparer.Ordinal).ToList());
    }
}

/// <summary>3. Обобщена наличност по складове.</summary>
internal sealed class StockByWarehouseReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "stock-by-warehouse", "Наличност по складове", ReportCategories.Stock,
        "Брой артикули, количество, резервирано и стойност за всеки склад.",
        ReportParameterKinds.Warehouse | ReportParameterKinds.Category,
        ReportCategories.ViewReports);

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        List<BalanceRow> balances = await BalanceQuery.LoadAsync(context, parameters with { IncludeZero = false }, cancellationToken).ConfigureAwait(false);
        var rows = new List<object?[]>();
        foreach (var group in balances.GroupBy(b => b.WarehouseId))
        {
            rows.Add(new object?[]
            {
                await context.WarehouseAsync(group.Key, cancellationToken).ConfigureAwait(false),
                group.Where(b => b.Quantity > 0).Select(b => b.ProductId).Distinct().Count(),
                group.Sum(b => b.Quantity), group.Sum(b => b.Reserved),
                group.Where(b => b.Status != StockStatus.Available).Sum(b => b.Quantity), group.Sum(b => b.Value),
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Text("warehouse", "Склад"), ReportColumn.Count("products", "Артикули", summable: true),
            ReportColumn.Quantity("quantity", "Количество"), ReportColumn.Quantity("reserved", "Резервирано"),
            ReportColumn.Quantity("blocked", "Блокирано/повредено"), ReportColumn.Cost("value", "Стойност"),
        }, rows.OrderBy(r => (string)r[0]!, StringComparer.Ordinal).ToList());
    }
}

/// <summary>4. Наличност по складови места.</summary>
internal sealed class StockByLocationReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "stock-by-location", "Наличност по складови места", ReportCategories.Stock,
        "Какво има на всяко складово място, с партида и статус.",
        ReportParameterKinds.Warehouse | ReportParameterKinds.Product | ReportParameterKinds.Category,
        ReportCategories.ViewReports, "location");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        List<BalanceRow> balances = await BalanceQuery.LoadAsync(context, parameters with { IncludeZero = false }, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<object?[]>();
        foreach (BalanceRow b in balances)
        {
            ReportProduct product = products[b.ProductId];
            rows.Add(new object?[]
            {
                await context.WarehouseAsync(b.WarehouseId, cancellationToken).ConfigureAwait(false),
                b.LocationId is null ? "(без място)" : await context.LocationAsync(b.LocationId, cancellationToken).ConfigureAwait(false),
                product.Code, product.Name, (await context.BatchAsync(b.BatchId, cancellationToken).ConfigureAwait(false)).Number,
                await context.SerialAsync(b.SerialNumberId, cancellationToken).ConfigureAwait(false),
                ReportContext.StatusName(b.Status), b.Quantity, product.UnitCode, b.Value,
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Text("warehouse", "Склад"), ReportColumn.Text("location", "Място"), ReportColumn.Text("code", "Код"),
            ReportColumn.Text("name", "Артикул"), ReportColumn.Text("batch", "Партида"), ReportColumn.Text("serial", "Сериен №"),
            ReportColumn.Text("status", "Статус"), ReportColumn.Quantity("quantity", "Количество"), ReportColumn.Text("unit", "М.ед."),
            ReportColumn.Cost("value", "Стойност"),
        }, rows.OrderBy(r => (string)r[0]!, StringComparer.Ordinal).ThenBy(r => (string)r[1]!, StringComparer.Ordinal).ToList());
    }
}

/// <summary>5. Наличност по партиди със срок на годност.</summary>
internal sealed class StockByBatchReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "stock-by-batch", "Наличност по партиди", ReportCategories.Stock,
        "Количество и стойност по партида, със срок на годност.",
        ReportParameterKinds.Warehouse | ReportParameterKinds.Product | ReportParameterKinds.Category,
        ReportCategories.ViewReports, "name");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        List<BalanceRow> balances = await BalanceQuery.LoadAsync(context, parameters with { IncludeZero = false }, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<object?[]>();
        foreach (var group in balances.Where(b => b.BatchId is not null).GroupBy(b => (b.ProductId, b.BatchId, b.WarehouseId)))
        {
            ReportProduct product = products[group.Key.ProductId];
            (string number, DateOnly? expiry) = await context.BatchAsync(group.Key.BatchId, cancellationToken).ConfigureAwait(false);
            rows.Add(new object?[]
            {
                product.Code, product.Name, number, expiry,
                await context.WarehouseAsync(group.Key.WarehouseId, cancellationToken).ConfigureAwait(false),
                group.Sum(b => b.Quantity), product.UnitCode, group.Sum(b => b.Value),
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Text("code", "Код"), ReportColumn.Text("name", "Артикул"), ReportColumn.Text("batch", "Партида"),
            ReportColumn.Date("expiry", "Срок на годност"), ReportColumn.Text("warehouse", "Склад"),
            ReportColumn.Quantity("quantity", "Количество"), ReportColumn.Text("unit", "М.ед."), ReportColumn.Cost("value", "Стойност"),
        }, rows.OrderBy(r => (string)r[0]!, StringComparer.Ordinal).ThenBy(r => r[3] as DateOnly? ?? DateOnly.MaxValue).ToList());
    }
}

/// <summary>6. Серийни номера и къде се намират.</summary>
internal sealed class StockBySerialReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "stock-by-serial", "Наличност по серийни номера", ReportCategories.Stock,
        "Серийните номера в наличност; с „Включи нулеви“ и изписаните и бракуваните.",
        ReportParameterKinds.Warehouse | ReportParameterKinds.Product | ReportParameterKinds.Category | ReportParameterKinds.IncludeZero,
        ReportCategories.ViewReports, "name");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        List<long> warehouses = context.WarehouseIds(parameters);
        Func<long, bool> productFilter = await context.ProductFilterAsync(parameters, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        var serials = await context.Db.SerialNumbers.AsNoTracking()
            .Select(s => new { s.ProductId, s.Serial, s.BatchId, s.Status, s.CurrentWarehouseId, s.CurrentLocationId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var rows = new List<object?[]>();
        foreach (var s in serials.Where(s => productFilter(s.ProductId)))
        {
            bool inStock = s.Status == SerialNumberStatus.InStock && s.CurrentWarehouseId is long w && warehouses.Contains(w);
            if (!inStock && !(parameters.IncludeZero && parameters.WarehouseId is null))
            {
                continue;
            }

            ReportProduct product = products[s.ProductId];
            rows.Add(new object?[]
            {
                product.Code, product.Name, s.Serial, ReportContext.SerialStatusName(s.Status),
                await context.WarehouseAsync(s.CurrentWarehouseId, cancellationToken).ConfigureAwait(false),
                await context.LocationAsync(s.CurrentLocationId, cancellationToken).ConfigureAwait(false),
                (await context.BatchAsync(s.BatchId, cancellationToken).ConfigureAwait(false)).Number,
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Text("code", "Код"), ReportColumn.Text("name", "Артикул"), ReportColumn.Text("serial", "Сериен №"),
            ReportColumn.Text("status", "Статус"), ReportColumn.Text("warehouse", "Склад"), ReportColumn.Text("location", "Място"),
            ReportColumn.Text("batch", "Партида"),
        }, rows.OrderBy(r => (string)r[0]!, StringComparer.Ordinal).ThenBy(r => (string)r[2]!, StringComparer.Ordinal).ToList());
    }
}

/// <summary>20. Стойност на склада по склад и категория.</summary>
internal sealed class WarehouseValueReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "warehouse-value", "Стойност на склада", ReportCategories.Stock,
        "Стойност на наличността по склад и категория по метода на остойностяване.",
        ReportParameterKinds.Warehouse | ReportParameterKinds.Category,
        ReportCategories.ViewCost, "warehouse");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        List<BalanceRow> balances = await BalanceQuery.LoadAsync(context, parameters with { IncludeZero = false }, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<object?[]>();
        foreach (var group in balances.GroupBy(b => (b.WarehouseId, Category: products[b.ProductId].CategoryName)))
        {
            rows.Add(new object?[]
            {
                await context.WarehouseAsync(group.Key.WarehouseId, cancellationToken).ConfigureAwait(false),
                group.Key.Category.Length == 0 ? "(без категория)" : group.Key.Category,
                group.Select(b => b.ProductId).Distinct().Count(), group.Sum(b => b.Quantity), group.Sum(b => b.Value),
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Text("warehouse", "Склад"), ReportColumn.Text("category", "Категория"),
            ReportColumn.Count("products", "Артикули", summable: true), ReportColumn.Quantity("quantity", "Количество"),
            ReportColumn.Cost("value", "Стойност"),
        }, rows.OrderBy(r => (string)r[0]!, StringComparer.Ordinal).ThenBy(r => (string)r[1]!, StringComparer.Ordinal).ToList());
    }
}
