using System;
using System.Globalization;
using System.Linq;

namespace Warehouse.Domain.Common;

/// <summary>Проверки на входните данни, които хвърлят <see cref="DomainException"/> с текст на български.</summary>
public static class Guard
{
    public static string Required(string? value, string fieldName, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainException($"Полето „{fieldName}“ е задължително.");
        }

        string trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new DomainException($"Полето „{fieldName}“ не може да е по-дълго от {maxLength} знака.");
        }

        return trimmed;
    }

    public static string? Optional(string? value, string fieldName, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new DomainException($"Полето „{fieldName}“ не може да е по-дълго от {maxLength} знака.");
        }

        return trimmed;
    }

    public static decimal NotNegative(decimal value, string fieldName)
    {
        if (value < 0)
        {
            throw new DomainException($"Полето „{fieldName}“ не може да е отрицателно.");
        }

        return value;
    }

    public static decimal Positive(decimal value, string fieldName)
    {
        if (value <= 0)
        {
            throw new DomainException($"Полето „{fieldName}“ трябва да е по-голямо от нула.");
        }

        return value;
    }

    public static decimal Percent(decimal value, string fieldName)
    {
        if (value < 0 || value > 100)
        {
            throw new DomainException($"Полето „{fieldName}“ трябва да е между 0 и 100.");
        }

        return value;
    }

    public static long Id(long value, string fieldName)
    {
        if (value <= 0)
        {
            throw new DomainException($"Полето „{fieldName}“ е задължително.");
        }

        return value;
    }

    public static DateTime Utc(DateTime value, string fieldName)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new DomainException(string.Format(CultureInfo.InvariantCulture, "Времето „{0}“ трябва да е в UTC.", fieldName));
        }

        return value;
    }

    public static string Digits(string value, string fieldName, params int[] allowedLengths)
    {
        if (!value.All(char.IsAsciiDigit) || !allowedLengths.Contains(value.Length))
        {
            string lengths = string.Join(" или ", allowedLengths);
            throw new DomainException($"Полето „{fieldName}“ трябва да съдържа {lengths} цифри.");
        }

        return value;
    }
}
