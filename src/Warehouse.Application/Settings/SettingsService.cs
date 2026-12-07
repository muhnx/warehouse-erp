using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Common;
using Warehouse.Domain.Common;
using Warehouse.Domain.Settings;

namespace Warehouse.Application.Settings;

public sealed class SettingsService : ISettingsService
{
    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly ICurrentUserContext _currentUser;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SettingsService> _logger;

    public SettingsService(
        IWarehouseDbContextFactory contextFactory,
        ICurrentUserContext currentUser,
        TimeProvider timeProvider,
        ILogger<SettingsService> logger)
    {
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        string? stored = await context.ApplicationSettings
            .AsNoTracking()
            .Where(s => s.Key == key)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (stored is not null)
        {
            return stored;
        }

        return DefaultSettings.Values.TryGetValue(key, out string? defaultValue) ? defaultValue : null;
    }

    public async Task SetAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);

        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        ApplicationSetting? setting = await context.ApplicationSettings
            .FirstOrDefaultAsync(s => s.Key == key, cancellationToken)
            .ConfigureAwait(false);

        if (setting is null)
        {
            context.ApplicationSettings.Add(new ApplicationSetting(key, value, nowUtc));
        }
        else
        {
            if (key == SettingKeys.ValuationMethod
                && !string.Equals(setting.Value, value, StringComparison.Ordinal)
                && await context.StockMovements.AnyAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new DomainException("Методът за остойностяване не може да се променя, след като има складови движения.");
            }

            if (!setting.ChangeValue(value, nowUtc, _currentUser.UserId))
            {
                return;
            }
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException(ConcurrencyConflictException.DefaultMessage, ex);
        }

        string actor = _currentUser.UserName ?? "(система)";
        _logger.LogInformation("Настройката {SettingKey} е променена от {UserName}", key, actor);
    }
}
