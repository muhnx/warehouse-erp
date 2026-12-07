using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Domain.Enums;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Application.Reports.Definitions;

/// <summary>Свободно количество (статус „налична“ без резервираното) по артикул в избраните складове.</summary>
internal static class AvailabilityQuery
{
    public static async Task<Dictionary<long, (decimal Total, decimal Available, decimal Value)>> LoadAsync(
        ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        List<BalanceRow> balances = await BalanceQuery.LoadAsync(context, parameters with { IncludeZero = true }, cancellationToken).ConfigureAwait(false);
        return balances.GroupBy(b => b.ProductId).ToDictionary(
            g => g.Key,
            g => (g.Sum(b => b.Quantity), g.Where(b => b.Status == StockStatus.Available).Sum(b => b.Quantity - b.Reserved), g.Sum(b => b.Value)));
    }
}

/// <summary>15. Резервирани количества по активни резервации.</summary>
internal sealed class ReservationsReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "reservations", "Резервирани количества", ReportCategories.Planning,
        "Активните резервации с клиент, документ, отворено количество и валидност.",
        ReportParameterKinds.Warehouse | ReportParameterKinds.Product | ReportParameterKinds.Category | ReportParameterKinds.Partner,
        ReportCategories.ViewReports, "customer");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        List<long> warehouses = context.WarehouseIds(parameters);
        Func<long, bool> productFilter = await context.ProductFilterAsync(parameters, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        long? partnerId = parameters.PartnerId;
        var reservations = await context.Db.Reservations.AsNoTracking()
            .Where(r => r.Status == ReservationStatus.Active && warehouses.Contains(r.WarehouseId))
            .Where(r => partnerId == null || r.CustomerId == partnerId)
            .Select(r => new { r.WarehouseId, r.ProductId, r.BatchId, r.CustomerId, r.SourceDocumentId, r.Quantity, r.FulfilledQuantity, r.ExpiresAtUtc })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        Dictionary<long, DocumentInfo> documents = await MovementQuery.DocumentsAsync(
            context, reservations.Where(r => r.SourceDocumentId is not null).Select(r => r.SourceDocumentId!.Value), cancellationToken).ConfigureAwait(false);
        var rows = new List<object?[]>();
        foreach (var r in reservations.Where(r => productFilter(r.ProductId)))
        {
            ReportProduct product = products[r.ProductId];
            rows.Add(new object?[]
            {
                await context.PartnerAsync(r.CustomerId, cancellationToken).ConfigureAwait(false),
                r.SourceDocumentId is long id && documents.TryGetValue(id, out DocumentInfo? document) ? document.Number : null,
                await context.WarehouseAsync(r.WarehouseId, cancellationToken).ConfigureAwait(false), product.Code, product.Name,
                (await context.BatchAsync(r.BatchId, cancellationToken).ConfigureAwait(false)).Number,
                r.Quantity, r.FulfilledQuantity, r.Quantity - r.FulfilledQuantity, product.UnitCode,
                r.ExpiresAtUtc is DateTime expires ? context.ToLocal(expires) : null,
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Text("customer", "Клиент"), ReportColumn.Text("document", "Резервация №"), ReportColumn.Text("warehouse", "Склад"),
            ReportColumn.Text("code", "Код"), ReportColumn.Text("name", "Артикул"), ReportColumn.Text("batch", "Партида"),
            ReportColumn.Quantity("reserved", "Резервирано"), ReportColumn.Quantity("fulfilled", "Изпълнено"),
            ReportColumn.Quantity("open", "Отворено"), ReportColumn.Text("unit", "М.ед."), ReportColumn.DateTime("expires", "Валидна до"),
        }, rows);
    }
}

/// <summary>16. Артикули със свободно количество под минималното.</summary>
internal sealed class BelowMinimumReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "below-minimum", "Артикули под минималното количество", ReportCategories.Planning,
        "Активни артикули, при които свободното количество е под минималното.",
        ReportParameterKinds.Warehouse | ReportParameterKinds.Category,
        ReportCategories.ViewReports, "category");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        Func<long, bool> productFilter = await context.ProductFilterAsync(parameters, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        var stock = await AvailabilityQuery.LoadAsync(context, parameters, cancellationToken).ConfigureAwait(false);
        var rows = new List<object?[]>();
        foreach (ReportProduct product in products.Values.Where(p => p.IsActive && p.MinQuantity > 0 && productFilter(p.Id)))
        {
            decimal available = stock.TryGetValue(product.Id, out var s) ? s.Available : 0m;
            if (available >= product.MinQuantity)
            {
                continue;
            }

            rows.Add(new object?[]
            {
                product.Code, product.Name, product.CategoryName, product.UnitCode, product.MinQuantity, product.ReorderPoint,
                available, product.MinQuantity - available,
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Text("code", "Код"), ReportColumn.Text("name", "Артикул"), ReportColumn.Text("category", "Категория"),
            ReportColumn.Text("unit", "М.ед."), ReportColumn.Quantity("min", "Минимум", summable: false),
            ReportColumn.Quantity("reorder", "Точка за презареждане", summable: false),
            ReportColumn.Quantity("available", "Свободно", summable: false), ReportColumn.Quantity("missing", "Недостиг"),
        }, rows.OrderBy(r => (string)r[0]!, StringComparer.Ordinal).ToList());
    }
}

