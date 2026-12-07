namespace Warehouse.Infrastructure.Options;

/// <summary>Режим на журнала на SQLite.</summary>
public enum SqliteJournalMode
{
    /// <summary>Write-Ahead Logging: читателите не блокират записа. Само за локален диск.</summary>
    Wal,

    /// <summary>Класически rollback журнал. Използва се, ако базата е в мрежова папка.</summary>
    Delete,
}

/// <summary>Секция "Database" от appsettings.json.</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>Път до файла на базата. Поддържа променливи на средата, напр. %ProgramData%.</summary>
    public string Path { get; set; } = @"%ProgramData%\WarehouseErp\Data\warehouse.db";

    public SqliteJournalMode JournalMode { get; set; } = SqliteJournalMode.Wal;

    /// <summary>Колко милисекунди SQLite чака освобождаване на заключването, преди да върне грешка.</summary>
    public int BusyTimeoutMilliseconds { get; set; } = 5000;
}
