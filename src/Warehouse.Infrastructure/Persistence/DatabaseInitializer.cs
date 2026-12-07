using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Warehouse.Application.Abstractions;
using Warehouse.Domain.Settings;
using Warehouse.Infrastructure.Storage;

namespace Warehouse.Infrastructure.Persistence;

/// <summary>
/// Създава базата при първо стартиране. При съществуваща база миграции не се прилагат автоматично,
/// а само чрез <see cref="ApplyPendingMigrationsAsync"/>, който първо прави защитен архив.
/// </summary>
internal sealed class DatabaseInitializer : IDatabaseInitializer
{
    private readonly IDbContextFactory<WarehouseDbContext> _contextFactory;
    private readonly AppPaths _paths;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<DatabaseInitializer> _logger;

    public DatabaseInitializer(
        IDbContextFactory<WarehouseDbContext> contextFactory,
        AppPaths paths,
        TimeProvider timeProvider,
        ILogger<DatabaseInitializer> logger)
    {
        _contextFactory = contextFactory;
        _paths = paths;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<DatabaseInitializationResult> InitializeAsync(CancellationToken cancellationToken = default)
    {
        _paths.EnsureDirectories();
        bool databaseExists = File.Exists(_paths.DatabasePath) && new FileInfo(_paths.DatabasePath).Length > 0;

        await using WarehouseDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        if (!databaseExists)
        {
            _logger.LogInformation("Създаване на нова база данни в {DatabasePath}", _paths.DatabasePath);
            await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            await SeedAsync(context, cancellationToken).ConfigureAwait(false);
            return new DatabaseInitializationResult(DatabaseInitializationStatus.Created, _paths.DatabasePath, 0);
        }

        List<string> pending = (await context.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).ToList();
        if (pending.Count > 0)
        {
            _logger.LogWarning(
                "Базата {DatabasePath} има {PendingCount} неприложени миграции: {Migrations}",
                _paths.DatabasePath,
                pending.Count,
                string.Join(", ", pending));
            return new DatabaseInitializationResult(DatabaseInitializationStatus.PendingMigrations, _paths.DatabasePath, pending.Count);
        }

        await SeedAsync(context, cancellationToken).ConfigureAwait(false);
        return new DatabaseInitializationResult(DatabaseInitializationStatus.UpToDate, _paths.DatabasePath, 0);
    }

    public async Task<string> ApplyPendingMigrationsAsync(CancellationToken cancellationToken = default)
    {
        _paths.EnsureDirectories();
        string timestamp = _timeProvider.GetLocalNow().ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        string backupPath = Path.Combine(_paths.BackupsFolder, $"warehouse_{timestamp}_pre-migration.db");

        _logger.LogInformation("Защитен архив преди миграция: {BackupPath}", backupPath);
        await SqliteMaintenance.CreateBackupAsync(_paths.DatabasePath, backupPath, cancellationToken).ConfigureAwait(false);

        await using (WarehouseDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
        {
            await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            await SeedAsync(context, cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<string> problems = await SqliteMaintenance.CheckIntegrityAsync(_paths.DatabasePath, cancellationToken).ConfigureAwait(false);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                $"След миграцията базата не премина проверката за цялост. Възстановете архива {backupPath}. Подробности: {string.Join("; ", problems)}");
        }

        _logger.LogInformation("Миграциите са приложени успешно");
        return backupPath;
    }

    /// <summary>Добавя само липсващите начални данни; съществуващите стойности не се променят.</summary>
    private async Task SeedAsync(WarehouseDbContext context, CancellationToken cancellationToken)
    {
        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        HashSet<string> existingKeys = (await context.ApplicationSettings
                .Select(s => s.Key)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .ToHashSet(StringComparer.Ordinal);

        int added = 0;
        foreach (KeyValuePair<string, string> setting in DefaultSettings.Values)
        {
            if (!existingKeys.Contains(setting.Key))
            {
                context.ApplicationSettings.Add(new ApplicationSetting(setting.Key, setting.Value, nowUtc));
                added++;
            }
        }

        if (added > 0)
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Добавени са {Count} стандартни настройки", added);
        }
    }
}