/// <summary>
/// 17. Предложение за доставка: за артикулите със свободно количество до точката за презареждане (или минимума)
/// се предлага количество до максималното (или, ако няма максимум, до по-голямото от минимума и точката за презареждане).
/// </summary>
internal sealed class ReorderProposalReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "reorder-proposal", "Предложение за доставка", ReportCategories.Planning,
        "Количество за поръчка до максимума за артикулите на или под точката за презареждане, по доставчик.",
        ReportParameterKinds.Warehouse | ReportParameterKinds.Category | ReportParameterKinds.Partner,
        ReportCategories.ViewReports, "supplier");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        Func<long, bool> productFilter = await context.ProductFilterAsync(parameters, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        var stock = await AvailabilityQuery.LoadAsync(context, parameters, cancellationToken).ConfigureAwait(false);
        var rows = new List<object?[]>();
        foreach (ReportProduct product in products.Values.Where(p => p.IsActive && productFilter(p.Id)
                     && (parameters.PartnerId is null || p.DefaultSupplierId == parameters.PartnerId)))
        {
            decimal trigger = Math.Max(product.ReorderPoint, product.MinQuantity);
            if (trigger <= 0)
            {
                continue;
            }

            decimal available = stock.TryGetValue(product.Id, out var s) ? s.Available : 0m;
            if (available > trigger)
            {
                continue;
            }

            decimal target = product.MaxQuantity ?? trigger;
            decimal proposed = target - available;
            if (proposed <= 0)
            {
                continue;
            }

            rows.Add(new object?[]
            {
                product.DefaultSupplierId is null ? "(без доставчик)" : await context.PartnerAsync(product.DefaultSupplierId, cancellationToken).ConfigureAwait(false),
                product.Code, product.Name, product.UnitCode, available, product.MinQuantity, product.ReorderPoint, product.MaxQuantity,
                proposed, product.PurchasePrice, Math.Round(proposed * product.PurchasePrice, 2),
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Text("supplier", "Доставчик"), ReportColumn.Text("code", "Код"), ReportColumn.Text("name", "Артикул"),
            ReportColumn.Text("unit", "М.ед."), ReportColumn.Quantity("available", "Свободно", summable: false),
            ReportColumn.Quantity("min", "Минимум", summable: false), ReportColumn.Quantity("reorder", "Точка за презареждане", summable: false),
            ReportColumn.Quantity("max", "Максимум", summable: false), ReportColumn.Quantity("proposed", "Предложено"),
            ReportColumn.UnitCost("price", "Покупна цена"), ReportColumn.Cost("amount", "Стойност"),
        }, rows.OrderBy(r => (string)r[0]!, StringComparer.Ordinal).ThenBy(r => (string)r[1]!, StringComparer.Ordinal).ToList());
    }
}

/// <summary>18. Партиди с изтекъл срок или срок до избрания брой дни.</summary>
internal sealed class ExpiringBatchesReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "expiring", "Изтичащи срокове", ReportCategories.Planning,
        "Наличните партиди с изтекъл срок или срок в следващите N дни.",
        ReportParameterKinds.Warehouse | ReportParameterKinds.Product | ReportParameterKinds.Category | ReportParameterKinds.Days,
        ReportCategories.ViewReports, "state", DefaultDays: 30);

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        int days = parameters.Days ?? Descriptor.DefaultDays;
        DateOnly limit = context.Today.AddDays(days);
        List<BalanceRow> balances = await BalanceQuery.LoadAsync(context, parameters with { IncludeZero = false }, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<object?[]>();
        foreach (var group in balances.Where(b => b.BatchId is not null && b.Quantity > 0).GroupBy(b => (b.ProductId, b.BatchId, b.WarehouseId)))
        {
            (string number, DateOnly? expiry) = await context.BatchAsync(group.Key.BatchId, cancellationToken).ConfigureAwait(false);
            if (expiry is not DateOnly date || date > limit)
            {
                continue;
            }

            ReportProduct product = products[group.Key.ProductId];
            int daysLeft = date.DayNumber - context.Today.DayNumber;
            rows.Add(new object?[]
            {
                daysLeft < 0 ? "Изтекъл" : "Изтича", product.Code, product.Name, number, date, daysLeft,
                await context.WarehouseAsync(group.Key.WarehouseId, cancellationToken).ConfigureAwait(false),
                group.Sum(b => b.Quantity), product.UnitCode, group.Sum(b => b.Value),
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Text("state", "Състояние"), ReportColumn.Text("code", "Код"), ReportColumn.Text("name", "Артикул"),
            ReportColumn.Text("batch", "Партида"), ReportColumn.Date("expiry", "Срок на годност"), ReportColumn.Count("daysLeft", "Оставащи дни"),
            ReportColumn.Text("warehouse", "Склад"), ReportColumn.Quantity("quantity", "Количество"), ReportColumn.Text("unit", "М.ед."),
            ReportColumn.Cost("value", "Стойност"),
        }, rows.OrderBy(r => (DateOnly)r[4]!).ToList());
    }
}

