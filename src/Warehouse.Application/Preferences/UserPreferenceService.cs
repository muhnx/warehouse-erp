using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Common;
using Warehouse.Domain.Administration;
using Warehouse.Domain.Common;

namespace Warehouse.Application.Preferences;

/// <summary>Запазен филтър: име и стойности на полетата по ключ.</summary>
public sealed record SavedFilter(string Name, IReadOnlyDictionary<string, string?> Values);

/// <summary>Настройки на изглед за текущия потребител: запазени филтри и видими колони.</summary>
public sealed record ViewPreferences(IReadOnlyList<SavedFilter> Filters, IReadOnlyList<string>? VisibleColumns)
{
    public static readonly ViewPreferences Empty = new(Array.Empty<SavedFilter>(), null);
}

public interface IUserPreferenceService
{
    Task<ViewPreferences> GetAsync(string viewKey, CancellationToken cancellationToken = default);

    /// <summary>Записва филтъра; филтър със същото име се заменя.</summary>
    Task SaveFilterAsync(string viewKey, SavedFilter filter, CancellationToken cancellationToken = default);

    Task DeleteFilterAsync(string viewKey, string name, CancellationToken cancellationToken = default);

    /// <summary>Видимите колони по ключ; <c>null</c> връща колоните по подразбиране.</summary>
    Task SaveVisibleColumnsAsync(string viewKey, IReadOnlyList<string>? columns, CancellationToken cancellationToken = default);
}

internal sealed class UserPreferenceService : IUserPreferenceService
{
    private const int MaxFilters = 30;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly ICurrentUserContext _currentUser;

    public UserPreferenceService(IWarehouseDbContextFactory contextFactory, ICurrentUserContext currentUser)
    {
        _contextFactory = contextFactory;
        _currentUser = currentUser;
    }

    public async Task<ViewPreferences> GetAsync(string viewKey, CancellationToken cancellationToken = default)
    {
        long userId = RequireUser();
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        UserPreference? preference = await context.UserPreferences.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == userId && p.ViewKey == viewKey, cancellationToken)
            .ConfigureAwait(false);
        return preference is null ? ViewPreferences.Empty : new ViewPreferences(ReadFilters(preference.FiltersJson), ReadColumns(preference.ColumnsJson));
    }

    public async Task SaveFilterAsync(string viewKey, SavedFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        string name = Guard.Required(filter.Name, "Име на филтъра", 60);
        await UpdateAsync(viewKey, preference =>
        {
            List<SavedFilter> filters = ReadFilters(preference.FiltersJson).Where(f => !string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (filters.Count >= MaxFilters)
            {
                throw new DomainException($"Може да се запазят най-много {MaxFilters} филтъра за един списък.");
            }

            filters.Add(filter with { Name = name });
            preference.Update(Write(filters.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList()), preference.ColumnsJson);
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task DeleteFilterAsync(string viewKey, string name, CancellationToken cancellationToken = default) =>
        UpdateAsync(viewKey, preference =>
        {
            List<SavedFilter> filters = ReadFilters(preference.FiltersJson).Where(f => !string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
            preference.Update(filters.Count == 0 ? null : Write(filters), preference.ColumnsJson);
        }, cancellationToken);

    public Task SaveVisibleColumnsAsync(string viewKey, IReadOnlyList<string>? columns, CancellationToken cancellationToken = default) =>
        UpdateAsync(viewKey, preference => preference.Update(preference.FiltersJson, columns is null ? null : Write(columns)), cancellationToken);

    private async Task UpdateAsync(string viewKey, Action<UserPreference> change, CancellationToken cancellationToken)
    {
        Guard.Required(viewKey, "Изглед", 100);
        long userId = RequireUser();
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        UserPreference? preference = await context.UserPreferences
            .FirstOrDefaultAsync(p => p.UserId == userId && p.ViewKey == viewKey, cancellationToken)
            .ConfigureAwait(false);
        if (preference is null)
        {
            preference = new UserPreference(userId, viewKey);
            context.UserPreferences.Add(preference);
        }

        change(preference);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private long RequireUser() => _currentUser.UserId ?? throw new AccessDeniedException("Не сте влезли в системата.");

    private static string Write<T>(T value) => JsonSerializer.Serialize(value, Json);

    private static List<SavedFilter> ReadFilters(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new List<SavedFilter>();
        }

        try
        {
            return JsonSerializer.Deserialize<List<StoredFilter>>(json, Json)?
                .Where(f => !string.IsNullOrWhiteSpace(f.Name))
                .Select(f => new SavedFilter(f.Name!, f.Values ?? new Dictionary<string, string?>()))
                .ToList() ?? new List<SavedFilter>();
        }
        catch (JsonException)
        {
            // Повредена настройка не трябва да спира работата със списъка.
            return new List<SavedFilter>();
        }
    }

    private static List<string>? ReadColumns(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed class StoredFilter
    {
        public string? Name { get; set; }

        public Dictionary<string, string?>? Values { get; set; }
    }
}
