using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Warehouse.Application;
using Warehouse.Application.Abstractions;
using Warehouse.Infrastructure;
using Warehouse.Infrastructure.Persistence;

namespace Warehouse.Tests.TestSupport;

/// <summary>
/// Изолирана среда за интеграционни тестове: временна папка, файлова SQLite база
/// и същата DI конфигурация като в приложението.
/// </summary>
public sealed class TestHost : IAsyncDisposable
{
    private readonly ServiceProvider _provider;
    private readonly TestUserContext _user = new(1, "tester");

    public TestHost()
    {
        RootFolder = Path.Combine(Path.GetTempPath(), "warehouse-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(RootFolder);
        DatabasePath = Path.Combine(RootFolder, "Data", "warehouse.db");
        BackupsFolder = Path.Combine(RootFolder, "Backups");

        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Path"] = DatabasePath,
                ["Database:JournalMode"] = "Wal",
                ["Storage:BackupsFolder"] = BackupsFolder,
                ["Storage:ImagesFolder"] = Path.Combine(RootFolder, "Images"),
                ["Storage:LogsFolder"] = Path.Combine(RootFolder, "Logs"),
                ["Security:InitialAdminPassword"] = InitialAdminPassword,
            })
            .Build();

        Clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(Clock);
        services.AddSingleton<ICurrentUserContext>(_user);
        services.AddApplication();
        services.AddInfrastructure(configuration);
        _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    public const string InitialAdminPassword = "Test-Admin-2026!";

    public string RootFolder { get; }

    public string DatabasePath { get; }

    public string BackupsFolder { get; }

    public FakeTimeProvider Clock { get; }

    public IServiceProvider Services => _provider;

    /// <summary>Създава базата с миграциите и началните данни и връща нов контекст.</summary>
    public async Task<WarehouseDbContext> CreateInitializedContextAsync(CancellationToken cancellationToken)
    {
        await Get<IDatabaseInitializer>().InitializeAsync(cancellationToken);
        return await Get<IDbContextFactory<WarehouseDbContext>>().CreateDbContextAsync(cancellationToken);
    }

    /// <summary>Сменя текущия потребител (по подразбиране администраторът с идентификатор 1).</summary>
    public void SignInAs(long userId, string userName) => _user.Set(userId, userName);

    public T Get<T>()
        where T : notnull => _provider.GetRequiredService<T>();

    public async ValueTask DisposeAsync()
    {
        await _provider.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(RootFolder, recursive: true);
        }
        catch (IOException)
        {
            // Временната папка ще бъде изчистена от операционната система.
        }
    }

    private sealed class TestUserContext : ICurrentUserContext
    {
        public TestUserContext(long userId, string userName)
        {
            UserId = userId;
            UserName = userName;
        }

        public long? UserId { get; private set; }

        public string? UserName { get; private set; }

        public void Set(long userId, string userName)
        {
            UserId = userId;
            UserName = userName;
        }

        public string MachineName => "TEST-PC";

        public Guid? SessionId { get; } = Guid.NewGuid();
    }
}
