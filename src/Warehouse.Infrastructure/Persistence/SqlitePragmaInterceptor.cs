using System;
using System.Data.Common;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Warehouse.Infrastructure.Options;

namespace Warehouse.Infrastructure.Persistence;

/// <summary>
/// Задава PRAGMA настройките на SQLite при всяко отваряне на връзка:
/// режим на журнала, време за изчакване при заключване и проверка на външните ключове.
/// Подменя и вградените функции lower/upper, които в SQLite работят само с латиница, с версии за целия Unicode,
/// за да е търсенето на кирилица независимо от главни и малки букви.
/// </summary>
public sealed class SqlitePragmaInterceptor : DbConnectionInterceptor
{
    private readonly string _pragmaSql;

    public SqlitePragmaInterceptor(DatabaseOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        string journalMode = options.JournalMode == SqliteJournalMode.Wal ? "WAL" : "DELETE";
        string busyTimeout = options.BusyTimeoutMilliseconds.ToString(CultureInfo.InvariantCulture);
        _pragmaSql = $"PRAGMA journal_mode={journalMode}; PRAGMA busy_timeout={busyTimeout}; PRAGMA foreign_keys=ON; PRAGMA synchronous=NORMAL;";
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        ArgumentNullException.ThrowIfNull(connection);
        RegisterUnicodeFunctions(connection);

        using DbCommand command = connection.CreateCommand();
        command.CommandText = _pragmaSql;
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        RegisterUnicodeFunctions(connection);

        DbCommand command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            command.CommandText = _pragmaSql;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>lower/upper по правилата на инвариантната култура: „Мляко“ → „мляко“. Резултатът е детерминиран.</summary>
    internal static void RegisterUnicodeFunctions(DbConnection connection)
    {
        if (connection is SqliteConnection sqlite)
        {
            sqlite.CreateFunction("lower", (string? value) => value?.ToLowerInvariant(), isDeterministic: true);
            sqlite.CreateFunction("upper", (string? value) => value?.ToUpperInvariant(), isDeterministic: true);
        }
    }
}
