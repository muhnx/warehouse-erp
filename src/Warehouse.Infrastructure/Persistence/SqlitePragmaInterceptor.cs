using System;
using System.Data.Common;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Warehouse.Infrastructure.Options;

namespace Warehouse.Infrastructure.Persistence;

/// <summary>
/// Задава PRAGMA настройките на SQLite при всяко отваряне на връзка:
/// режим на журнала, време за изчакване при заключване и проверка на външните ключове.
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

        using DbCommand command = connection.CreateCommand();
        command.CommandText = _pragmaSql;
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        DbCommand command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            command.CommandText = _pragmaSql;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
