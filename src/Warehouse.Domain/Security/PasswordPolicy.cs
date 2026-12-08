using System;
using System.Linq;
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
}
