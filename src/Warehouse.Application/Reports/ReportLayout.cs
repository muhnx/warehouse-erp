using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Warehouse.Application.Reports;

public enum ReportRowKind
{
    Data = 1,
    GroupHeader = 2,
    Subtotal = 3,
    Total = 4,
}

/// <summary>Ред от подредената справка: данни, заглавие на група, междинна или обща сума.</summary>
public sealed record ReportViewRow(ReportRowKind Kind, object?[] Values, string? Label = null)
{
    public bool IsData => Kind == ReportRowKind.Data;
}

/// <summary>Настройки на подредбата: групиране, сортиране и суми.</summary>
public sealed record ReportLayoutOptions(string? GroupByKey = null, string? SortKey = null, bool SortDescending = false, bool ShowTotals = true);

/// <summary>Подредена справка, готова за показване, печат и експорт.</summary>
public sealed class ReportView
{
    internal ReportView(ReportTable table, IReadOnlyList<ReportViewRow> rows, ReportLayoutOptions options)
    {
        Table = table;
        Rows = rows;
        Options = options;
    }

    public ReportTable Table { get; }

    public IReadOnlyList<ReportViewRow> Rows { get; }

    public ReportLayoutOptions Options { get; }

    public int DataRowCount => Rows.Count(r => r.IsData);
}

/// <summary>
/// Групира, сортира и изчислява междинни и общи суми. Работи в паметта върху вече ограничен резултат,
/// затова е един и същ за екрана, печата и всички формати за експорт.
/// </summary>
public static class ReportLayout
{
    public static ReportView Build(ReportTable table, ReportLayoutOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        options ??= new ReportLayoutOptions();
        int groupIndex = options.GroupByKey is null ? -1 : table.IndexOf(options.GroupByKey);
        int sortIndex = options.SortKey is null ? -1 : table.IndexOf(options.SortKey);

        IEnumerable<object?[]> data = table.Rows;
        if (sortIndex >= 0)
        {
            data = options.SortDescending
                ? data.OrderByDescending(r => r[sortIndex], ValueComparer.Instance)
                : data.OrderBy(r => r[sortIndex], ValueComparer.Instance);
        }

        List<object?[]> ordered = data.ToList();
        var rows = new List<ReportViewRow>(ordered.Count + 8);
        if (groupIndex < 0)
        {
            rows.AddRange(ordered.Select(r => new ReportViewRow(ReportRowKind.Data, r)));
        }
        else
        {
            ReportColumn groupColumn = table.Columns[groupIndex];

            // Групите се подреждат по стойността на колоната за групиране; редовете в групата запазват сортирането.
            foreach (IGrouping<string, object?[]> group in ordered
                         .GroupBy(r => ReportFormat.Format(r[groupIndex], groupColumn.Kind))
                         .OrderBy(g => g.First()[groupIndex], ValueComparer.Instance))
            {
                string name = group.Key.Length == 0 ? "(без стойност)" : group.Key;
                int count = group.Count();
                rows.Add(new ReportViewRow(ReportRowKind.GroupHeader, new object?[table.Columns.Count],
                    string.Create(CultureInfo.CurrentCulture, $"{groupColumn.Header}: {name} ({count})")));
                rows.AddRange(group.Select(r => new ReportViewRow(ReportRowKind.Data, r)));
                if (options.ShowTotals)
                {
                    rows.Add(new ReportViewRow(ReportRowKind.Subtotal, Sum(table, group), $"Общо за {name}"));
                }
            }
        }

        if (options.ShowTotals && table.Columns.Any(c => c.Summable))
        {
            rows.Add(new ReportViewRow(ReportRowKind.Total, Sum(table, ordered), "Общо"));
        }

        return new ReportView(table, rows, options);
    }

    private static object?[] Sum(ReportTable table, IEnumerable<object?[]> rows)
    {
        var totals = new object?[table.Columns.Count];
        List<object?[]> list = rows as List<object?[]> ?? rows.ToList();
        for (int i = 0; i < table.Columns.Count; i++)
        {
            ReportColumn column = table.Columns[i];
            if (!column.Summable)
            {
                continue;
            }

            if (column.Kind == ReportColumnKind.Count)
            {
                totals[i] = list.Sum(r => r[i] is int value ? value : 0);
            }
            else
            {
                totals[i] = list.Sum(r => r[i] is decimal value ? value : 0m);
            }
        }

        return totals;
    }

    /// <summary>Сравнява стойностите на една колона; null е най-малката стойност, текстът се сравнява по българската култура.</summary>
    private sealed class ValueComparer : IComparer<object?>
    {
        public static readonly ValueComparer Instance = new();

        private static readonly StringComparer Text = StringComparer.Create(CultureInfo.GetCultureInfo("bg-BG"), ignoreCase: true);

        public int Compare(object? x, object? y)
        {
            if (x is null)
            {
                return y is null ? 0 : -1;
            }

            if (y is null)
            {
                return 1;
            }

            return (x, y) switch
            {
                (string a, string b) => Text.Compare(a, b),
                (decimal a, decimal b) => a.CompareTo(b),
                (int a, int b) => a.CompareTo(b),
                (DateOnly a, DateOnly b) => a.CompareTo(b),
                (DateTime a, DateTime b) => a.CompareTo(b),
                _ => Text.Compare(Convert.ToString(x, CultureInfo.CurrentCulture), Convert.ToString(y, CultureInfo.CurrentCulture)),
            };
        }
    }
}

/// <summary>Общо форматиране на стойностите за екрана, печата, CSV и PDF.</summary>
public static class ReportFormat
{
    public static string Format(object? value, ReportColumnKind kind, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        return value switch
        {
            null => string.Empty,
            decimal number => kind switch
            {
                ReportColumnKind.Money => number.ToString("#,##0.00", culture),
                ReportColumnKind.Price => number.ToString("#,##0.00##", culture),
                ReportColumnKind.Percent => number.ToString("0.##", culture) + " %",
                _ => number.ToString("#,##0.####", culture),
            },
            int number => number.ToString("#,##0", culture),
            DateOnly date => date.ToString("dd.MM.yyyy", culture),
            DateTime dateTime => dateTime.ToString("dd.MM.yyyy HH:mm", culture),
            bool flag => flag ? "Да" : "Не",
            _ => Convert.ToString(value, culture) ?? string.Empty,
        };
    }

    /// <summary>Формат за числа в Excel според вида на колоната.</summary>
    public static string ExcelNumberFormat(ReportColumnKind kind) => kind switch
    {
        ReportColumnKind.Money => "#,##0.00",
        ReportColumnKind.Price => "#,##0.00##",
        ReportColumnKind.Percent => "0.00",
        ReportColumnKind.Count => "#,##0",
        ReportColumnKind.Date => "dd.mm.yyyy",
        ReportColumnKind.DateTime => "dd.mm.yyyy hh:mm",
        _ => "#,##0.####",
    };
}
