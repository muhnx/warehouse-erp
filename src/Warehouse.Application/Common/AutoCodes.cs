using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Partners;
using Warehouse.Domain.Settings;
using Warehouse.Domain.Warehousing;
using WarehouseEntity = Warehouse.Domain.Warehousing.Warehouse;

namespace Warehouse.Application.Common;

/// <summary>Серия автоматични кодове: настройка с префикса, минимален брой цифри и максимална дължина на кода.</summary>
internal sealed record CodeSeries(string PrefixSettingKey, int Digits, int MaxLength)
{
    /// <summary>ART-00001, ART-00002, …</summary>
    public static CodeSeries Products { get; } = new(SettingKeys.ProductCodePrefix, 5, Product.MaxCodeLength);

    /// <summary>SKL-01, SKL-02, …</summary>
    public static CodeSeries Warehouses { get; } = new(SettingKeys.WarehouseCodePrefix, 2, WarehouseEntity.MaxCodeLength);

    /// <summary>K-0001, K-0002, …</summary>
    public static CodeSeries Partners { get; } = new(SettingKeys.PartnerCodePrefix, 4, BusinessPartner.MaxCodeLength);
}

/// <summary>
/// Раздава поредни кодове ПРЕФИКС + номер. Следващият номер е най-големият вече използван номер със същия префикс плюс едно,
/// така че ръчно въведените кодове от същия вид (напр. ART-00120) не се дублират, а броенето продължава след тях.
/// </summary>
internal sealed class CodeAllocator
{
    private const int MaxNumberDigits = 18;

    private readonly string _prefix;
    private readonly string _normalizedPrefix;
    private readonly int _digits;
    private readonly int _maxLength;
    private readonly HashSet<string> _taken;
    private long _last;

    public CodeAllocator(string prefix, int digits, int maxLength, IEnumerable<string> takenNormalizedCodes)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(takenNormalizedCodes);
        _prefix = prefix.Trim();
        _normalizedPrefix = Codes.Normalize(_prefix);
        _digits = digits;
        _maxLength = maxLength;
        _taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (string code in takenNormalizedCodes)
        {
            Reserve(code);
        }
    }

    /// <summary>Отбелязва нормализиран код като зает (например ръчно въведен код от файл за импорт).</summary>
    public void Reserve(string normalizedCode)
    {
        ArgumentNullException.ThrowIfNull(normalizedCode);
        if (!_taken.Add(normalizedCode))
        {
            return;
        }

        if (normalizedCode.Length <= _normalizedPrefix.Length
            || !normalizedCode.StartsWith(_normalizedPrefix, StringComparison.Ordinal))
        {
            return;
        }

        string rest = normalizedCode[_normalizedPrefix.Length..];
        if (rest.Length <= MaxNumberDigits
            && rest.All(char.IsAsciiDigit)
            && long.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out long number)
            && number > _last)
        {
            _last = number;
        }
    }

    /// <summary>Връща следващия свободен код и го отбелязва като зает.</summary>
    public string Next()
    {
        while (true)
        {
            _last++;
            string code = _prefix + _last.ToString("D" + _digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            if (code.Length > _maxLength)
            {
                throw new DomainException(
                    $"Автоматичният код {code} е по-дълъг от позволените {_maxLength} знака. Скъсете префикса в „Настройки“ или въведете кода ръчно.");
            }

            if (_taken.Add(Codes.Normalize(code)))
            {
                return code;
            }
        }
    }
}

/// <summary>Общи помощни методи за автоматичното кодиране на артикули, складове, контрагенти и складови места.</summary>
internal static class AutoCodes
{
    private const int MaxSaveAttempts = 3;

    /// <summary>Истина, ако потребителят е оставил кода празен и той трябва да се генерира.</summary>
    public static bool IsAuto(string? code) => string.IsNullOrWhiteSpace(code);

    /// <summary>Създава разпределител за серията, като зарежда заетите кодове с текущия префикс.</summary>
    public static async Task<CodeAllocator> CreateAllocatorAsync(
        IWarehouseDbContext context,
        CodeSeries series,
        IQueryable<string> normalizedCodes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(normalizedCodes);
        string prefix = await GetPrefixAsync(context, series.PrefixSettingKey, cancellationToken).ConfigureAwait(false);
        string normalizedPrefix = Codes.Normalize(prefix);
        List<string> taken = await normalizedCodes
            .Where(c => c.StartsWith(normalizedPrefix))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return new CodeAllocator(prefix, series.Digits, series.MaxLength, taken);
    }

    /// <summary>Следващият свободен код от серията.</summary>
    public static async Task<string> NextAsync(
        IWarehouseDbContext context,
        CodeSeries series,
        IQueryable<string> normalizedCodes,
        CancellationToken cancellationToken)
    {
        CodeAllocator allocator = await CreateAllocatorAsync(context, series, normalizedCodes, cancellationToken).ConfigureAwait(false);
        return allocator.Next();
    }

    public static async Task<string> GetPrefixAsync(IWarehouseDbContext context, string settingKey, CancellationToken cancellationToken)
    {
        string? stored = await context.ApplicationSettings
            .AsNoTracking()
            .Where(s => s.Key == settingKey)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return (stored ?? DefaultSettings.Values.GetValueOrDefault(settingKey) ?? string.Empty).Trim();
    }

    /// <summary>
    /// Записва нов запис. Ако кодът е автоматичен и друг потребител междувременно е взел същия код
    /// (нарушен уникален индекс), се взема следващият свободен код и записът се опитва отново.
    /// </summary>
    public static async Task SaveNewAsync(IWarehouseDbContext context, bool autoCode, Func<Task> assignNextCode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(assignNextCode);
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (DbUpdateException ex) when (autoCode && attempt < MaxSaveAttempts && IsUniqueViolation(ex))
            {
                await assignNextCode().ConfigureAwait(false);
            }
        }
    }

    /// <summary>SQLite съобщава за нарушен уникален индекс с текста „UNIQUE constraint failed“.</summary>
    internal static bool IsUniqueViolation(DbUpdateException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Код за складово място сред местата със същия родител: зоните получават букви (A, B, C…),
    /// а по-долните нива – номера (редове и стелажи 01, 02…, нива 1, 2…, клетки 01, 02…), както в примера A-01-03-2-05.
    /// </summary>
    public static string NextLocationCode(LocationLevel level, IEnumerable<string> siblingCodes)
    {
        ArgumentNullException.ThrowIfNull(siblingCodes);
        var taken = siblingCodes.Select(Codes.Normalize).ToHashSet(StringComparer.Ordinal);
        if (level == LocationLevel.Zone)
        {
            for (char letter = 'A'; letter <= 'Z'; letter++)
            {
                string candidate = new string(letter, 1);
                if (!taken.Contains(candidate))
                {
                    return candidate;
                }
            }
        }

        int digits = level == LocationLevel.Shelf ? 1 : 2;
        return new CodeAllocator(string.Empty, digits, StorageLocation.MaxCodeLength, taken).Next();
    }
}
