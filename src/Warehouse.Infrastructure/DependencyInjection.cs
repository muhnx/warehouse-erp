using Warehouse.Application.Reports;
using Warehouse.Infrastructure.Export;
using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Warehouse.Application.Abstractions;
using Warehouse.Infrastructure.Options;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Infrastructure.Security;
using Warehouse.Infrastructure.Storage;

namespace Warehouse.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Регистрира EF Core със SQLite, пътищата на приложението и инфраструктурните услуги.</summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.SectionName));
        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.SectionName));
        services.Configure<SecurityOptions>(configuration.GetSection(SecurityOptions.SectionName));

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<AppPaths>();
        services.AddSingleton(sp => new SqlitePragmaInterceptor(sp.GetRequiredService<IOptions<DatabaseOptions>>().Value));
        services.AddSingleton(sp => new AuditingSaveChangesInterceptor(
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ICurrentUserContext>()));
        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddSingleton<DatabaseSeeder>();

        services.AddDbContextFactory<WarehouseDbContext>((sp, options) =>
        {
            AppPaths paths = sp.GetRequiredService<AppPaths>();
            options.UseSqlite(SqliteConnectionStrings.ForFile(paths.DatabasePath));
            options.AddInterceptors(
                sp.GetRequiredService<SqlitePragmaInterceptor>(),
                sp.GetRequiredService<AuditingSaveChangesInterceptor>());
        });

        services.AddSingleton<IWarehouseDbContextFactory, WarehouseDbContextFactory>();
        services.AddSingleton<IDatabaseInitializer, DatabaseInitializer>();
        services.AddSingleton<IReportExporter, ReportExporter>();
        services.AddSingleton<Warehouse.Application.Backups.IBackupService, Backups.BackupService>();
        services.AddSingleton<Warehouse.Application.Import.ITabularFileReader, Import.TabularFileReader>();

        return services;
    }
}
