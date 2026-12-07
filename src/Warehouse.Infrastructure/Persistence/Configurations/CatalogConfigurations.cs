using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Partners;
using static Warehouse.Infrastructure.Persistence.Configurations.ModelBuilderExtensions;

namespace Warehouse.Infrastructure.Persistence.Configurations;

internal sealed class UnitOfMeasureConfiguration : IEntityTypeConfiguration<UnitOfMeasure>
{
    public void Configure(EntityTypeBuilder<UnitOfMeasure> builder)
    {
        builder.ToTable("UnitsOfMeasure", t =>
            t.HasCheckConstraint("CK_UnitsOfMeasure_DecimalPlaces", "\"DecimalPlaces\" BETWEEN 0 AND 4"));
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Code).HasMaxLength(UnitOfMeasure.MaxCodeLength).IsRequired();
        builder.Property(e => e.Name).HasMaxLength(UnitOfMeasure.MaxNameLength).IsRequired();
        builder.HasIndex(e => e.Code).IsUnique();
    }
}

internal sealed class TaxGroupConfiguration : IEntityTypeConfiguration<TaxGroup>
{
    public void Configure(EntityTypeBuilder<TaxGroup> builder)
    {
        builder.ToTable("TaxGroups", t =>
            t.HasCheckConstraint("CK_TaxGroups_RatePercent", $"{Num("RatePercent")} BETWEEN 0 AND 100"));
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Code).HasMaxLength(20).IsRequired();
        builder.Property(e => e.Name).HasMaxLength(100).IsRequired();
        builder.Property(e => e.RatePercent).HasPrecision(5, 2);
        builder.HasIndex(e => e.Code).IsUnique();
    }
}

internal sealed class ProductCategoryConfiguration : IEntityTypeConfiguration<ProductCategory>
{
    public void Configure(EntityTypeBuilder<ProductCategory> builder)
    {
        builder.ToTable("ProductCategories", t => t.HasCheckConstraint(VersionCheck("ProductCategories"), VersionCheckSql));
        builder.HasKey(e => e.Id);
        builder.ConfigureAuditable();
        builder.Property(e => e.Name).HasMaxLength(ProductCategory.MaxNameLength).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(500);
        builder.HasOne<ProductCategory>().WithMany().HasForeignKey(e => e.ParentId).OnDelete(DeleteBehavior.Restrict);

        // Уникалността (ParentId, Name) с NULL за коренните категории е израз IFNULL в миграцията.
        builder.HasIndex(e => e.ParentId);
    }
}

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("Products", t =>
        {
            t.HasCheckConstraint(VersionCheck("Products"), VersionCheckSql);
            t.HasCheckConstraint("CK_Products_PurchasePrice", $"{Num("PurchasePrice")} >= 0");
            t.HasCheckConstraint("CK_Products_SalePrice", $"{Num("SalePrice")} >= 0");
            t.HasCheckConstraint("CK_Products_MinQuantity", $"{Num("MinQuantity")} >= 0");
            t.HasCheckConstraint("CK_Products_ReorderPoint", $"{Num("ReorderPoint")} >= 0");
            t.HasCheckConstraint("CK_Products_MaxQuantity", $"\"MaxQuantity\" IS NULL OR {Num("MaxQuantity")} >= {Num("MinQuantity")}");
            t.HasCheckConstraint("CK_Products_ExpiryNeedsBatches", "\"TracksExpiry\" = 0 OR \"TracksBatches\" = 1");
        });
        builder.HasKey(e => e.Id);
        builder.ConfigureAuditable();
        builder.Property(e => e.Code).HasMaxLength(Product.MaxCodeLength).IsRequired();
        builder.Property(e => e.NormalizedCode).HasMaxLength(Product.MaxCodeLength).IsRequired();
        builder.Property(e => e.Name).HasMaxLength(Product.MaxNameLength).IsRequired();
        builder.Property(e => e.ShortName).HasMaxLength(Product.MaxShortNameLength);
        builder.Property(e => e.Description).HasMaxLength(2000);
        builder.Property(e => e.CatalogNumber).HasMaxLength(50);
        builder.Property(e => e.Manufacturer).HasMaxLength(100);
        builder.Property(e => e.ImagePath).HasMaxLength(500);
        builder.Property(e => e.PurchasePrice).Price();
        builder.Property(e => e.SalePrice).Price();
        builder.Property(e => e.MinQuantity).Quantity();
        builder.Property(e => e.MaxQuantity).Quantity();
        builder.Property(e => e.ReorderPoint).Quantity();
        builder.Ignore(e => e.PrimaryBarcode);

        builder.HasOne<ProductCategory>().WithMany().HasForeignKey(e => e.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(e => e.BaseUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BusinessPartner>().WithMany().HasForeignKey(e => e.DefaultSupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TaxGroup>().WithMany().HasForeignKey(e => e.TaxGroupId).OnDelete(DeleteBehavior.Restrict);

        // Мерните единици и баркодовете принадлежат изцяло на артикула. Приложението не позволява
        // изтриване на артикул с движения, а редовете в документите ги защитават с Restrict.
        builder.HasMany(e => e.Units).WithOne().HasForeignKey(u => u.ProductId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(e => e.Barcodes).WithOne().HasForeignKey(b => b.ProductId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(e => e.Units).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Navigation(e => e.Barcodes).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(e => e.NormalizedCode).IsUnique();
        builder.HasIndex(e => e.Name);
        builder.HasIndex(e => e.Manufacturer);
    }
}

internal sealed class ProductUnitConfiguration : IEntityTypeConfiguration<ProductUnit>
{
    public void Configure(EntityTypeBuilder<ProductUnit> builder)
    {
        builder.ToTable("ProductUnits", t => t.HasCheckConstraint("CK_ProductUnits_Factor", $"{Num("Factor")} > 0"));
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Factor).UnitCost();
        builder.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(e => e.UnitId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.ProductId, e.UnitId }).IsUnique();
    }
}

internal sealed class ProductBarcodeConfiguration : IEntityTypeConfiguration<ProductBarcode>
{
    public void Configure(EntityTypeBuilder<ProductBarcode> builder)
    {
        builder.ToTable("ProductBarcodes");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Code).HasMaxLength(ProductBarcode.MaxCodeLength).IsRequired();
        builder.HasOne<ProductUnit>().WithMany().HasForeignKey(e => e.ProductUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => e.Code).IsUnique();
        builder.HasIndex(e => e.ProductId).IsUnique().HasFilter("\"IsPrimary\" = 1").HasDatabaseName("UX_ProductBarcodes_Primary");
    }
}

