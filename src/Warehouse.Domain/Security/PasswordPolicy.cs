using System;
using System.Linq;
using System.Security.Cryptography;
using Warehouse.Domain.Common;

namespace Warehouse.Domain.Security;

/// <summary>Изисквания към новата парола: поне 8 знака, буква и цифра, различна от потребителското име.</summary>
public static class PasswordPolicy
{
    public const int MinLength = 8;
    public const int MaxLength = 128;

    public const string Description = "Паролата трябва да е поне 8 знака и да съдържа поне една буква и една цифра.";

    public static void Validate(string password, string userName)
    {
        ArgumentNullException.ThrowIfNull(password);
        if (password.Length < MinLength || password.Length > MaxLength || !password.Any(char.IsLetter) || !password.Any(char.IsDigit))
        {
            throw new DomainException(Description);
        }

        if (string.Equals(password, userName, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException("Паролата не може да съвпада с потребителското име.");
        }
    }

    /// <summary>
    /// Случайна временна парола от 12 знака (криптографски генератор), която отговаря на политиката.
    /// Без лесни за объркване знаци (0/O, 1/l/I), за да се продиктува без грешки.
    /// </summary>
    public static string GenerateTemporary()
    {
        const string letters = "abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ";
        const string digits = "23456789";
        const string all = letters + digits;
        char[] result = new char[12];
        result[0] = letters[RandomNumberGenerator.GetInt32(letters.Length)];
        result[1] = digits[RandomNumberGenerator.GetInt32(digits.Length)];
        for (int i = 2; i < result.Length; i++)
        {
            result[i] = all[RandomNumberGenerator.GetInt32(all.Length)];
        }

        RandomNumberGenerator.Shuffle(result.AsSpan());
        return new string(result);
    }
}
