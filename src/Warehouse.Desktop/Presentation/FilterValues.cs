using System;
using System.Collections.Generic;
using System.Globalization;

namespace Warehouse.Desktop.Presentation;

/// <summary>Преобразуване на стойностите на запазените филтри от и към текст (независимо от културата).</summary>
public static class FilterValues
{
    public static string? From(long? value) => value?.ToString(CultureInfo.InvariantCulture);

    public static string From(bool value) => value ? "1" : "0";

    public static string? From(DateTime? value) => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string? From<TEnum>(TEnum? value)
        where TEnum : struct, Enum => value?.ToString();

    public static long? Id(IReadOnlyDictionary<string, string?> values, string key) =>
        values.TryGetValue(key, out string? text) && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) ? value : null;

    public static int? Number(IReadOnlyDictionary<string, string?> values, string key) =>
        values.TryGetValue(key, out string? text) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : null;

    public static bool Bool(IReadOnlyDictionary<string, string?> values, string key) =>
        values.TryGetValue(key, out string? text) && text == "1";

    public static DateTime? Date(IReadOnlyDictionary<string, string?> values, string key) =>
        values.TryGetValue(key, out string? text) && DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime value)
            ? value
            : null;

    public static TEnum? Enum<TEnum>(IReadOnlyDictionary<string, string?> values, string key)
        where TEnum : struct, Enum =>
        values.TryGetValue(key, out string? text) && System.Enum.TryParse(text, out TEnum value) ? value : null;
}
