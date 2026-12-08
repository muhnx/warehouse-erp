using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Warehouse.Application.Abstractions;
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Security;
using Warehouse.Domain.Settings;
using Warehouse.Infrastructure.Options;
using WarehouseEntity = Warehouse.Domain.Warehousing.Warehouse;

namespace Warehouse.Infrastructure.Persistence;

/// <summary>
/// Начални данни. Добавя само липсващото и никога не променя стойности, които потребителите са редактирали.
/// Изключение: ролята Администратор винаги получава всички права, включително новодобавени във версията.
/// </summary>
internal sealed class DatabaseSeeder
{
    internal static readonly IReadOnlyList<(string Code, string Name, int DecimalPlaces)> Units = new[]
    {
        ("бр", "Брой", 0),
        ("кг", "Килограм", 3),
        ("г", "Грам", 0),
        ("т", "Тон", 3),
        ("л", "Литър", 3),
        ("мл", "Милилитър", 0),
        ("м", "Метър", 2),
        ("м2", "Квадратен метър", 2),
        ("м3", "Кубичен метър", 3),
        ("оп", "Опаковка", 0),
        ("каш", "Кашон", 0),
        ("пак", "Пакет", 0),
        ("пал", "Палет", 0),
    };

    internal static readonly IReadOnlyList<(string Code, string Name, decimal Rate)> TaxGroups = new[]
    {
        ("A", "ДДС 20%", 20m),
        ("B", "ДДС 9%", 9m),
        ("C", "ДДС 0%", 0m),
    };

    internal static readonly IReadOnlyList<string> SampleCategories = new[]
    {
        "Суровини и материали",
        "Стоки",
        "Готова продукция",
        "Резервни части",
        "Опаковки",
    };

    internal const string MainWarehouseName = "Основен склад";

    private readonly IPasswordHasher _passwordHasher;
    private readonly SecurityOptions _securityOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<DatabaseSeeder> _logger;

