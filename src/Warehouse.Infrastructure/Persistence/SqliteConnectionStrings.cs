using Microsoft.Data.Sqlite;

namespace Warehouse.Infrastructure.Persistence;

internal static class SqliteConnectionStrings
{
    public static string ForFile(string databasePath)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = true,
            DefaultTimeout = 30,
        };

        return builder.ToString();
    }
}
