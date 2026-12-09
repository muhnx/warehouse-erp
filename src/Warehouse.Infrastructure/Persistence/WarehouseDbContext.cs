using System;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Application.ReadModels;
using Warehouse.Domain.Administration;
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Documents;
using Warehouse.Domain.Inventory;
using Warehouse.Domain.Partners;
using Warehouse.Domain.Security;
using Warehouse.Domain.Settings;
using Warehouse.Domain.Stock;
using Warehouse.Domain.Warehousing;
using Warehouse.Infrastructure.Persistence.Conventions;
using WarehouseEntity = Warehouse.Domain.Warehousing.Warehouse;

namespace Warehouse.Infrastructure.Persistence;

public sealed class WarehouseDbContext : DbContext, IWarehouseDbContext
{
    public WarehouseDbContext(DbContextOptions<WarehouseDbContext> options)
        : base(options)
    {
    }

    public DbSet<ApplicationSetting> ApplicationSettings => Set<ApplicationSetting>();

    public DbSet<UnitOfMeasure> UnitsOfMeasure => Set<UnitOfMeasure>();

    public DbSet<TaxGroup> TaxGroups => Set<TaxGroup>();

    public DbSet<ProductCategory> ProductCategories => Set<ProductCategory>();

    public DbSet<Product> Products => Set<Product>();

    public DbSet<ProductUnit> ProductUnits => Set<ProductUnit>();

    public DbSet<ProductBarcode> ProductBarcodes => Set<ProductBarcode>();

    public DbSet<PriceHistory> PriceHistory => Set<PriceHistory>();

    public DbSet<BusinessPartner> BusinessPartners => Set<BusinessPartner>();

    public DbSet<WarehouseEntity> Warehouses => Set<WarehouseEntity>();

    public DbSet<StorageLocation> StorageLocations => Set<StorageLocation>();

    public DbSet<Batch> Batches => Set<Batch>();

    public DbSet<SerialNumber> SerialNumbers => Set<SerialNumber>();

    public DbSet<StockBalance> StockBalances => Set<StockBalance>();

    public DbSet<StockMovement> StockMovements => Set<StockMovement>();

    public DbSet<CostLayer> CostLayers => Set<CostLayer>();

    public DbSet<Reservation> Reservations => Set<Reservation>();

    public DbSet<StockDocument> StockDocuments => Set<StockDocument>();

    public DbSet<StockDocumentLine> StockDocumentLines => Set<StockDocumentLine>();

    public DbSet<DocumentNumberSequence> DocumentNumberSequences => Set<DocumentNumberSequence>();

    public DbSet<InventoryDocument> InventoryDocuments => Set<InventoryDocument>();

    public DbSet<InventoryLine> InventoryLines => Set<InventoryLine>();

    public DbSet<InventoryCount> InventoryCounts => Set<InventoryCount>();

    public DbSet<User> Users => Set<User>();

    public DbSet<Role> Roles => Set<Role>();

    public DbSet<Permission> Permissions => Set<Permission>();

    public DbSet<UserRole> UserRoles => Set<UserRole>();

    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

    public DbSet<UserWarehouse> UserWarehouses => Set<UserWarehouse>();

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public DbSet<BackupHistory> BackupHistory => Set<BackupHistory>();

    public DbSet<UserPreference> UserPreferences => Set<UserPreference>();

    public DbSet<LabelTemplate> LabelTemplates => Set<LabelTemplate>();

    public IQueryable<DocumentRegisterRow> DocumentRegister => Set<DocumentRegisterRow>().AsNoTracking();

    public IQueryable<ProductCatalogRow> ProductCatalog => Set<ProductCatalogRow>().AsNoTracking();

    public IQueryable<StockBalanceDetailsRow> StockBalanceDetails => Set<StockBalanceDetailsRow>().AsNoTracking();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(WarehouseDbContext).Assembly);
        base.OnModelCreating(modelBuilder);
    }
}
