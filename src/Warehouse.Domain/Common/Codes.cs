using System;
using System.Text;

namespace Warehouse.Domain.Common;

/// <summary>
/// Нормализиране на кодове за проверка на уникалност без значение от регистъра и интервалите.
/// SQLite NOCASE работи само за латиница, затова нормализираната стойност се пази в отделна колона.
/// </summary>
public static class Codes
{
    public static string Normalize(string code)
    {
        ArgumentNullException.ThrowIfNull(code);

        var builder = new StringBuilder(code.Length);
        foreach (char c in code)
        {
            if (!char.IsWhiteSpace(c))
            {
                builder.Append(char.ToUpperInvariant(c));
            }
        }

        return builder.ToString();
    }
}
