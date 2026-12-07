using System;
using System.IO;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Warehouse.Infrastructure.Persistence;

/// <summary>
/// Използва се само от инструмента dotnet ef при създаване на миграции.
/// Пътят може да се подаде като аргумент: dotnet ef migrations add Име -- "C:\temp\design.db".
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<WarehouseDbContext>
{
    public WarehouseDbContext CreateDbContext(string[] args)
    {
        string databasePath = args is { Length: > 0 } && !string.IsNullOrWhiteSpace(args[0])
            ? args[0]
            : Path.Combine(Path.GetTempPath(), "warehouse-design-time.db");

        DbContextOptions<WarehouseDbContext> options = new DbContextOptionsBuilder<WarehouseDbContext>()
            .UseSqlite(SqliteConnectionStrings.ForFile(databasePath))
            .Options;

        return new WarehouseDbContext(options);
    }
}