/// <summary>19. Залежали артикули: наличност без изписване в последните N дни.</summary>
internal sealed class SlowMovingReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "slow-moving", "Залежали артикули", ReportCategories.Planning,
        "Артикули с наличност, които не са изписвани в последните N дни.",
        ReportParameterKinds.Warehouse | ReportParameterKinds.Category | ReportParameterKinds.Days,
        ReportCategories.ViewReports, "category", DefaultDays: 90);

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        int days = parameters.Days ?? Descriptor.DefaultDays;
        DateOnly since = context.Today.AddDays(-days);
        List<long> warehouses = context.WarehouseIds(parameters);
        Func<long, bool> productFilter = await context.ProductFilterAsync(parameters, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
        var stock = await AvailabilityQuery.LoadAsync(context, parameters, cancellationToken).ConfigureAwait(false);
        var lastDates = (await context.Db.StockMovements.AsNoTracking()
                .Where(m => warehouses.Contains(m.WarehouseId))
                .Select(m => new { m.ProductId, m.Direction, m.DocumentDate })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .GroupBy(m => m.ProductId)
            .ToDictionary(
                g => g.Key,
                g => (LastOut: g.Where(m => m.Direction == MovementDirection.Out).Select(m => (DateOnly?)m.DocumentDate).Max(),
                      LastIn: g.Where(m => m.Direction == MovementDirection.In).Select(m => (DateOnly?)m.DocumentDate).Max()));
        var rows = new List<object?[]>();
        foreach ((long productId, var s) in stock.Where(s => s.Value.Total > 0 && productFilter(s.Key)))
        {
            var dates = lastDates.GetValueOrDefault(productId);
            if (dates.LastOut is DateOnly lastOut && lastOut > since)
            {
                continue;
            }

            DateOnly? reference = dates.LastOut ?? dates.LastIn;
            ReportProduct product = products[productId];
            rows.Add(new object?[]
            {
                product.Code, product.Name, product.CategoryName, s.Total, product.UnitCode, s.Value, dates.LastIn, dates.LastOut,
                reference is DateOnly r ? context.Today.DayNumber - r.DayNumber : null,
            });
        }

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Text("code", "Код"), ReportColumn.Text("name", "Артикул"), ReportColumn.Text("category", "Категория"),
            ReportColumn.Quantity("quantity", "Количество"), ReportColumn.Text("unit", "М.ед."), ReportColumn.Cost("value", "Стойност"),
            ReportColumn.Date("lastIn", "Последна доставка"), ReportColumn.Date("lastOut", "Последно изписване"),
            ReportColumn.Count("idleDays", "Дни без движение"),
        }, rows.OrderByDescending(r => r[8] as int? ?? int.MaxValue).ToList());
    }
}

/// <summary>23. Действия на потребителите от журнала.</summary>
internal sealed class UserActionsReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "user-actions", "Действия на потребителите", ReportCategories.Audit,
        "Записите от журнала на действията за периода: вход, промени, приключване, сторно и др.",
        ReportParameterKinds.Period | ReportParameterKinds.User,
        Code(Resources.AuditLog, Operations.View), "user");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        DateOnly from = context.From(parameters);
        DateOnly to = context.To(parameters);
        DateTime fromUtc = TimeZoneInfo.ConvertTimeToUtc(from.ToDateTime(TimeOnly.MinValue), context.TimeZone);
        DateTime toUtc = TimeZoneInfo.ConvertTimeToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue), context.TimeZone);
        long? userId = parameters.UserId;
        var entries = await context.Db.AuditLogs.AsNoTracking()
            .Where(a => a.OccurredAtUtc >= fromUtc && a.OccurredAtUtc < toUtc)
            .Where(a => userId == null || a.UserId == userId)
            .OrderBy(a => a.Id)
            .Select(a => new { a.OccurredAtUtc, a.UserName, a.Action, a.EntityType, a.EntityId, a.Reason, a.MachineName })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        List<object?[]> rows = entries
            .Select(a => new object?[] { context.ToLocal(a.OccurredAtUtc), a.UserName, a.Action, a.EntityType, a.EntityId, a.Reason, a.MachineName })
            .ToList();
        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.DateTime("time", "Дата и час"), ReportColumn.Text("user", "Потребител"), ReportColumn.Text("action", "Операция"),
            ReportColumn.Text("entity", "Обект"), ReportColumn.Text("entityId", "Идентификатор"), ReportColumn.Text("reason", "Причина"),
            ReportColumn.Text("machine", "Компютър"),
        }, rows);
    }
}
