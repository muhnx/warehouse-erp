using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Warehouse.Application.ReadModels;

namespace Warehouse.Infrastructure.Persistence.Configurations;

/// <summary>
/// Изгледите (SQL VIEW) за справките. Създават се в миграция AddReportingViews; тук само се свързват с класовете
/// за четене. Нямат ключ и EF Core не ги проследява и не създава таблици за тях.
/// </summary>
internal static class ReportingViewNames
{
    public const string DocumentRegister = "vw_DocumentRegister";
    public const string ProductCatalog = "vw_ProductCatalog";
    public const string StockBalanceDetails = "vw_StockBalanceDetails";
}

internal sealed class DocumentRegisterRowConfiguration : IEntityTypeConfiguration<DocumentRegisterRow>
{
    public void Configure(EntityTypeBuilder<DocumentRegisterRow> builder)
    {
        builder.HasNoKey().ToView(ReportingViewNames.DocumentRegister);
    }
}

internal sealed class ProductCatalogRowConfiguration : IEntityTypeConfiguration<ProductCatalogRow>
{
    public void Configure(EntityTypeBuilder<ProductCatalogRow> builder)
    {
        builder.HasNoKey().ToView(ReportingViewNames.ProductCatalog);
        builder.Property(e => e.PurchasePrice).Price();
        builder.Property(e => e.SalePrice).Price();
        builder.Property(e => e.MinQuantity).Quantity();
    }
}

internal sealed class StockBalanceDetailsRowConfiguration : IEntityTypeConfiguration<StockBalanceDetailsRow>
{
    public void Configure(EntityTypeBuilder<StockBalanceDetailsRow> builder)
    {
        builder.HasNoKey().ToView(ReportingViewNames.StockBalanceDetails);
        builder.Property(e => e.Quantity).Quantity();
        builder.Property(e => e.ReservedQuantity).Quantity();
        builder.Property(e => e.TotalCost).Amount();
    }
}
