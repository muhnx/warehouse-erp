using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Domain.Administration;
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Documents;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Security;
using Warehouse.Domain.Stock;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Tests.TestSupport;
using Xunit;
using WarehouseEntity = Warehouse.Domain.Warehousing.Warehouse;

namespace Warehouse.Tests.Infrastructure;

public sealed class DatabaseSchemaTests
{
    /// <summary>Мерните единици, изброени в т. 4 от заданието.</summary>
    private static readonly string[] RequiredUnits =
    {
        "Брой", "Килограм", "Грам", "Литър", "Метър", "Квадратен метър", "Кубичен метър", "Кашон", "Пакет", "Палет",
    };

    [Fact]
    public async Task Initialize_NewDatabase_SeedsReferenceData()
    {
        // Arrange
        await using var host = new TestHost();

        // Act
        await using WarehouseDbContext context = await host.CreateInitializedContextAsync(TestContext.Current.CancellationToken);

        // Assert
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal(PermissionCatalog.All.Count, await context.Permissions.CountAsync(ct));
        Assert.Equal(
            SystemRoles.All.Select(r => r.Name).OrderBy(n => n),
            (await context.Roles.Where(r => r.IsSystem).Select(r => r.Name).ToListAsync(ct)).OrderBy(n => n));
        Assert.Equal(13, await context.UnitsOfMeasure.CountAsync(ct));
        string[] units = (await context.UnitsOfMeasure.Select(u => u.Name).ToListAsync(ct)).ToArray();
        foreach (string required in RequiredUnits)
        {
            Assert.Contains(required, units);
        }

        Assert.Equal(3, await context.TaxGroups.CountAsync(ct));
        Assert.True(await context.ProductCategories.AnyAsync(ct));

        WarehouseEntity main = await context.Warehouses.SingleAsync(ct);
        Assert.Equal("MAIN", main.Code);
        Assert.Equal("Основен склад", main.Name);
    }

    [Fact]
    public async Task Initialize_NewDatabase_CreatesAdministratorWithHashedTemporaryPassword()
    {
        // Arrange
        await using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;

        // Act
        await using WarehouseDbContext context = await host.CreateInitializedContextAsync(ct);
        User admin = await context.Users.Include(u => u.Roles).SingleAsync(ct);
        Role administrator = await context.Roles.Include(r => r.Permissions).SingleAsync(r => r.Name == SystemRoles.Administrator, ct);

        // Assert
        Assert.Equal("admin", admin.UserName);
        Assert.True(admin.MustChangePassword);
        Assert.NotEqual(TestHost.InitialAdminPassword, admin.PasswordHash);
        Assert.Equal(24, admin.PasswordSalt.Length); // 16 байта в Base64
        Assert.Equal(600_000, admin.PasswordIterations);
        Assert.Equal(
            PasswordVerificationResult.Success,
            host.Get<IPasswordHasher>().Verify(TestHost.InitialAdminPassword, admin.PasswordHash, admin.PasswordSalt, admin.PasswordIterations));
        Assert.Equal(
            PasswordVerificationResult.Failed,
            host.Get<IPasswordHasher>().Verify("грешна-парола", admin.PasswordHash, admin.PasswordSalt, admin.PasswordIterations));
        Assert.Equal(administrator.Id, admin.Roles.Single().RoleId);
        Assert.Equal(PermissionCatalog.All.Count, administrator.Permissions.Count);
    }

    [Fact]
    public async Task Initialize_SecondRun_DoesNotDuplicateSeedData()
    {
        // Arrange
        await using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        await host.Get<IDatabaseInitializer>().InitializeAsync(ct);

        // Act
        await host.Get<IDatabaseInitializer>().InitializeAsync(ct);

        // Assert
        await using WarehouseDbContext context = await host.Get<IDbContextFactory<WarehouseDbContext>>().CreateDbContextAsync(ct);
        Assert.Equal(1, await context.Users.CountAsync(ct));
        Assert.Equal(1, await context.Warehouses.CountAsync(ct));
        Assert.Equal(SystemRoles.All.Count, await context.Roles.CountAsync(ct));
        Assert.Equal(PermissionCatalog.All.Count, await context.Permissions.CountAsync(ct));
    }

