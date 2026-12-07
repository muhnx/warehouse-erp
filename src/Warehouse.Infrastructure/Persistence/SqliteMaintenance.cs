using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace Warehouse.Infrastructure.Persistence;

/// <summary>Безопасно копиране и проверка на целостта на SQLite база.</summary>
public static class SqliteMaintenance
{
    /// <summary>
    /// Създава копие чрез SQLite Online Backup API. API-то копира последователна моментна снимка
    /// и никога не включва незавършена транзакция, за разлика от копирането на файла.
    /// </summary>
    public static async Task CreateBackupAsync(string sourceDatabasePath, string targetPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDatabasePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);

        if (!File.Exists(sourceDatabasePath))
        {
            throw new FileNotFoundException("Файлът на базата данни не е намерен.", sourceDatabasePath);
        }

        string? targetFolder = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(targetFolder))
        {
            Directory.CreateDirectory(targetFolder);
        }

        var source = new SqliteConnection(SqliteConnectionStrings.ForFile(sourceDatabasePath));
        var target = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = targetPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());

        await using (source.ConfigureAwait(false))
        await using (target.ConfigureAwait(false))
        {
            await source.OpenAsync(cancellationToken).ConfigureAwait(false);
            await target.OpenAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            source.BackupDatabase(target);
        }

        IReadOnlyList<string> problems = await CheckIntegrityAsync(targetPath, cancellationToken).ConfigureAwait(false);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException($"Архивът {targetPath} не премина проверката за цялост: {string.Join("; ", problems)}");
        }
    }

    /// <summary>Изпълнява PRAGMA integrity_check. Празен списък означава, че базата е наред.</summary>
    public static async Task<IReadOnlyList<string>> CheckIntegrityAsync(string databasePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());

        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            SqliteCommand command = connection.CreateCommand();
            await using (command.ConfigureAwait(false))
            {
                command.CommandText = "PRAGMA integrity_check;";
                var problems = new List<string>();
                SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        string line = reader.GetString(0);
                        if (!string.Equals(line, "ok", StringComparison.OrdinalIgnoreCase))
                        {
                            problems.Add(line);
                        }
                    }
                }

                return problems;
            }
        }
    }
}
