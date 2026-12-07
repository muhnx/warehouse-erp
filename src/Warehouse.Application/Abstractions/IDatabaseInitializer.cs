using System.Threading;
using System.Threading.Tasks;

namespace Warehouse.Application.Abstractions;

/// <summary>Резултат от проверката на базата данни при стартиране.</summary>
public enum DatabaseInitializationStatus
{
    /// <summary>Базата не е съществувала и е създадена с всички миграции и начални данни.</summary>
    Created,

    /// <summary>Базата е актуална.</summary>
    UpToDate,

    /// <summary>Има неприложени миграции; те не се прилагат автоматично.</summary>
    PendingMigrations,
}

public sealed record DatabaseInitializationResult(DatabaseInitializationStatus Status, string DatabasePath, int PendingMigrationCount);

public interface IDatabaseInitializer
{
    /// <summary>
    /// Създава нова база при първо стартиране. За съществуваща база само проверява за неприложени миграции.
    /// </summary>
    Task<DatabaseInitializationResult> InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Контролирана процедура: защитен архив, прилагане на миграциите, проверка на целостта.
    /// Връща пътя до създадения архив.
    /// </summary>
    Task<string> ApplyPendingMigrationsAsync(CancellationToken cancellationToken = default);
}
