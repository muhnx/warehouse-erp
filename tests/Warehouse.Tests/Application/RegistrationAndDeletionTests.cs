using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Audit;
using Warehouse.Application.Authentication;
using Warehouse.Application.Catalog;
using Warehouse.Application.Partners;
using Warehouse.Application.Settings;
using Warehouse.Application.Warehousing;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Security;
using Warehouse.Domain.Settings;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Application;

/// <summary>Саморегистрация от екрана за вход и изтриване на записи, които нямат складова история.</summary>
public sealed class RegistrationAndDeletionTests
{
    private const string Password = "Nov-Profil-2026";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Register_NewUser_CreatesActiveViewerWhoCanSignInWithoutPasswordChange()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IRegistrationService registration = scenario.Host.Get<IRegistrationService>();

        // Act
        bool enabled = await registration.IsEnabledAsync(Ct);
        long userId = await registration.RegisterAsync(new RegistrationModel(" ivan.petrov ", "Иван Петров", "ivan@example.com", Password), Ct);
        SignInResult signIn = await scenario.Host.Get<IAuthenticationService>().SignInAsync("ivan.petrov", Password, Ct);

        // Assert
        Assert.True(enabled);
        Assert.Equal(SignInStatus.Success, signIn.Status);
        Assert.Equal(userId, signIn.UserId);
        Assert.False(signIn.MustChangePassword);
        await using WarehouseDbContext context = await scenario.Host.Get<IDbContextFactory<WarehouseDbContext>>().CreateDbContextAsync(Ct);
        var user = await context.Users.Include(u => u.Roles).SingleAsync(u => u.Id == userId, Ct);
        string role = await context.Roles.Where(r => r.Id == user.Roles.Single().RoleId).Select(r => r.Name).SingleAsync(Ct);
        Assert.Equal(SystemRoles.Viewer, role);
        Assert.True(user.IsActive);
        Assert.Empty(await context.UserWarehouses.Where(w => w.UserId == userId).ToListAsync(Ct));
        Assert.NotEqual(Password, user.PasswordHash);
        Assert.True(await context.AuditLogs.AnyAsync(a => a.Action == AuditActions.Register && a.EntityId == userId.ToString(CultureInfo.InvariantCulture), Ct));
    }

    [Theory]
    [InlineData("admin", "Име", null, Password, "заето")]
    [InlineData("new.user", "Име", "без-маймунка", Password, "невалидна")]
    [InlineData("new.user", "Име", null, "kratka", "поне 8 знака")]
    [InlineData("new.user", " ", null, Password, "задължително")]
    public async Task Register_InvalidData_IsRejectedWithBulgarianMessage(string userName, string fullName, string? email, string password, string expected)
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);

        // Act
        DomainException error = await Assert.ThrowsAsync<DomainException>(() =>
            scenario.Host.Get<IRegistrationService>().RegisterAsync(new RegistrationModel(userName, fullName, email, password), Ct));

        // Assert
        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Register_WhenDisabledInSettings_IsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        await scenario.Host.Get<ISettingsService>().SetAsync(SettingKeys.SelfRegistrationEnabled, "false", Ct);
        IRegistrationService registration = scenario.Host.Get<IRegistrationService>();

        // Act
        bool enabled = await registration.IsEnabledAsync(Ct);
        DomainException error = await Assert.ThrowsAsync<DomainException>(() =>
            registration.RegisterAsync(new RegistrationModel("new.user", "Нов", null, Password), Ct));

        // Assert
        Assert.False(enabled);
        Assert.Contains("изключена", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeleteProduct_Unused_RemovesProductWithBarcodesAndPriceHistory()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.Products.AddBarcodeAsync(productId, "3800000000017", null, isPrimary: true, Ct);
        long version = (await scenario.Products.GetAsync(productId, Ct)).Version;
        await scenario.Products.ChangePricesAsync(productId, version, 11m, 16m, "Нова ценова листа", Ct);
        version = (await scenario.Products.GetAsync(productId, Ct)).Version;

        // Act
        await scenario.Products.DeleteAsync(productId, version, Ct);

        // Assert
        await using WarehouseDbContext context = await scenario.Host.Get<IDbContextFactory<WarehouseDbContext>>().CreateDbContextAsync(Ct);
        Assert.False(await context.Products.AnyAsync(p => p.Id == productId, Ct));
        Assert.False(await context.ProductBarcodes.AnyAsync(b => b.ProductId == productId, Ct));
        Assert.False(await context.PriceHistory.AnyAsync(p => p.ProductId == productId, Ct));
        Assert.True(await context.AuditLogs.AnyAsync(a => a.Action == AuditActions.Delete && a.EntityId == productId.ToString(CultureInfo.InvariantCulture), Ct));
    }

    [Fact]
    public async Task DeleteProduct_WithStockHistory_IsRejectedAndHistoryIsKept()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 5m, 10m, Ct);
        await scenario.IssueAsync(productId, 5m, Ct);
        long version = (await scenario.Products.GetAsync(productId, Ct)).Version;

        // Act
        DomainException error = await Assert.ThrowsAsync<DomainException>(() => scenario.Products.DeleteAsync(productId, version, Ct));

        // Assert
        Assert.Contains("деактивирате", error.Message, StringComparison.Ordinal);
        await using WarehouseDbContext context = await scenario.Host.Get<IDbContextFactory<WarehouseDbContext>>().CreateDbContextAsync(Ct);
        Assert.True(await context.Products.AnyAsync(p => p.Id == productId, Ct));
        Assert.Equal(2, await context.StockMovements.CountAsync(m => m.ProductId == productId, Ct));
    }

    [Fact]
    public async Task DeletePartner_UnusedIsRemoved_UsedIsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IPartnerService partners = scenario.Host.Get<IPartnerService>();
        long unusedId = await partners.CreateAsync(new PartnerEditModel { Code = "X001", Type = PartnerType.Individual, Name = "Временен клиент", IsCustomer = true }, Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 1m, 10m, Ct);

        // Act
        await partners.DeleteAsync(unusedId, (await partners.GetAsync(unusedId, Ct)).Version, Ct);
        long supplierVersion = (await partners.GetAsync(scenario.SupplierId, Ct)).Version;
        DomainException error = await Assert.ThrowsAsync<DomainException>(() => partners.DeleteAsync(scenario.SupplierId, supplierVersion, Ct));

        // Assert
        Assert.Contains("деактивирате", error.Message, StringComparison.Ordinal);
        await using WarehouseDbContext context = await scenario.Host.Get<IDbContextFactory<WarehouseDbContext>>().CreateDbContextAsync(Ct);
        Assert.False(await context.BusinessPartners.AnyAsync(p => p.Id == unusedId, Ct));
        Assert.True(await context.BusinessPartners.AnyAsync(p => p.Id == scenario.SupplierId, Ct));
    }

    [Fact]
    public async Task DeleteWarehouse_UnusedWithLocationsIsRemoved_MainAndUsedAreRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long emptyId = await scenario.CreateWarehouseAsync("EMPTY", Ct);
        long zoneId = await scenario.Warehouses.CreateLocationAsync(emptyId, null, "A", "Зона А", Ct);
        await scenario.Warehouses.CreateLocationAsync(emptyId, zoneId, "01", null, Ct);
        long usedId = await scenario.CreateWarehouseAsync("USED", Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 2m, 10m, Ct, warehouseId: usedId);

        // Act
        await scenario.Warehouses.DeleteWarehouseAsync(emptyId, await VersionAsync(scenario, emptyId), Ct);
        DomainException main = await Assert.ThrowsAsync<DomainException>(() =>
            scenario.Warehouses.DeleteWarehouseAsync(scenario.MainWarehouseId, 1, Ct));
        long usedVersion = await VersionAsync(scenario, usedId);
        DomainException used = await Assert.ThrowsAsync<DomainException>(() => scenario.Warehouses.DeleteWarehouseAsync(usedId, usedVersion, Ct));

        // Assert
        Assert.Contains("Основният склад", main.Message, StringComparison.Ordinal);
        Assert.Contains("деактивирате", used.Message, StringComparison.Ordinal);
        await using WarehouseDbContext context = await scenario.Host.Get<IDbContextFactory<WarehouseDbContext>>().CreateDbContextAsync(Ct);
        Assert.False(await context.Warehouses.AnyAsync(w => w.Id == emptyId, Ct));
        Assert.False(await context.StorageLocations.AnyAsync(l => l.WarehouseId == emptyId, Ct));
        Assert.True(await context.Warehouses.AnyAsync(w => w.Id == usedId, Ct));
    }

    [Fact]
    public async Task DeleteLocation_ParentWithChildIsRejected_LeafWithoutHistoryIsRemoved()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long zoneId = await scenario.Warehouses.CreateLocationAsync(scenario.MainWarehouseId, null, "Z", "Зона", Ct);
        long shelfId = await scenario.Warehouses.CreateLocationAsync(scenario.MainWarehouseId, zoneId, "01", null, Ct);
        var locations = await scenario.Warehouses.GetLocationsAsync(scenario.MainWarehouseId, includeInactive: true, Ct);

        // Act
        DomainException parent = await Assert.ThrowsAsync<DomainException>(() =>
            scenario.Warehouses.DeleteLocationAsync(zoneId, locations.Single(l => l.Id == zoneId).Version, Ct));
        await scenario.Warehouses.DeleteLocationAsync(shelfId, locations.Single(l => l.Id == shelfId).Version, Ct);

        // Assert
        Assert.Contains("подчинени", parent.Message, StringComparison.Ordinal);
        var after = await scenario.Warehouses.GetLocationsAsync(scenario.MainWarehouseId, includeInactive: true, Ct);
        Assert.Contains(after, l => l.Id == zoneId);
        Assert.DoesNotContain(after, l => l.Id == shelfId);
    }

    private static async Task<long> VersionAsync(StockScenario scenario, long warehouseId) =>
        (await scenario.Warehouses.GetWarehousesAsync(includeInactive: true, Ct)).Single(w => w.Id == warehouseId).Version;
}
