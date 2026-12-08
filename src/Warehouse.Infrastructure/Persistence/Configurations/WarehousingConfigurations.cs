using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Warehouse.Domain.Warehousing;
using static Warehouse.Infrastructure.Persistence.Configurations.ModelBuilderExtensions;
using WarehouseEntity = Warehouse.Domain.Warehousing.Warehouse;

namespace Warehouse.Infrastructure.Persistence.Configurations;

internal sealed class WarehouseConfiguration : IEntityTypeConfiguration<WarehouseEntity>
{
    public void Configure(EntityTypeBuilder<WarehouseEntity> builder)
    {
        builder.ToTable("Warehouses", t => t.HasCheckConstraint(VersionCheck("Warehouses"), VersionCheckSql));
        builder.HasKey(e => e.Id);
        builder.ConfigureAuditable();
        builder.Property(e => e.Code).HasMaxLength(WarehouseEntity.MaxCodeLength).IsRequired();
        builder.Property(e => e.NormalizedCode).HasMaxLength(WarehouseEntity.MaxCodeLength).IsRequired();
        builder.Property(e => e.Name).HasMaxLength(100).IsRequired();
        builder.Property(e => e.Address).HasMaxLength(300);
        builder.Property(e => e.ResponsiblePerson).HasMaxLength(100);
        builder.HasIndex(e => e.NormalizedCode).IsUnique();
    }
}

internal sealed class StorageLocationConfiguration : IEntityTypeConfiguration<StorageLocation>
{
    public void Configure(EntityTypeBuilder<StorageLocation> builder)
    {
        builder.ToTable("StorageLocations", t =>
        {
            t.HasCheckConstraint(VersionCheck("StorageLocations"), VersionCheckSql);
            t.HasCheckConstraint("CK_StorageLocations_Level", "\"Level\" BETWEEN 1 AND 5");
            t.HasCheckConstraint("CK_StorageLocations_Root", "(\"Level\" = 1) = (\"ParentId\" IS NULL)");
        });
        builder.HasKey(e => e.Id);
        builder.ConfigureAuditable();
        builder.Property(e => e.Code).HasMaxLength(StorageLocation.MaxCodeLength).IsRequired();
        builder.Property(e => e.FullCode).HasMaxLength(StorageLocation.MaxFullCodeLength).IsRequired();
        builder.Property(e => e.Name).HasMaxLength(100);
        builder.HasOne<WarehouseEntity>().WithMany().HasForeignKey(e => e.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StorageLocation>().WithMany().HasForeignKey(e => e.ParentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.WarehouseId, e.FullCode }).IsUnique();
        builder.HasIndex(e => e.ParentId);
    }
}
