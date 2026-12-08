using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Warehouse.Domain.Security;
using static Warehouse.Infrastructure.Persistence.Configurations.ModelBuilderExtensions;
using WarehouseEntity = Warehouse.Domain.Warehousing.Warehouse;

namespace Warehouse.Infrastructure.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("Users", t =>
        {
            t.HasCheckConstraint(VersionCheck("Users"), VersionCheckSql);
            t.HasCheckConstraint("CK_Users_FailedLoginCount", "\"FailedLoginCount\" >= 0");
            t.HasCheckConstraint("CK_Users_PasswordIterations", "\"PasswordIterations\" >= 1");
        });
        builder.HasKey(e => e.Id);
        builder.ConfigureAuditable();
        builder.Property(e => e.UserName).HasMaxLength(User.MaxUserNameLength).IsRequired();
        builder.Property(e => e.NormalizedUserName).HasMaxLength(User.MaxUserNameLength).IsRequired();
        builder.Property(e => e.FullName).HasMaxLength(User.MaxFullNameLength).IsRequired();
        builder.Property(e => e.Email).HasMaxLength(200);
        builder.Property(e => e.PasswordHash).HasMaxLength(100).IsRequired();
        builder.Property(e => e.PasswordSalt).HasMaxLength(100).IsRequired();

        // Връзките принадлежат на потребителя; премахването от колекцията изтрива реда.
        // Самите потребители не се изтриват, а се деактивират.
        builder.HasMany(e => e.Roles).WithOne().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(e => e.Warehouses).WithOne().HasForeignKey(w => w.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(e => e.Roles).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Navigation(e => e.Warehouses).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(e => e.NormalizedUserName).IsUnique();
    }
}

internal sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable("Roles", t => t.HasCheckConstraint(VersionCheck("Roles"), VersionCheckSql));
        builder.HasKey(e => e.Id);
        builder.ConfigureAuditable();
        builder.Property(e => e.Name).HasMaxLength(Role.MaxNameLength).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(500);
        builder.HasMany(e => e.Permissions).WithOne().HasForeignKey(p => p.RoleId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(e => e.Permissions).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(e => e.Name).IsUnique();
    }
}

internal sealed class PermissionConfiguration : IEntityTypeConfiguration<Permission>
{
    public void Configure(EntityTypeBuilder<Permission> builder)
    {
        builder.ToTable("Permissions");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Code).HasMaxLength(101).IsRequired();
        builder.Property(e => e.Resource).HasMaxLength(50).IsRequired();
        builder.Property(e => e.Operation).HasMaxLength(50).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(200).IsRequired();
        builder.HasIndex(e => e.Code).IsUnique();
        builder.HasIndex(e => new { e.Resource, e.Operation }).IsUnique();
    }
}

internal sealed class UserRoleConfiguration : IEntityTypeConfiguration<UserRole>
{
    public void Configure(EntityTypeBuilder<UserRole> builder)
    {
        builder.ToTable("UserRoles");
        builder.HasKey(e => new { e.UserId, e.RoleId });
        builder.HasOne<Role>().WithMany().HasForeignKey(e => e.RoleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => e.RoleId);
    }
}

internal sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> builder)
    {
        builder.ToTable("RolePermissions");
        builder.HasKey(e => new { e.RoleId, e.PermissionId });
        builder.HasOne<Permission>().WithMany().HasForeignKey(e => e.PermissionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => e.PermissionId);
    }
}

internal sealed class UserWarehouseConfiguration : IEntityTypeConfiguration<UserWarehouse>
{
    public void Configure(EntityTypeBuilder<UserWarehouse> builder)
    {
        builder.ToTable("UserWarehouses");
        builder.HasKey(e => new { e.UserId, e.WarehouseId });
        builder.HasOne<WarehouseEntity>().WithMany().HasForeignKey(e => e.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => e.WarehouseId);
    }
}
