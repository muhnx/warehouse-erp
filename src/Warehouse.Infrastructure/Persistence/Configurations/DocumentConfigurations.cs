using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Documents;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Partners;
using Warehouse.Domain.Security;
using Warehouse.Domain.Stock;
using Warehouse.Domain.Warehousing;
using static Warehouse.Infrastructure.Persistence.Configurations.ModelBuilderExtensions;
using WarehouseEntity = Warehouse.Domain.Warehousing.Warehouse;

namespace Warehouse.Infrastructure.Persistence.Configurations;

internal sealed class StockDocumentConfiguration : IEntityTypeConfiguration<StockDocument>
{
    public void Configure(EntityTypeBuilder<StockDocument> builder)
    {
        int draft = (int)DocumentStatus.Draft;
        int cancelled = (int)DocumentStatus.Cancelled;
        int posted = (int)DocumentStatus.Posted;
        int transfer = (int)DocumentType.Transfer;

        builder.ToTable("StockDocuments", t =>
        {
            t.HasCheckConstraint(VersionCheck("StockDocuments"), VersionCheckSql);
            t.HasCheckConstraint(
                "CK_StockDocuments_TransferWarehouses",
                $"\"Type\" <> {transfer} OR (\"SourceWarehouseId\" IS NOT NULL AND \"TargetWarehouseId\" IS NOT NULL AND \"SourceWarehouseId\" <> \"TargetWarehouseId\")");
            t.HasCheckConstraint("CK_StockDocuments_PostedAt", $"\"Status\" <> {posted} OR \"PostedAtUtc\" IS NOT NULL");
            t.HasCheckConstraint("CK_StockDocuments_Number", $"\"Status\" IN ({draft}, {cancelled}) OR \"Number\" IS NOT NULL");
            t.HasCheckConstraint("CK_StockDocuments_CancelReason", $"\"Status\" <> {cancelled} OR \"CancelReason\" IS NOT NULL");
        });
        builder.HasKey(e => e.Id);
        builder.ConfigureAuditable();
        builder.Property(e => e.Number).HasMaxLength(StockDocument.MaxNumberLength);
        builder.Property(e => e.ExternalNumber).HasMaxLength(50);
        builder.Property(e => e.Notes).HasMaxLength(2000);
        builder.Property(e => e.CancelReason).HasMaxLength(500);
        builder.Ignore(e => e.Rule);
        builder.Ignore(e => e.IsEditable);
        builder.Ignore(e => e.TotalNetAmount);

        builder.HasOne<WarehouseEntity>().WithMany().HasForeignKey(e => e.SourceWarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WarehouseEntity>().WithMany().HasForeignKey(e => e.TargetWarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BusinessPartner>().WithMany().HasForeignKey(e => e.PartnerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockDocument>().WithMany().HasForeignKey(e => e.ReferenceDocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockDocument>().WithMany().HasForeignKey(e => e.ReversedByDocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.AuthorUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.ResponsibleUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.ConfirmedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.PostedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.CancelledByUserId).OnDelete(DeleteBehavior.Restrict);

        // Редовете се трият каскадно само заедно с черновата. Тригер в миграцията забранява
        // изтриване на документ, който не е чернова, а движенията пазят редовете с Restrict.
        builder.HasMany(e => e.Lines).WithOne().HasForeignKey(l => l.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(e => e.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(e => e.Number).IsUnique().HasFilter("\"Number\" IS NOT NULL");
        builder.HasIndex(e => new { e.Type, e.DocumentDate });
        builder.HasIndex(e => e.Status);
        builder.HasIndex(e => e.PartnerId);
        builder.HasIndex(e => e.DocumentDate);
    }
}

internal sealed class StockDocumentLineConfiguration : IEntityTypeConfiguration<StockDocumentLine>
{
    public void Configure(EntityTypeBuilder<StockDocumentLine> builder)
    {
        builder.ToTable("StockDocumentLines", t =>
        {
            t.HasCheckConstraint("CK_StockDocumentLines_Quantity", $"{Num("Quantity")} > 0");
            t.HasCheckConstraint("CK_StockDocumentLines_BaseQuantity", $"{Num("BaseQuantity")} > 0");
            t.HasCheckConstraint("CK_StockDocumentLines_Factor", $"{Num("Factor")} > 0");
            t.HasCheckConstraint("CK_StockDocumentLines_UnitPrice", $"{Num("UnitPrice")} >= 0");
            t.HasCheckConstraint("CK_StockDocumentLines_Discount", $"{Num("DiscountPercent")} BETWEEN 0 AND 100");
            t.HasCheckConstraint("CK_StockDocumentLines_TaxRate", $"{Num("TaxRatePercent")} BETWEEN 0 AND 100");
            t.HasCheckConstraint("CK_StockDocumentLines_LineNo", "\"LineNo\" >= 1");
            t.HasCheckConstraint("CK_StockDocumentLines_Direction", "\"Direction\" IS NULL OR \"Direction\" IN (1, -1)");
        });
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Quantity).Quantity();
        builder.Property(e => e.Factor).UnitCost();
        builder.Property(e => e.BaseQuantity).Quantity();
        builder.Property(e => e.UnitPrice).Price();
        builder.Property(e => e.DiscountPercent).HasPrecision(5, 2);
        builder.Property(e => e.TaxRatePercent).HasPrecision(5, 2);
        builder.Property(e => e.LineNetAmount).Amount();
        builder.Property(e => e.BatchNumber).HasMaxLength(Batch.MaxNumberLength);
        builder.Property(e => e.Serial).HasMaxLength(SerialNumber.MaxSerialLength);
        builder.Property(e => e.Note).HasMaxLength(500);
        builder.HasOne<Product>().WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(e => e.UnitId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductUnit>().WithMany().HasForeignKey(e => e.ProductUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Batch>().WithMany().HasForeignKey(e => e.BatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SerialNumber>().WithMany().HasForeignKey(e => e.SerialNumberId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StorageLocation>().WithMany().HasForeignKey(e => e.SourceLocationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StorageLocation>().WithMany().HasForeignKey(e => e.TargetLocationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.DocumentId, e.LineNo }).IsUnique();
        builder.HasIndex(e => e.ProductId);
    }
}

internal sealed class DocumentNumberSequenceConfiguration : IEntityTypeConfiguration<DocumentNumberSequence>
{
    public void Configure(EntityTypeBuilder<DocumentNumberSequence> builder)
    {
        builder.ToTable("DocumentNumberSequences", t =>
        {
            t.HasCheckConstraint(VersionCheck("DocumentNumberSequences"), VersionCheckSql);
            t.HasCheckConstraint("CK_DocumentNumberSequences_LastNumber", "\"LastNumber\" >= 0");
            t.HasCheckConstraint("CK_DocumentNumberSequences_Year", "\"Year\" BETWEEN 2000 AND 9999");
        });
        builder.HasKey(e => new { e.DocumentType, e.Year });
        builder.ConfigureVersion();
        builder.Property(e => e.Prefix).HasMaxLength(10).IsRequired();
    }
}