    [Fact]
    public async Task SaveChanges_NewAndModifiedEntity_FillsAuditFieldsAndIncrementsVersion()
    {
        // Arrange
        await using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        await using WarehouseDbContext context = await host.CreateInitializedContextAsync(ct);
        long unitId = await context.UnitsOfMeasure.Where(u => u.Code == "бр").Select(u => u.Id).SingleAsync(ct);
        var product = new Product("P-001", "Болт", unitId, null);
        context.Products.Add(product);
        await context.SaveChangesAsync(ct);

        // Act
        host.Clock.Advance(TimeSpan.FromMinutes(5));
        product.UpdateDetails("Болт М8", null, null, null, null, null, null, null);
        await context.SaveChangesAsync(ct);

        // Assert
        await using WarehouseDbContext reader = await host.Get<IDbContextFactory<WarehouseDbContext>>().CreateDbContextAsync(ct);
        Product stored = await reader.Products.SingleAsync(p => p.Id == product.Id, ct);
        Assert.Equal(2, stored.Version);
        Assert.Equal(1, stored.CreatedByUserId);
        Assert.Equal(new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc), stored.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, stored.CreatedAtUtc.Kind);
        Assert.Equal(new DateTime(2026, 12, 7, 10, 5, 0, DateTimeKind.Utc), stored.ModifiedAtUtc);
    }

    [Fact]
    public async Task SaveChanges_ParallelEditOfSameRow_ThrowsConcurrencyException()
    {
        // Arrange
        await using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        await using WarehouseDbContext seed = await host.CreateInitializedContextAsync(ct);
        IDbContextFactory<WarehouseDbContext> factory = host.Get<IDbContextFactory<WarehouseDbContext>>();
        await using WarehouseDbContext first = await factory.CreateDbContextAsync(ct);
        await using WarehouseDbContext second = await factory.CreateDbContextAsync(ct);
        WarehouseEntity a = await first.Warehouses.SingleAsync(ct);
        WarehouseEntity b = await second.Warehouses.SingleAsync(ct);
        a.Update("Склад А", null, null);
        await first.SaveChangesAsync(ct);

        // Act
        b.Update("Склад Б", null, null);
        Task act() => second.SaveChangesAsync(ct);

        // Assert
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(act);
    }

    [Fact]
    public async Task StockBalances_DuplicateKeyWithNullLocation_IsRejected()
    {
        // Arrange
        await using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        await using WarehouseDbContext context = await host.CreateInitializedContextAsync(ct);
        (long warehouseId, long productId) = await AddProductAsync(context, ct);
        var key = new StockKey(warehouseId, null, productId, null, null, StockStatus.Available);
        context.StockBalances.Add(new StockBalance(key));
        await context.SaveChangesAsync(ct);

        // Act
        context.StockBalances.Add(new StockBalance(key));
        Task act() => context.SaveChangesAsync(ct);

        // Assert
        DbUpdateException ex = await Assert.ThrowsAsync<DbUpdateException>(act);
        Assert.Contains("UNIQUE", ex.InnerException!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckConstraint_NegativePriceInDatabase_IsRejected()
    {
        // Arrange
        await using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        await using WarehouseDbContext context = await host.CreateInitializedContextAsync(ct);
        (_, long productId) = await AddProductAsync(context, ct);

        // Act
        Task act() => context.Database.ExecuteSqlAsync($"UPDATE Products SET SalePrice = '-5.00' WHERE Id = {productId}", ct);

        // Assert
        SqliteException ex = await Assert.ThrowsAsync<SqliteException>(act);
        Assert.Contains("CK_Products_SalePrice", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckConstraint_DecimalComparedNumerically_AllowsTenAboveNine()
    {
        // Arrange
        await using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        await using WarehouseDbContext context = await host.CreateInitializedContextAsync(ct);
        (_, long productId) = await AddProductAsync(context, ct);
        Product product = await context.Products.SingleAsync(p => p.Id == productId, ct);

        // Act
        product.SetStockLimits(9m, 10m, 0m);
        await context.SaveChangesAsync(ct);

        // Assert
        Assert.Equal(10m, (await context.Products.AsNoTracking().SingleAsync(p => p.Id == productId, ct)).MaxQuantity);
    }

    [Fact]
    public async Task AuditLogs_UpdateOrDelete_IsBlockedByTrigger()
    {
        // Arrange
        await using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        await using WarehouseDbContext context = await host.CreateInitializedContextAsync(ct);
        context.AuditLogs.Add(AuditLog.Create(
            new AuditEntryData
            {
                OccurredAtUtc = host.Clock.GetUtcNow().UtcDateTime,
                UserName = "admin",
                MachineName = "PC",
                Action = "Test",
                EntityType = "Product",
            },
            previousHash: null));
        await context.SaveChangesAsync(ct);

        // Act
        Task update() => context.Database.ExecuteSqlRawAsync("UPDATE AuditLogs SET Action = 'X'", ct);
        Task delete() => context.Database.ExecuteSqlRawAsync("DELETE FROM AuditLogs", ct);

        // Assert
        await Assert.ThrowsAsync<SqliteException>(update);
        await Assert.ThrowsAsync<SqliteException>(delete);
    }

    [Fact]
    public async Task StockDocuments_DeletePostedDocument_IsBlockedByTrigger()
    {
        // Arrange
        await using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        await using WarehouseDbContext context = await host.CreateInitializedContextAsync(ct);
        (long warehouseId, long productId) = await AddProductAsync(context, ct);
        long partnerId = await AddSupplierAsync(context, ct);
        long userId = await context.Users.Select(u => u.Id).SingleAsync(ct);
        long unitId = await context.UnitsOfMeasure.Where(u => u.Code == "бр").Select(u => u.Id).SingleAsync(ct);
        Product product = await context.Products.SingleAsync(p => p.Id == productId, ct);
        DateTime now = host.Clock.GetUtcNow().UtcDateTime;

        var document = new StockDocument(DocumentType.SupplierDelivery, new DateOnly(2026, 12, 7), null, warehouseId, partnerId, userId);
        document.AddLine(product, 0, new StockDocumentLineData { ProductId = productId, Quantity = 5m, UnitId = unitId, UnitPrice = 1.5m });
        var sequence = new DocumentNumberSequence(DocumentType.SupplierDelivery, 2026);
        document.Confirm(sequence.Next, now, userId);
        document.MarkPosted(now, userId);
        context.DocumentNumberSequences.Add(sequence);
        context.StockDocuments.Add(document);
        await context.SaveChangesAsync(ct);

        // Act
        context.StockDocuments.Remove(document);
        Task act() => context.SaveChangesAsync(ct);

        // Assert
        DbUpdateException ex = await Assert.ThrowsAsync<DbUpdateException>(act);
        Assert.Contains("Чернова", ex.InnerException!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Migrations_AllApplied_NoPendingModelChanges()
    {
        // Arrange
        await using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        await using WarehouseDbContext context = await host.CreateInitializedContextAsync(ct);

        // Act
        IEnumerable<string> pending = await context.Database.GetPendingMigrationsAsync(ct);
        bool hasModelChanges = context.Database.HasPendingModelChanges();

        // Assert
        Assert.Empty(pending);
        Assert.False(hasModelChanges);
    }

    private static async Task<(long WarehouseId, long ProductId)> AddProductAsync(WarehouseDbContext context, System.Threading.CancellationToken ct)
    {
        long unitId = await context.UnitsOfMeasure.Where(u => u.Code == "бр").Select(u => u.Id).SingleAsync(ct);
        long warehouseId = await context.Warehouses.Select(w => w.Id).SingleAsync(ct);
        var product = new Product("P-100", "Тестов артикул", unitId, null);
        context.Products.Add(product);
        await context.SaveChangesAsync(ct);
        return (warehouseId, product.Id);
    }

    private static async Task<long> AddSupplierAsync(WarehouseDbContext context, System.Threading.CancellationToken ct)
    {
        var partner = new Warehouse.Domain.Partners.BusinessPartner("D-1", PartnerType.LegalEntity, "Доставчик ООД", isSupplier: true, isCustomer: false);
        context.BusinessPartners.Add(partner);
        await context.SaveChangesAsync(ct);
        return partner.Id;
    }
}
