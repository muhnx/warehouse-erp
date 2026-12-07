using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Settings;
using Warehouse.Domain.Settings;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Application;

public sealed class SettingsServiceTests
{
    [Fact]
    public async Task GetAsync_MissingKnownSetting_ReturnsDefaultValue()
    {
        // Arrange
        await using var host = new TestHost();
        await host.Get<IDatabaseInitializer>().InitializeAsync(TestContext.Current.CancellationToken);
        await using (WarehouseDbContext context = await host.Get<IDbContextFactory<WarehouseDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken))
        {
            await context.ApplicationSettings.Where(s => s.Key == SettingKeys.BaseCurrency)
                .ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        }

        ISettingsService settings = host.Get<ISettingsService>();

        // Act
        string? currency = await settings.GetAsync(SettingKeys.BaseCurrency, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(DefaultSettings.Values[SettingKeys.BaseCurrency], currency);
    }

    [Fact]
    public async Task GetAsync_UnknownKey_ReturnsNull()
    {
        // Arrange
        await using var host = new TestHost();
        await host.Get<IDatabaseInitializer>().InitializeAsync(TestContext.Current.CancellationToken);
        ISettingsService settings = host.Get<ISettingsService>();

        // Act
        string? value = await settings.GetAsync("Unknown.Key", TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(value);
    }

    [Fact]
    public async Task SetAsync_ExistingSetting_PersistsValueAndIncrementsVersion()
    {
        // Arrange
        await using var host = new TestHost();
        await host.Get<IDatabaseInitializer>().InitializeAsync(TestContext.Current.CancellationToken);
        ISettingsService settings = host.Get<ISettingsService>();

        // Act
        await settings.SetAsync(SettingKeys.UiTheme, "Dark", TestContext.Current.CancellationToken);

        // Assert
        await using WarehouseDbContext context = await host.Get<IDbContextFactory<WarehouseDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);
        ApplicationSetting stored = await context.ApplicationSettings.SingleAsync(s => s.Key == SettingKeys.UiTheme, TestContext.Current.CancellationToken);
        Assert.Equal("Dark", stored.Value);
        Assert.Equal(2, stored.Version);
        Assert.Equal(1, stored.ModifiedByUserId);
    }

    [Fact]
    public async Task SetAsync_NewKey_CreatesSetting()
    {
        // Arrange
        await using var host = new TestHost();
        await host.Get<IDatabaseInitializer>().InitializeAsync(TestContext.Current.CancellationToken);
        ISettingsService settings = host.Get<ISettingsService>();

        // Act
        await settings.SetAsync("Custom.Key", "42", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("42", await settings.GetAsync("Custom.Key", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SaveChanges_ConcurrentEditOfSameSetting_ThrowsConcurrencyException()
    {
        // Arrange
        await using var host = new TestHost();
        await host.Get<IDatabaseInitializer>().InitializeAsync(TestContext.Current.CancellationToken);
        var factory = host.Get<IDbContextFactory<WarehouseDbContext>>();
        await using WarehouseDbContext first = await factory.CreateDbContextAsync(TestContext.Current.CancellationToken);
        await using WarehouseDbContext second = await factory.CreateDbContextAsync(TestContext.Current.CancellationToken);
        ApplicationSetting firstCopy = await first.ApplicationSettings.SingleAsync(s => s.Key == SettingKeys.UiTheme, TestContext.Current.CancellationToken);
        ApplicationSetting secondCopy = await second.ApplicationSettings.SingleAsync(s => s.Key == SettingKeys.UiTheme, TestContext.Current.CancellationToken);
        firstCopy.ChangeValue("Dark", host.Clock.GetUtcNow().UtcDateTime, 1);
        secondCopy.ChangeValue("Light-Custom", host.Clock.GetUtcNow().UtcDateTime, 2);
        await first.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act
        Task act() => second.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Assert
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(act);
    }
}
