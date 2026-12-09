using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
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
using WarehouseEntity = Warehouse.Domain.Warehousing.Warehouse;

namespace Warehouse.Application.Abstractions;

/// <summary>
/// Unit of Work за една операция. Реализира се от WarehouseDbContext в Infrastructure.
/// Всеки екземпляр се създава чрез <see cref="IWarehouseDbContextFactory"/> и се освобождава след операцията.
/// </summary>
public interface IWarehouseDbContext : IAsyncDisposable
{
    DbSet<ApplicationSetting> ApplicationSettings { get; }

    DbSet<UnitOfMeasure> UnitsOfMeasure { get; }

    DbSet<TaxGroup> TaxGroups { get; }

    DbSet<ProductCategory> ProductCategories { get; }

    DbSet<Product> Products { get; }

    DbSet<ProductUnit> ProductUnits { get; }

    DbSet<ProductBarcode> ProductBarcodes { get; }

    DbSet<PriceHistory> PriceHistory { get; }

    DbSet<BusinessPartner> BusinessPartners { get; }

    DbSet<WarehouseEntity> Warehouses { get; }

    DbSet<StorageLocation> StorageLocations { get; }

    DbSet<Batch> Batches { get; }

    DbSet<SerialNumber> SerialNumbers { get; }

    DbSet<StockBalance> StockBalances { get; }

    DbSet<StockMovement> StockMovements { get; }

    DbSet<CostLayer> CostLayers { get; }

    DbSet<Reservation> Reservations { get; }

    DbSet<StockDocument> StockDocuments { get; }

    DbSet<StockDocumentLine> StockDocumentLines { get; }

    DbSet<DocumentNumberSequence> DocumentNumberSequences { get; }

    DbSet<InventoryDocument> InventoryDocuments { get; }

    DbSet<InventoryLine> InventoryLines { get; }

    DbSet<InventoryCount> InventoryCounts { get; }

    DbSet<User> Users { get; }

    DbSet<Role> Roles { get; }

    DbSet<Permission> Permissions { get; }

    DbSet<UserRole> UserRoles { get; }

    DbSet<RolePermission> RolePermissions { get; }

    DbSet<UserWarehouse> UserWarehouses { get; }

    DbSet<AuditLog> AuditLogs { get; }

    DbSet<BackupHistory> BackupHistory { get; }

    DbSet<UserPreference> UserPreferences { get; }

    DbSet<LabelTemplate> LabelTemplates { get; }

    /// <summary>Изглед vw_DocumentRegister (само за четене).</summary>
    IQueryable<DocumentRegisterRow> DocumentRegister { get; }

    /// <summary>Изглед vw_ProductCatalog (само за четене).</summary>
    IQueryable<ProductCatalogRow> ProductCatalog { get; }

    /// <summary>Изглед vw_StockBalanceDetails (само за четене).</summary>
    IQueryable<StockBalanceDetailsRow> StockBalanceDetails { get; }

    /// <summary>Достъп до транзакции за операции, които трябва да са атомарни (приключване на документ).</summary>
    DatabaseFacade Database { get; }

    EntityEntry<TEntity> Entry<TEntity>(TEntity entity)
        where TEntity : class;

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