    public DatabaseSeeder(
        IPasswordHasher passwordHasher,
        IOptions<SecurityOptions> securityOptions,
        TimeProvider timeProvider,
        ILogger<DatabaseSeeder> logger)
    {
        ArgumentNullException.ThrowIfNull(securityOptions);
        _passwordHasher = passwordHasher;
        _securityOptions = securityOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <param name="isNewDatabase">Примерните категории се добавят само в нова база.</param>
    public async Task SeedAsync(WarehouseDbContext context, bool isNewDatabase, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await SeedSettingsAsync(context, cancellationToken).ConfigureAwait(false);
        await SeedPermissionsAsync(context, cancellationToken).ConfigureAwait(false);
        await SeedRolesAsync(context, cancellationToken).ConfigureAwait(false);
        await SeedAdministratorAsync(context, cancellationToken).ConfigureAwait(false);
        await SeedUnitsAsync(context, cancellationToken).ConfigureAwait(false);
        await SeedTaxGroupsAsync(context, cancellationToken).ConfigureAwait(false);
        await SeedMainWarehouseAsync(context, cancellationToken).ConfigureAwait(false);
        if (isNewDatabase)
        {
            await SeedSampleCategoriesAsync(context, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task SeedSettingsAsync(WarehouseDbContext context, CancellationToken cancellationToken)
    {
        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        HashSet<string> existing = (await context.ApplicationSettings.Select(s => s.Key).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToHashSet(StringComparer.Ordinal);

        List<ApplicationSetting> missing = DefaultSettings.Values
            .Where(s => !existing.Contains(s.Key))
            .Select(s => new ApplicationSetting(s.Key, s.Value, nowUtc))
            .ToList();
        await AddAndSaveAsync(context, missing, "настройки", cancellationToken).ConfigureAwait(false);
    }

    private async Task SeedPermissionsAsync(WarehouseDbContext context, CancellationToken cancellationToken)
    {
        HashSet<string> existing = (await context.Permissions.Select(p => p.Code).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToHashSet(StringComparer.Ordinal);

        List<Permission> missing = PermissionCatalog.All
            .Where(p => !existing.Contains(p.Code))
            .Select(p => new Permission(p.Resource, p.Operation, p.Description))
            .ToList();
        await AddAndSaveAsync(context, missing, "права", cancellationToken).ConfigureAwait(false);
    }

    private async Task SeedRolesAsync(WarehouseDbContext context, CancellationToken cancellationToken)
    {
        Dictionary<string, long> permissionIds = await context.Permissions
            .ToDictionaryAsync(p => p.Code, p => p.Id, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);
        List<Role> roles = await context.Roles.Include(r => r.Permissions).ToListAsync(cancellationToken).ConfigureAwait(false);

        foreach (SystemRoleDefinition definition in SystemRoles.All)
        {
            Role? role = roles.FirstOrDefault(r => r.Name == definition.Name);
            bool isNew = role is null;
            if (role is null)
            {
                role = new Role(definition.Name, definition.Description, definition.GrantsAllWarehouses, isSystem: true);
                context.Roles.Add(role);
            }

            if (isNew || definition.Name == SystemRoles.Administrator)
            {
                foreach (string code in definition.PermissionCodes)
                {
                    role.Grant(permissionIds[code]);
                }
            }
        }

        if (context.ChangeTracker.HasChanges())
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Системните роли са създадени или обновени");
        }
    }

    private async Task SeedAdministratorAsync(WarehouseDbContext context, CancellationToken cancellationToken)
    {
        if (await context.Users.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        string password = _securityOptions.InitialAdminPassword;
        if (string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException(
                "Липсва настройката Security:InitialAdminPassword в appsettings.json. Тя е нужна за създаване на началния администратор.");
        }

        long administratorRoleId = await context.Roles
            .Where(r => r.Name == SystemRoles.Administrator)
            .Select(r => r.Id)
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);

        var admin = new User(User.InitialAdministratorUserName, "Администратор", _passwordHasher.Hash(password), mustChangePassword: true);
        admin.AssignRole(administratorRoleId);
        context.Users.Add(admin);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Създаден е началният администратор {UserName} със задължителна смяна на паролата", admin.UserName);
    }

    private async Task SeedUnitsAsync(WarehouseDbContext context, CancellationToken cancellationToken)
    {
        HashSet<string> existing = (await context.UnitsOfMeasure.Select(u => u.Code).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToHashSet(StringComparer.Ordinal);
        List<UnitOfMeasure> missing = Units
            .Where(u => !existing.Contains(u.Code))
            .Select(u => new UnitOfMeasure(u.Code, u.Name, u.DecimalPlaces, isSystem: true))
            .ToList();
        await AddAndSaveAsync(context, missing, "мерни единици", cancellationToken).ConfigureAwait(false);
    }

    private async Task SeedTaxGroupsAsync(WarehouseDbContext context, CancellationToken cancellationToken)
    {
        HashSet<string> existing = (await context.TaxGroups.Select(t => t.Code).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToHashSet(StringComparer.Ordinal);
        List<TaxGroup> missing = TaxGroups
            .Where(t => !existing.Contains(t.Code))
            .Select(t => new TaxGroup(t.Code, t.Name, t.Rate))
            .ToList();
        await AddAndSaveAsync(context, missing, "данъчни групи", cancellationToken).ConfigureAwait(false);
    }

    private async Task SeedMainWarehouseAsync(WarehouseDbContext context, CancellationToken cancellationToken)
    {
        if (await context.Warehouses.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        context.Warehouses.Add(new WarehouseEntity(WarehouseEntity.MainWarehouseCode, MainWarehouseName));
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Създаден е складът „{Name}“", MainWarehouseName);
    }

    private async Task SeedSampleCategoriesAsync(WarehouseDbContext context, CancellationToken cancellationToken)
    {
        if (await context.ProductCategories.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        List<ProductCategory> categories = SampleCategories.Select(name => new ProductCategory(name, null)).ToList();
        await AddAndSaveAsync(context, categories, "примерни категории", cancellationToken).ConfigureAwait(false);
    }

    private async Task AddAndSaveAsync<T>(WarehouseDbContext context, List<T> items, string description, CancellationToken cancellationToken)
        where T : class
    {
        if (items.Count == 0)
        {
            return;
        }

        context.Set<T>().AddRange(items);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Добавени са {Count} {Description}", items.Count, description);
    }
}