internal sealed class PriceHistoryConfiguration : IEntityTypeConfiguration<PriceHistory>
{
    public void Configure(EntityTypeBuilder<PriceHistory> builder)
    {
        builder.ToTable("PriceHistory", t =>
        {
            t.HasCheckConstraint("CK_PriceHistory_OldPrice", $"{Num("OldPrice")} >= 0");
            t.HasCheckConstraint("CK_PriceHistory_NewPrice", $"{Num("NewPrice")} >= 0");
        });
        builder.HasKey(e => e.Id);
        builder.Property(e => e.OldPrice).Price();
        builder.Property(e => e.NewPrice).Price();
        builder.Property(e => e.Reason).HasMaxLength(500);
        builder.HasOne<Product>().WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.ProductId, e.ChangedAtUtc });
    }
}

internal sealed class BusinessPartnerConfiguration : IEntityTypeConfiguration<BusinessPartner>
{
    public void Configure(EntityTypeBuilder<BusinessPartner> builder)
    {
        builder.ToTable("BusinessPartners", t =>
        {
            t.HasCheckConstraint(VersionCheck("BusinessPartners"), VersionCheckSql);
            t.HasCheckConstraint("CK_BusinessPartners_Role", "\"IsSupplier\" = 1 OR \"IsCustomer\" = 1");
        });
        builder.HasKey(e => e.Id);
        builder.ConfigureAuditable();
        builder.Property(e => e.Code).HasMaxLength(BusinessPartner.MaxCodeLength).IsRequired();
        builder.Property(e => e.NormalizedCode).HasMaxLength(BusinessPartner.MaxCodeLength).IsRequired();
        builder.Property(e => e.Name).HasMaxLength(BusinessPartner.MaxNameLength).IsRequired();
        builder.Property(e => e.Eik).HasMaxLength(13);
        builder.Property(e => e.VatNumber).HasMaxLength(20);
        builder.Property(e => e.Address).HasMaxLength(300);
        builder.Property(e => e.City).HasMaxLength(100);
        builder.Property(e => e.ContactPerson).HasMaxLength(150);
        builder.Property(e => e.Phone).HasMaxLength(50);
        builder.Property(e => e.Email).HasMaxLength(200);
        builder.Property(e => e.BankName).HasMaxLength(150);
        builder.Property(e => e.Iban).HasMaxLength(34);
        builder.Property(e => e.Bic).HasMaxLength(11);
        builder.Property(e => e.Notes).HasMaxLength(2000);
        builder.HasIndex(e => e.NormalizedCode).IsUnique();
        builder.HasIndex(e => e.Eik).IsUnique().HasFilter("\"Eik\" IS NOT NULL");
        builder.HasIndex(e => e.Name);
    }
}
