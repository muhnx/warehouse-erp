using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Domain.Settings;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Infrastructure;

public sealed class DatabaseInitializerTests
{
    [Fact]
    public async Task InitializeAsync_NoDatabase_CreatesDatabaseAndSeedsDefaultSettings()
    {
        // Arrange
        await using var host = new TestHost();
        IDatabaseInitializer initializer = host.Get<IDatabaseInitializer>();

        // Act
        DatabaseInitializationResult result = await initializer.InitializeAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(DatabaseInitializationStatus.Created, result.Status);
        Assert.True(File.Exists(host.DatabasePath));

        await using WarehouseDbContext context = await host.Get<IDbContextFactory<WarehouseDbContext>>()
            .CreateDbContextAsync(TestContext.Current.CancellationToken);
        List<string> keys = await context.ApplicationSettings.Select(s => s.Key).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(DefaultSettings.Values.Keys.OrderBy(k => k), keys.OrderBy(k => k));
    }

    [Fact]
    public async Task InitializeAsync_SecondRun_ReturnsUpToDateWithoutDuplicates()
    {
        // Arrange
        await using var host = new TestHost();
        IDatabaseInitializer initializer = host.Get<IDatabaseInitializer>();
        await initializer.InitializeAsync(TestContext.Current.CancellationToken);

        // Act
        DatabaseInitializationResult second = await initializer.InitializeAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(DatabaseInitializationStatus.UpToDate, second.Status);
        await using WarehouseDbContext context = await host.Get<IDbContextFactory<WarehouseDbContext>>()
            .CreateDbContextAsync(TestContext.Current.CancellationToken);
        Assert.Equal(DefaultSettings.Values.Count, await context.ApplicationSettings.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task InitializeAsync_ExistingCustomValue_IsNotOverwritten()
    {
        // Arrange
        await using var host = new TestHost();
        IDatabaseInitializer initializer = host.Get<IDatabaseInitializer>();
        await initializer.InitializeAsync(TestContext.Current.CancellationToken);
        await host.Get<Warehouse.Application.Settings.ISettingsService>()
            .SetAsync(SettingKeys.UiTheme, "Dark", TestContext.Current.CancellationToken);

        // Act
        await initializer.InitializeAsync(TestContext.Current.CancellationToken);

        // Assert
        string? theme = await host.Get<Warehouse.Application.Settings.ISettingsService>()
            .GetAsync(SettingKeys.UiTheme, TestContext.Current.CancellationToken);
        Assert.Equal("Dark", theme);
    }

    [Fact]
    public async Task ApplyPendingMigrationsAsync_CreatesVerifiedBackupBeforeMigrating()
    {
        // Arrange
        await using var host = new TestHost();
        IDatabaseInitializer initializer = host.Get<IDatabaseInitializer>();
        await initializer.InitializeAsync(TestContext.Current.CancellationToken);

        // Act
        string backupPath = await initializer.ApplyPendingMigrationsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(File.Exists(backupPath));
        Assert.StartsWith(host.BackupsFolder, backupPath, System.StringComparison.Ordinal);
        Assert.Empty(await SqliteMaintenance.CheckIntegrityAsync(backupPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OpenedConnection_HasForeignKeysAndWalEnabled()
    {
        // Arrange
        await using var host = new TestHost();
        await host.Get<IDatabaseInitializer>().InitializeAsync(TestContext.Current.CancellationToken);
        await using WarehouseDbContext context = await host.Get<IDbContextFactory<WarehouseDbContext>>()
            .CreateDbContextAsync(TestContext.Current.CancellationToken);

        // Act
        await context.Database.OpenConnectionAsync(TestContext.Current.CancellationToken);
        var connection = (SqliteConnection)context.Database.GetDbConnection();
        await using SqliteCommand foreignKeys = connection.CreateCommand();
        foreignKeys.CommandText = "PRAGMA foreign_keys;";
        long foreignKeysValue = (long)(await foreignKeys.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        await using SqliteCommand journal = connection.CreateCommand();
        journal.CommandText = "PRAGMA journal_mode;";
        string journalMode = (string)(await journal.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;

        // Assert
        Assert.Equal(1, foreignKeysValue);
        Assert.Equal("wal", journalMode, ignoreCase: true);
    }
}
