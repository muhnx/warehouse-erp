using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Warehouse.Domain.Settings;

namespace Warehouse.Infrastructure.Persistence.Configurations;

internal sealed class ApplicationSettingConfiguration : IEntityTypeConfiguration<ApplicationSetting>
{
    public void Configure(EntityTypeBuilder<ApplicationSetting> builder)
    {
        builder.ToTable("ApplicationSettings", t =>
            t.HasCheckConstraint("CK_ApplicationSettings_Version", "\"Version\" >= 1"));

        builder.HasKey(s => s.Key);

        builder.Property(s => s.Key)
            .HasMaxLength(ApplicationSetting.MaxKeyLength)
            .IsRequired();

        builder.Property(s => s.Value)
            .HasMaxLength(ApplicationSetting.MaxValueLength)
            .IsRequired();

        builder.Property(s => s.ModifiedAtUtc).IsRequired();

        builder.Property(s => s.Version)
            .IsRequired()
            .IsConcurrencyToken();
    }
}
