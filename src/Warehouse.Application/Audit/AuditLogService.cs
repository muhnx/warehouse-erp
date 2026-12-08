using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Common;
using Warehouse.Application.Security;
using Warehouse.Domain.Administration;
using static Warehouse.Domain.Security.PermissionCatalog;

// Изразите с ToLower() в LINQ заявките не се изпълняват в .NET, а се превеждат до SQL функцията lower(),
// която инфраструктурата подменя с версия по инвариантната култура. Затова CA1304/CA1311/CA1862 не са приложими
// (Contains с StringComparison не се превежда до SQL).
#pragma warning disable CA1304, CA1311, CA1862

namespace Warehouse.Application.Audit;

/// <summary>Филтри на журнала. Датите са местни (включително).</summary>
public sealed record AuditSearch
{
    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    public long? UserId { get; init; }

    public string? Action { get; init; }

    public string? EntityType { get; init; }

    /// <summary>Търсене по част от идентификатора, причината, компютъра или старите и новите стойности.</summary>
    public string? Text { get; init; }
}

/// <summary>Запис от журнала.</summary>
public sealed record AuditLogItemDto(
    long Id,
    DateTime OccurredAtUtc,
    string UserName,
    string MachineName,
    Guid? SessionId,
    string Action,
    string EntityType,
    string? EntityId,
    string? OldValues,
    string? NewValues,
    string? Reason)
{
    /// <summary>Кратко описание на промените за таблицата.</summary>
    public string Summary => string.Join(" → ", new[] { OldValues, NewValues }.Where(v => !string.IsNullOrEmpty(v)));
}

/// <summary>Стойности за падащите менюта на филтрите.</summary>
public sealed record AuditFilterOptions(IReadOnlyList<string> Actions, IReadOnlyList<string> EntityTypes, IReadOnlyList<(long Id, string UserName)> Users);

/// <summary>Резултат от проверката на веригата от хешове.</summary>
public sealed record AuditVerificationResult(int CheckedCount, long? FirstInvalidId, string Message)
{
    public bool IsValid => FirstInvalidId is null;
}

/// <summary>Преглед на неизменяемия журнал на действията и проверка на целостта му.</summary>
public interface IAuditLogService
{
    Task<PagedResult<AuditLogItemDto>> SearchAsync(AuditSearch search, PageRequest page, CancellationToken cancellationToken = default);

    Task<AuditFilterOptions> GetFilterOptionsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Проверява, че всеки запис отговаря на хеша си и сочи хеша на предходния. Промяна или изтриване на запис
    /// извън приложението (напр. с друг инструмент за SQLite) се открива тук.
    /// </summary>
    Task<AuditVerificationResult> VerifyAsync(CancellationToken cancellationToken = default);
}

internal sealed class AuditLogService : IAuditLogService
{
    private static readonly JsonSerializerOptions PrettyJson = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly IPermissionService _permissions;
    private readonly TimeProvider _timeProvider;

    public AuditLogService(IWarehouseDbContextFactory contextFactory, IPermissionService permissions, TimeProvider timeProvider)
    {
        _contextFactory = contextFactory;
        _permissions = permissions;
        _timeProvider = timeProvider;
    }

    public async Task<PagedResult<AuditLogItemDto>> SearchAsync(AuditSearch search, PageRequest page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(page);
        await EnsureViewAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);

        IQueryable<AuditLog> query = context.AuditLogs.AsNoTracking();
        if (search.From is DateOnly from)
        {
            DateTime fromUtc = ToUtc(from);
            query = query.Where(a => a.OccurredAtUtc >= fromUtc);
        }

        if (search.To is DateOnly to)
        {
            DateTime toUtc = ToUtc(to.AddDays(1));
            query = query.Where(a => a.OccurredAtUtc < toUtc);
        }

        if (search.UserId is long userId)
        {
            query = query.Where(a => a.UserId == userId);
        }

        if (!string.IsNullOrWhiteSpace(search.Action))
        {
            query = query.Where(a => a.Action == search.Action);
        }

        if (!string.IsNullOrWhiteSpace(search.EntityType))
        {
            query = query.Where(a => a.EntityType == search.EntityType);
        }

