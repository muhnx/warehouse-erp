using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.ReadModels;

namespace Warehouse.Application.Reports.Definitions;

/// <summary>24. Регистър на всички складови документи за период. Чете от изгледа vw_DocumentRegister.</summary>
internal sealed class DocumentRegisterReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "document-register", "Регистър на документите", ReportCategories.Documents,
        "Всички складови документи за периода с вид, статус, складове, контрагент, брой редове и съставител.",
        ReportParameterKinds.Period | ReportParameterKinds.Warehouse | ReportParameterKinds.Partner,
        ReportCategories.ViewReports, "type");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        DateOnly from = context.From(parameters);
        DateOnly to = context.To(parameters);
        List<long> warehouses = context.WarehouseIds(parameters);
        IQueryable<DocumentRegisterRow> query = context.Db.DocumentRegister
            .Where(d => d.DocumentDate >= from && d.DocumentDate <= to)
            .Where(d => (d.SourceWarehouseId != null && warehouses.Contains(d.SourceWarehouseId.Value))
                        || (d.TargetWarehouseId != null && warehouses.Contains(d.TargetWarehouseId.Value)));
        if (parameters.PartnerId is long partnerId)
        {
            query = query.Where(d => d.PartnerId == partnerId);
        }

        List<DocumentRegisterRow> documents = await query
            .OrderBy(d => d.DocumentDate).ThenBy(d => d.Number)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<object?[]> rows = documents.Select(d => new object?[]
        {
            d.DocumentDate, d.Number, ReportContext.DocumentTypeName(d.Type), ReportContext.DocumentStatusName(d.Status),
            d.SourceWarehouse ?? string.Empty, d.TargetWarehouse ?? string.Empty, d.PartnerName ?? string.Empty,
            d.ExternalNumber ?? string.Empty, d.LineCount, d.AuthorName ?? string.Empty,
        }).ToList();

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Date("date", "Дата"), ReportColumn.Text("number", "Номер"), ReportColumn.Text("type", "Вид"),
            ReportColumn.Text("status", "Статус"), ReportColumn.Text("source", "От склад"), ReportColumn.Text("target", "Към склад"),
            ReportColumn.Text("partner", "Контрагент"), ReportColumn.Text("external", "Външен №"), ReportColumn.Count("lines", "Редове", summable: true),
            ReportColumn.Text("author", "Съставил"),
        }, rows, ReportContext.Period(from, to));
    }
}

/// <summary>
/// 25. Каталог на артикулите с категория, ДДС група, основен баркод, доставчик, цени и текуща наличност.
/// Номенклатурата идва от изгледа vw_ProductCatalog, а наличността – от изгледа vw_StockBalanceDetails.
/// </summary>
internal sealed class ProductCatalogReport : IReportDefinition
{
    public ReportDescriptor Descriptor { get; } = new(
        "product-catalog", "Каталог на артикулите", ReportCategories.Stock,
        "Номенклатура на артикулите с категория, ДДС група, основен баркод, доставчик, цени и наличност в достъпните складове.",
        ReportParameterKinds.Warehouse | ReportParameterKinds.Product | ReportParameterKinds.Category,
        ReportCategories.ViewReports, "category");

    public async Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken)
    {
        Func<long, bool> productFilter = await context.ProductFilterAsync(parameters, cancellationToken).ConfigureAwait(false);
        List<long> warehouses = context.WarehouseIds(parameters);

        List<ProductCatalogRow> products = (await context.Db.ProductCatalog
                .OrderBy(p => p.Code)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .Where(p => productFilter(p.ProductId))
            .ToList();

        // Количествата се сумират в паметта с decimal: SQLite пази decimal като текст и SUM в SQL би загубил точност.
        var balances = await context.Db.StockBalanceDetails
            .Where(b => warehouses.Contains(b.WarehouseId))
            .Select(b => new { b.ProductId, b.Quantity, b.ReservedQuantity })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        Dictionary<long, (decimal Quantity, decimal Reserved)> stock = balances
            .GroupBy(b => b.ProductId)
            .ToDictionary(g => g.Key, g => (g.Sum(b => b.Quantity), g.Sum(b => b.ReservedQuantity)));

        List<object?[]> rows = products.Select(p =>
        {
            (decimal quantity, decimal reserved) = stock.GetValueOrDefault(p.ProductId);
            return new object?[]
            {
                p.Code, p.Name, p.CategoryName ?? string.Empty, p.UnitCode, p.TaxGroupName ?? string.Empty, p.PrimaryBarcode ?? string.Empty,
                p.SupplierName ?? string.Empty, p.Manufacturer ?? string.Empty, p.PurchasePrice, p.SalePrice,
                quantity, reserved, quantity - reserved, p.MinQuantity, p.IsActive ? "Да" : "Не",
            };
        }).ToList();

        return new ReportTable(Descriptor.Title, new[]
        {
            ReportColumn.Text("code", "Код"), ReportColumn.Text("name", "Наименование"), ReportColumn.Text("category", "Категория"),
            ReportColumn.Text("unit", "М.ед."), ReportColumn.Text("tax", "ДДС група"), ReportColumn.Text("barcode", "Баркод"),
            ReportColumn.Text("supplier", "Доставчик"), ReportColumn.Text("manufacturer", "Производител"),
            ReportColumn.UnitCost("purchasePrice", "Покупна цена"), ReportColumn.SalePrice("salePrice", "Продажна цена"),
            ReportColumn.Quantity("quantity", "Наличност"), ReportColumn.Quantity("reserved", "Резервирано"),
            ReportColumn.Quantity("available", "Свободно"), ReportColumn.Quantity("minimum", "Минимум", summable: false),
            ReportColumn.Text("active", "Активен"),
        }, rows);
    }
}
