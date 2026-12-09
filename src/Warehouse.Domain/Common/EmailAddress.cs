using System;
using System.Net.Mail;

namespace Warehouse.Domain.Common;

/// <summary>Проверка на адрес за електронна поща, обща за контрагентите и потребителите.</summary>
public static class EmailAddress
{
    public const int MaxLength = 200;

    /// <summary>
    /// Връща подрязания адрес или <c>null</c> за празна стойност.
    /// Хвърля <see cref="DomainException"/>, ако адресът е невалиден (например без „@“ или с интервали).
    /// </summary>
    public static string? Validate(string? email, string fieldName = "Електронна поща")
    {
        string? trimmed = Guard.Optional(email, fieldName, MaxLength);
        if (trimmed is null)
        {
            return null;
        }

        if (!MailAddress.TryCreate(trimmed, out MailAddress? parsed) || !string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException("Електронната поща е невалидна.");
        }

        return trimmed;
    }
}