        if (!string.IsNullOrWhiteSpace(search.Text))
        {
            // LIKE в SQLite не различава регистъра само при латиницата, затова двете страни се свеждат до малки букви.
            string pattern = "%" + search.Text.Trim().ToLowerInvariant().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal)
                .Replace("_", "\\_", StringComparison.Ordinal) + "%";
            query = query.Where(a =>
                EF.Functions.Like((a.EntityId ?? string.Empty).ToLower(), pattern, "\\")
                || EF.Functions.Like((a.Reason ?? string.Empty).ToLower(), pattern, "\\")
                || EF.Functions.Like((a.UserName).ToLower(), pattern, "\\")
                || EF.Functions.Like((a.MachineName).ToLower(), pattern, "\\")
                || EF.Functions.Like((a.OldValuesJson ?? string.Empty).ToLower(), pattern, "\\")
                || EF.Functions.Like((a.NewValuesJson ?? string.Empty).ToLower(), pattern, "\\"));
        }

        int total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        List<AuditLog> items = await query.OrderByDescending(a => a.Id)
            .Skip(page.SafePageIndex * page.SafePageSize).Take(page.SafePageSize)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new PagedResult<AuditLogItemDto>(
            items.Select(a => new AuditLogItemDto(a.Id, a.OccurredAtUtc, a.UserName, a.MachineName, a.SessionId, a.Action, a.EntityType, a.EntityId,
                Pretty(a.OldValuesJson), Pretty(a.NewValuesJson), a.Reason)).ToList(),
            total, page.SafePageIndex, page.SafePageSize);
    }

    public async Task<AuditFilterOptions> GetFilterOptionsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureViewAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        List<string> actions = await context.AuditLogs.AsNoTracking().Select(a => a.Action).Distinct().ToListAsync(cancellationToken).ConfigureAwait(false);
        List<string> entityTypes = await context.AuditLogs.AsNoTracking().Select(a => a.EntityType).Distinct().ToListAsync(cancellationToken).ConfigureAwait(false);
        var users = await context.Users.AsNoTracking().OrderBy(u => u.UserName).Select(u => new { u.Id, u.UserName }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return new AuditFilterOptions(
            actions.Order(StringComparer.CurrentCulture).ToList(),
            entityTypes.Order(StringComparer.CurrentCulture).ToList(),
            users.Select(u => (u.Id, u.UserName)).ToList());
    }

    public async Task<AuditVerificationResult> VerifyAsync(CancellationToken cancellationToken = default)
    {
        await EnsureViewAsync(cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        string? previousHash = null;
        long lastId = 0;
        int checkedCount = 0;
        const int batchSize = 2000;
        while (true)
        {
            long after = lastId;
            List<AuditLog> batch = await context.AuditLogs.AsNoTracking().Where(a => a.Id > after).OrderBy(a => a.Id).Take(batchSize)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            if (batch.Count == 0)
            {
                break;
            }

            foreach (AuditLog entry in batch)
            {
                if (!string.Equals(entry.PreviousHash, previousHash, StringComparison.Ordinal))
                {
                    return new AuditVerificationResult(checkedCount, entry.Id,
                        $"Веригата е прекъсната при запис №{entry.Id}: предходен запис липсва или е променен.");
                }

                if (!entry.HasValidHash())
                {
                    return new AuditVerificationResult(checkedCount, entry.Id, $"Запис №{entry.Id} е променен след записването му.");
                }

                previousHash = entry.Hash;
                lastId = entry.Id;
                checkedCount++;
            }
        }

        return new AuditVerificationResult(checkedCount, null, $"Журналът е цял: проверени са {checkedCount} записа.");
    }

    private Task<UserAccess> EnsureViewAsync(CancellationToken cancellationToken) =>
        _permissions.EnsureAsync(Code(Resources.AuditLog, Operations.View), cancellationToken);

    private DateTime ToUtc(DateOnly date) =>
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue), _timeProvider.LocalTimeZone);

    private static string? Pretty(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            return JsonSerializer.Serialize(document.RootElement, PrettyJson);
        }
        catch (JsonException)
        {
            return json;
        }
    }
}
