using System;
using Warehouse.Domain.Common;

namespace Warehouse.Domain.Settings;

/// <summary>
/// Системна настройка, съхранявана в базата данни като двойка ключ–стойност.
/// </summary>
public sealed class ApplicationSetting : IVersioned
{
    public const int MaxKeyLength = 100;
    public const int MaxValueLength = 4000;

    private ApplicationSetting()
    {
        Key = string.Empty;
        Value = string.Empty;
    }

    public ApplicationSetting(string key, string value, DateTime createdAtUtc)
    {
        Key = ValidateKey(key);
        Value = ValidateValue(value);
        ModifiedAtUtc = EnsureUtc(createdAtUtc);
        Version = 1;
    }

    public string Key { get; private set; }

    public string Value { get; private set; }

    public DateTime ModifiedAtUtc { get; private set; }

    public long? ModifiedByUserId { get; private set; }

    /// <summary>Маркер за optimistic concurrency; увеличава се от инфраструктурата при всеки запис на промяна.</summary>
    public long Version { get; private set; }

    /// <summary>Променя стойността. Връща <c>false</c>, ако стойността е същата и промяна не е направена.</summary>
    public bool ChangeValue(string newValue, DateTime changedAtUtc, long? changedByUserId)
    {
        string validated = ValidateValue(newValue);
        if (string.Equals(Value, validated, StringComparison.Ordinal))
        {
            return false;
        }

        Value = validated;
        ModifiedAtUtc = EnsureUtc(changedAtUtc);
        ModifiedByUserId = changedByUserId;
        return true;
    }

    private static string ValidateKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new DomainException("Ключът на настройката е задължителен.");
        }

        string trimmed = key.Trim();
        if (trimmed.Length > MaxKeyLength)
        {
            throw new DomainException($"Ключът на настройката не може да е по-дълъг от {MaxKeyLength} знака.");
        }

        return trimmed;
    }

    private static string ValidateValue(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length > MaxValueLength)
        {
            throw new DomainException($"Стойността на настройката не може да е по-дълга от {MaxValueLength} знака.");
        }

        return value;
    }

    private static DateTime EnsureUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new DomainException("Времето на промяна трябва да е в UTC.");
        }

        return value;
    }
}
