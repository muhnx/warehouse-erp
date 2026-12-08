using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Documents;
using Warehouse.Domain.Inventory;
using Warehouse.Domain.Security;
using Warehouse.Domain.Stock;
using Warehouse.Domain.Warehousing;
using static Warehouse.Infrastructure.Persistence.Configurations.ModelBuilderExtensions;
using WarehouseEntity = Warehouse.Domain.Warehousing.Warehouse;

namespace Warehouse.Infrastructure.Persistence.Configurations;

internal sealed class InventoryDocumentConfiguration : IEntityTypeConfiguration<InventoryDocument>
{
    public void Configure(EntityTypeBuilder<InventoryDocument> builder)
    {
        builder.ToTable("InventoryDocuments", t =>
        {
            t.HasCheckConstraint(VersionCheck("InventoryDocuments"), VersionCheckSql);
            t.HasCheckConstraint("CK_InventoryDocuments_Stage", "\"Stage\" BETWEEN 1 AND 6");
        });
        builder.HasKey(e => e.Id);
        builder.ConfigureAuditable();
        builder.Property(e => e.ScopeJson).HasMaxLength(4000).IsRequired();
        builder.HasOne<StockDocument>().WithMany().HasForeignKey(e => e.StockDocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WarehouseEntity>().WithMany().HasForeignKey(e => e.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.ApprovedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(e => e.Lines).WithOne().HasForeignKey(l => l.InventoryDocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(e => e.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(e => e.StockDocumentId).IsUnique();
        builder.HasIndex(e => new { e.WarehouseId, e.Stage });
    }
}

internal sealed class InventoryLineConfiguration : IEntityTypeConfiguration<InventoryLine>
{
    public void Configure(EntityTypeBuilder<InventoryLine> builder)
    {
        builder.ToTable("InventoryLines", t =>
        {
            t.HasCheckConstraint("CK_InventoryLines_BookUnitCost", $"{Num("BookUnitCost")} >= 0");
            t.HasCheckConstraint("CK_InventoryLines_Counted", $"\"CountedQuantity\" IS NULL OR {Num("CountedQuantity")} >= 0");
            t.HasCheckConstraint("CK_InventoryLines_Recount", $"\"RecountQuantity\" IS NULL OR {Num("RecountQuantity")} >= 0");
            t.HasCheckConstraint("CK_InventoryLines_Final", $"\"FinalQuantity\" IS NULL OR {Num("FinalQuantity")} >= 0");
        });
        builder.HasKey(e => e.Id);
        builder.Property(e => e.BookQuantity).Quantity();
        builder.Property(e => e.BookUnitCost).UnitCost();
        builder.Property(e => e.CountedQuantity).Quantity();
        builder.Property(e => e.RecountQuantity).Quantity();
        builder.Property(e => e.FinalQuantity).Quantity();
        builder.Property(e => e.Difference).Quantity();
        builder.Property(e => e.DifferenceValue).Amount();
        builder.HasOne<Product>().WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StorageLocation>().WithMany().HasForeignKey(e => e.LocationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Batch>().WithMany().HasForeignKey(e => e.BatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SerialNumber>().WithMany().HasForeignKey(e => e.SerialNumberId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(e => e.Counts).WithOne().HasForeignKey(c => c.InventoryLineId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(e => e.Counts).UsePropertyAccessMode(PropertyAccessMode.Field);

        // Уникалността (документ, артикул, място, партида, сериен номер) е израз IFNULL в миграцията.
        builder.HasIndex(e => e.InventoryDocumentId);
        builder.HasIndex(e => e.ProductId);
    }
}

internal sealed class InventoryCountConfiguration : IEntityTypeConfiguration<InventoryCount>
{
    public void Configure(EntityTypeBuilder<InventoryCount> builder)
    {
        builder.ToTable("InventoryCounts", t =>
        {
            t.HasCheckConstraint("CK_InventoryCounts_Quantity", $"{Num("Quantity")} >= 0");
            t.HasCheckConstraint("CK_InventoryCounts_Round", "\"CountRound\" >= 1");
        });
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Quantity).Quantity();
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.CountedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.InventoryLineId, e.CountRound }).IsUnique();
    }
}
