using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Audit;
using Warehouse.Application.Common;
using Warehouse.Application.Security;
using Warehouse.Domain.Common;
using Warehouse.Domain.Settings;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Application.Settings;

/// <summary>
/// Системни настройки. Промяната изисква право „Промяна на системните настройки“ (освен темата на интерфейса),
/// стойностите на известните ключове се проверяват, а всяка промяна се записва в журнала.
/// </summary>
public sealed class SettingsService : ISettingsService
{
    private const string EntityType = "Настройка";

    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly ICurrentUserContext _currentUser;
    private readonly IPermissionService _permissions;
    private readonly IAuditWriter _audit;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SettingsService> _logger;

    public SettingsService(
        IWarehouseDbContextFactory contextFactory,
        ICurrentUserContext currentUser,
        IPermissionService permissions,
        IAuditWriter audit,
        TimeProvider timeProvider,
        ILogger<SettingsService> logger)
    {
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _permissions = permissions;
        _audit = audit;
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

        // Темата е лично предпочитание и всеки влязъл потребител може да я смени.
        if (key != SettingKeys.UiTheme)
        {
            await _permissions.EnsureAsync(Code(Resources.Settings, Operations.Manage), cancellationToken).ConfigureAwait(false);
        }

        value = Normalize(key, value);
        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        ApplicationSetting? setting = await context.ApplicationSettings
            .FirstOrDefaultAsync(s => s.Key == key, cancellationToken)
            .ConfigureAwait(false);

        string? oldValue = setting?.Value ?? DefaultSettings.Values.GetValueOrDefault(key);
        if (setting is null)
        {
            if (string.Equals(oldValue, value, StringComparison.Ordinal))
            {
                return;
            }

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

        if (key != SettingKeys.UiTheme)
        {
            await _audit.AddAsync(context, AuditActions.SettingChange, EntityType, key,
                new { Value = oldValue }, new { Value = value }, cancellationToken: cancellationToken).ConfigureAwait(false);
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

    /// <summary>Проверява и нормализира стойностите на известните настройки.</summary>
    internal static string Normalize(string key, string value)
    {
        string trimmed = value.Trim();
        return key switch
        {
            SettingKeys.LoginMaxFailedAttempts => Integer(trimmed, 1, 20, "Броят неуспешни опити преди заключване"),
            SettingKeys.LoginLockoutMinutes => Integer(trimmed, 1, 1440, "Времето на заключване в минути"),
            SettingKeys.BackupKeepCount => Integer(trimmed, 1, 500, "Броят пазени архиви"),
            SettingKeys.ReservationValidityDays => Integer(trimmed, 0, 365, "Валидността на резервациите в дни"),
            SettingKeys.BackupIntervalHours => Integer(trimmed, 0, 168, "Интервалът на автоматичното архивиране в часове"),
            SettingKeys.BackupOnExit or SettingKeys.AllowNegativeStock or SettingKeys.SelfRegistrationEnabled or SettingKeys.AutoBarcode
                => Boolean(trimmed),
            SettingKeys.BackupFolder => Folder(trimmed),
            SettingKeys.ProductCodePrefix or SettingKeys.WarehouseCodePrefix or SettingKeys.PartnerCodePrefix => CodePrefix(trimmed),
            _ => value,
        };
    }

    private static string Integer(string value, int min, int max, string name)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) || number < min || number > max)
        {
            throw new DomainException($"{name} трябва да е цяло число от {min} до {max}.");
        }

        return number.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Префикс на автоматичните кодове: до 10 знака – букви, цифри, „-“, „_“, „.“ или „/“. Може да е празен.</summary>
    private static string CodePrefix(string value)
    {
        const int maxLength = 10;
        if (value.Length > maxLength)
        {
            throw new DomainException($"Префиксът на кодовете е до {maxLength} знака.");
        }

        if (value.Any(c => !char.IsLetterOrDigit(c) && c is not ('-' or '_' or '.' or '/')))
        {
            throw new DomainException("Префиксът на кодовете може да съдържа само букви, цифри и знаците - _ . /");
        }

        return value.ToUpperInvariant();
    }

    private static string Boolean(string value)
    {
        if (!bool.TryParse(value, out bool flag))
        {
            throw new DomainException("Стойността трябва да е „true“ или „false“.");
        }

        return flag ? "true" : "false";
    }

    private static string Folder(string value)
    {
        if (value.Length == 0)
        {
            return value;
        }

        if (!Path.IsPathFullyQualified(value) || value.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            throw new DomainException("Папката за архивите трябва да е пълен път, например D:\\Архиви\\Склад.");
        }

        string[] protectedFolders =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        };
        string full = Path.GetFullPath(value);
        if (protectedFolders.Any(f => f.Length > 0 && full.StartsWith(f, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DomainException("Архивите не могат да се пазят в Program Files, защото там обикновено няма права за запис.");
        }

        return full;
    }
}
