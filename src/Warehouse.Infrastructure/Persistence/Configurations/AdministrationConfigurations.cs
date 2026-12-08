using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Warehouse.Domain.Administration;
using Warehouse.Domain.Security;
using static Warehouse.Infrastructure.Persistence.Configurations.ModelBuilderExtensions;

namespace Warehouse.Infrastructure.Persistence.Configurations;

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        // Без външен ключ към Users: журналът пази името и остава непроменим.
        // Тригери в миграцията забраняват UPDATE и DELETE.
        builder.ToTable("AuditLogs");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.UserName).HasMaxLength(100).IsRequired();
        builder.Property(e => e.MachineName).HasMaxLength(100).IsRequired();
        builder.Property(e => e.Action).HasMaxLength(100).IsRequired();
        builder.Property(e => e.EntityType).HasMaxLength(100).IsRequired();
        builder.Property(e => e.EntityId).HasMaxLength(100);
        builder.Property(e => e.Reason).HasMaxLength(1000);
        builder.Property(e => e.PreviousHash).HasMaxLength(64);
        builder.Property(e => e.Hash).HasMaxLength(64).IsRequired();
        builder.HasIndex(e => e.OccurredAtUtc);
        builder.HasIndex(e => new { e.EntityType, e.EntityId });
        builder.HasIndex(e => e.UserId);
        builder.HasIndex(e => e.Hash).IsUnique();
    }
}

internal sealed class BackupHistoryConfiguration : IEntityTypeConfiguration<BackupHistory>
{
    public void Configure(EntityTypeBuilder<BackupHistory> builder)
    {
        builder.ToTable("BackupHistory", t => t.HasCheckConstraint("CK_BackupHistory_FileSize", "\"FileSizeBytes\" > 0"));
        builder.HasKey(e => e.Id);
        builder.Property(e => e.FilePath).HasMaxLength(1000).IsRequired();
        builder.Property(e => e.Sha256).HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => e.CreatedAtUtc);
    }
}

internal sealed class UserPreferenceConfiguration : IEntityTypeConfiguration<UserPreference>
{
    public void Configure(EntityTypeBuilder<UserPreference> builder)
    {
        builder.ToTable("UserPreferences");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.ViewKey).HasMaxLength(100).IsRequired();
        builder.Property(e => e.FiltersJson).HasMaxLength(8000);
        builder.Property(e => e.ColumnsJson).HasMaxLength(8000);
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.UserId, e.ViewKey }).IsUnique();
    }
}

internal sealed class LabelTemplateConfiguration : IEntityTypeConfiguration<LabelTemplate>
{
    public void Configure(EntityTypeBuilder<LabelTemplate> builder)
    {
        builder.ToTable("LabelTemplates", t =>
        {
            t.HasCheckConstraint(VersionCheck("LabelTemplates"), VersionCheckSql);
            t.HasCheckConstraint("CK_LabelTemplates_Size", $"{Num("WidthMm")} > 0 AND {Num("HeightMm")} > 0");
        });
        builder.HasKey(e => e.Id);
        builder.ConfigureAuditable();
        builder.Property(e => e.Name).HasMaxLength(100).IsRequired();
        builder.Property(e => e.WidthMm).HasPrecision(7, 2);
        builder.Property(e => e.HeightMm).HasPrecision(7, 2);
        builder.Property(e => e.LayoutJson).HasMaxLength(8000).IsRequired();
        builder.HasIndex(e => e.Name).IsUnique();
        builder.HasIndex(e => e.IsDefault).IsUnique().HasFilter("\"IsDefault\" = 1").HasDatabaseName("UX_LabelTemplates_Default");
    }
}
