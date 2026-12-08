using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Documents;
using Warehouse.Domain.Partners;
using Warehouse.Domain.Stock;
using Warehouse.Domain.Warehousing;
using static Warehouse.Infrastructure.Persistence.Configurations.ModelBuilderExtensions;
using WarehouseEntity = Warehouse.Domain.Warehousing.Warehouse;

namespace Warehouse.Infrastructure.Persistence.Configurations;

internal sealed class BatchConfiguration : IEntityTypeConfiguration<Batch>
{
    public void Configure(EntityTypeBuilder<Batch> builder)
    {
        builder.ToTable("Batches", t =>
            t.HasCheckConstraint(
                "CK_Batches_Dates",
                "\"ExpiryDate\" IS NULL OR \"ProductionDate\" IS NULL OR \"ProductionDate\" <= \"ExpiryDate\""));
        builder.HasKey(e => e.Id);
        builder.Property(e => e.BatchNumber).HasMaxLength(Batch.MaxNumberLength).IsRequired();
        builder.HasOne<Product>().WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BusinessPartner>().WithMany().HasForeignKey(e => e.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.ProductId, e.BatchNumber }).IsUnique();
        builder.HasIndex(e => e.ExpiryDate);
    }
}

internal sealed class SerialNumberConfiguration : IEntityTypeConfiguration<SerialNumber>
{
    public void Configure(EntityTypeBuilder<SerialNumber> builder)
    {
        builder.ToTable("SerialNumbers", t => t.HasCheckConstraint(VersionCheck("SerialNumbers"), VersionCheckSql));
        builder.HasKey(e => e.Id);
        builder.ConfigureVersion();
        builder.Property(e => e.Serial).HasMaxLength(SerialNumber.MaxSerialLength).IsRequired();
        builder.HasOne<Product>().WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Batch>().WithMany().HasForeignKey(e => e.BatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WarehouseEntity>().WithMany().HasForeignKey(e => e.CurrentWarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StorageLocation>().WithMany().HasForeignKey(e => e.CurrentLocationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.ProductId, e.Serial }).IsUnique();
        builder.HasIndex(e => e.Serial);
    }
}

internal sealed class StockBalanceConfiguration : IEntityTypeConfiguration<StockBalance>
{
    public void Configure(EntityTypeBuilder<StockBalance> builder)
    {
        builder.ToTable("StockBalances", t =>
        {
            t.HasCheckConstraint(VersionCheck("StockBalances"), VersionCheckSql);
            t.HasCheckConstraint(
                "CK_StockBalances_Reserved",
                $"{Num("ReservedQuantity")} >= 0 AND ({Num("ReservedQuantity")} = 0 OR {Num("ReservedQuantity")} <= {Num("Quantity")})");
            t.HasCheckConstraint("CK_StockBalances_Serial", $"\"SerialNumberId\" IS NULL OR {Num("Quantity")} <= 1");
        });
        builder.HasKey(e => e.Id);
        builder.ConfigureVersion();
        builder.Property(e => e.Quantity).Quantity();
        builder.Property(e => e.ReservedQuantity).Quantity();
        builder.Property(e => e.TotalCost).Amount();
        builder.Ignore(e => e.Key);
        builder.Ignore(e => e.AvailableQuantity);
        builder.HasOne<WarehouseEntity>().WithMany().HasForeignKey(e => e.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StorageLocation>().WithMany().HasForeignKey(e => e.LocationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Batch>().WithMany().HasForeignKey(e => e.BatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SerialNumber>().WithMany().HasForeignKey(e => e.SerialNumberId).OnDelete(DeleteBehavior.Restrict);

        // Уникалният ключ на наличността включва колони с NULL и е създаден в миграцията с IFNULL.
        builder.HasIndex(e => new { e.ProductId, e.WarehouseId });
    }
}

internal sealed class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> builder)
    {
        builder.ToTable("StockMovements", t =>
        {
            t.HasCheckConstraint("CK_StockMovements_Quantity", $"{Num("Quantity")} > 0");
            t.HasCheckConstraint("CK_StockMovements_Direction", "\"Direction\" IN (1, -1)");
            t.HasCheckConstraint("CK_StockMovements_UnitCost", $"{Num("UnitCost")} >= 0");
            t.HasCheckConstraint("CK_StockMovements_Values", $"{Num("InValue")} >= 0 AND {Num("OutValue")} >= 0");
        });
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Quantity).Quantity();
        builder.Property(e => e.UnitCost).UnitCost();
        builder.Property(e => e.InValue).Amount();
        builder.Property(e => e.OutValue).Amount();
        builder.Property(e => e.BalanceQuantityAfter).Quantity();
        builder.Property(e => e.BalanceValueAfter).Amount();
        builder.Ignore(e => e.SignedQuantity);
        builder.HasOne<StockDocument>().WithMany().HasForeignKey(e => e.DocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockDocumentLine>().WithMany().HasForeignKey(e => e.DocumentLineId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WarehouseEntity>().WithMany().HasForeignKey(e => e.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StorageLocation>().WithMany().HasForeignKey(e => e.LocationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Batch>().WithMany().HasForeignKey(e => e.BatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SerialNumber>().WithMany().HasForeignKey(e => e.SerialNumberId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockMovement>().WithMany().HasForeignKey(e => e.ReversalOfMovementId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.ProductId, e.WarehouseId, e.DocumentDate });
        builder.HasIndex(e => e.DocumentId);
        builder.HasIndex(e => e.BatchId);
        builder.HasIndex(e => e.SerialNumberId);
    }
}

internal sealed class CostLayerConfiguration : IEntityTypeConfiguration<CostLayer>
{
    public void Configure(EntityTypeBuilder<CostLayer> builder)
    {
        builder.ToTable("CostLayers", t =>
        {
            t.HasCheckConstraint(VersionCheck("CostLayers"), VersionCheckSql);
            t.HasCheckConstraint("CK_CostLayers_Original", $"{Num("OriginalQuantity")} > 0");
            t.HasCheckConstraint(
                "CK_CostLayers_Remaining",
                $"{Num("RemainingQuantity")} >= 0 AND {Num("RemainingQuantity")} <= {Num("OriginalQuantity")}");
            t.HasCheckConstraint("CK_CostLayers_RemainingValue", $"{Num("RemainingValue")} >= 0");
        });
        builder.HasKey(e => e.Id);
        builder.ConfigureVersion();
        builder.Property(e => e.OriginalQuantity).Quantity();
        builder.Property(e => e.RemainingQuantity).Quantity();
        builder.Property(e => e.OriginalValue).Amount();
        builder.Property(e => e.RemainingValue).Amount();
        builder.Property(e => e.UnitCost).UnitCost();
        builder.Ignore(e => e.IsExhausted);
        builder.HasOne<Product>().WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WarehouseEntity>().WithMany().HasForeignKey(e => e.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockMovement>().WithMany().HasForeignKey(e => e.MovementId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.ProductId, e.WarehouseId, e.ReceivedAtUtc });
        builder.HasIndex(e => e.MovementId).IsUnique();
    }
}

internal sealed class ReservationConfiguration : IEntityTypeConfiguration<Reservation>
{
    public void Configure(EntityTypeBuilder<Reservation> builder)
    {
        builder.ToTable("Reservations", t =>
        {
            t.HasCheckConstraint(VersionCheck("Reservations"), VersionCheckSql);
            t.HasCheckConstraint("CK_Reservations_Quantity", $"{Num("Quantity")} > 0");
            t.HasCheckConstraint(
                "CK_Reservations_Fulfilled",
                $"{Num("FulfilledQuantity")} >= 0 AND {Num("FulfilledQuantity")} <= {Num("Quantity")}");
        });
        builder.HasKey(e => e.Id);
        builder.ConfigureAuditable();
        builder.Property(e => e.Quantity).Quantity();
        builder.Property(e => e.FulfilledQuantity).Quantity();
        builder.Ignore(e => e.OpenQuantity);
        builder.HasOne<WarehouseEntity>().WithMany().HasForeignKey(e => e.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Batch>().WithMany().HasForeignKey(e => e.BatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StorageLocation>().WithMany().HasForeignKey(e => e.LocationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SerialNumber>().WithMany().HasForeignKey(e => e.SerialNumberId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BusinessPartner>().WithMany().HasForeignKey(e => e.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockDocument>().WithMany().HasForeignKey(e => e.SourceDocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.ProductId, e.WarehouseId, e.Status });
        builder.HasIndex(e => e.ExpiresAtUtc);
    }
}
