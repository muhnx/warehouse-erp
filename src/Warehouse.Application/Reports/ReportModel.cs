using System;
using System.Collections.Generic;
using System.Linq;

namespace Warehouse.Application.Reports;

/// <summary>Вид на стойностите в колона; определя подравняването, формата и дали колоната може да се сумира.</summary>
public enum ReportColumnKind
{
    Text = 1,
    Count = 2,
    Quantity = 3,
    Money = 4,
    Price = 5,
    Percent = 6,
    Date = 7,
    DateTime = 8,
}

/// <summary>Колони с цени се показват само на потребители със съответното право.</summary>
public enum PriceSensitivity
{
    None = 0,
    Cost = 1,
    SalePrice = 2,

    /// <summary>Изисква и двете права (например марж, от който може да се изчисли другата цена).</summary>
    CostAndSalePrice = 3,
}

/// <summary>Колона на справка или експортиран списък.</summary>
/// <param name="Key">Уникален ключ (английски); използва се за групиране, сортиране и запазване на настройки.</param>
/// <param name="Header">Заглавие на български.</param>
/// <param name="Summable">Колоната участва в междинните и общите суми.</param>
public sealed record ReportColumn(
    string Key,
    string Header,
    ReportColumnKind Kind,
    bool Summable = false,
    PriceSensitivity Sensitivity = PriceSensitivity.None)
{
    public bool IsNumeric => Kind is ReportColumnKind.Count or ReportColumnKind.Quantity or ReportColumnKind.Money
        or ReportColumnKind.Price or ReportColumnKind.Percent;

    public static ReportColumn Text(string key, string header) => new(key, header, ReportColumnKind.Text);

    public static ReportColumn Date(string key, string header) => new(key, header, ReportColumnKind.Date);

    public static ReportColumn DateTime(string key, string header) => new(key, header, ReportColumnKind.DateTime);

    public static ReportColumn Quantity(string key, string header, bool summable = true) => new(key, header, ReportColumnKind.Quantity, summable);

    public static ReportColumn Count(string key, string header, bool summable = false) => new(key, header, ReportColumnKind.Count, summable);

    public static ReportColumn Cost(string key, string header, bool summable = true) =>
        new(key, header, ReportColumnKind.Money, summable, PriceSensitivity.Cost);

    public static ReportColumn UnitCost(string key, string header) => new(key, header, ReportColumnKind.Price, false, PriceSensitivity.Cost);

    public static ReportColumn SaleAmount(string key, string header, bool summable = true) =>
        new(key, header, ReportColumnKind.Money, summable, PriceSensitivity.SalePrice);

    public static ReportColumn SalePrice(string key, string header) => new(key, header, ReportColumnKind.Price, false, PriceSensitivity.SalePrice);
}

/// <summary>
/// Таблица с резултат: справка или експортиран списък. Редовете са стойности по реда на колоните
/// (string, decimal, int, DateOnly, DateTime или null).
/// </summary>
public sealed class ReportTable
{
    public ReportTable(string title, IReadOnlyList<ReportColumn> columns, IReadOnlyList<object?[]> rows, string? subtitle = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);
        if (columns.Select(c => c.Key).Distinct(StringComparer.Ordinal).Count() != columns.Count)
        {
            throw new ArgumentException("Ключовете на колоните трябва да са уникални.", nameof(columns));
        }

        foreach (object?[] row in rows)
        {
            if (row.Length != columns.Count)
            {
                throw new ArgumentException("Броят стойности в ред не съвпада с броя колони.", nameof(rows));
            }
        }

        Title = title;
        Columns = columns;
        Rows = rows;
        Subtitle = subtitle;
    }

    public string Title { get; }

    /// <summary>Описание на избраните параметри (период, склад и т.н.), отпечатвано под заглавието.</summary>
    public string? Subtitle { get; }

    public IReadOnlyList<ReportColumn> Columns { get; }

    public IReadOnlyList<object?[]> Rows { get; }

    public int IndexOf(string key)
    {
        for (int i = 0; i < Columns.Count; i++)
        {
            if (string.Equals(Columns[i].Key, key, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Нова таблица само с колоните, за които <paramref name="keep"/> връща true.</summary>
    public ReportTable SelectColumns(Func<ReportColumn, bool> keep)
    {
        ArgumentNullException.ThrowIfNull(keep);
        int[] indexes = Enumerable.Range(0, Columns.Count).Where(i => keep(Columns[i])).ToArray();
        if (indexes.Length == Columns.Count)
        {
            return this;
        }

        return new ReportTable(
            Title,
            indexes.Select(i => Columns[i]).ToList(),
            Rows.Select(r => indexes.Select(i => r[i]).ToArray()).ToList(),
            Subtitle);
    }

    public ReportTable WithSubtitle(string? subtitle) => new(Title, Columns, Rows, subtitle);
}

/// <summary>Параметрите, които поддържа справката; екранът показва само тях.</summary>
[Flags]
public enum ReportParameterKinds
{
    None = 0,
    Period = 1,
    AsOfDate = 2,
    Warehouse = 4,
    Product = 8,
    Category = 16,
    Partner = 32,
    Days = 64,
    IncludeZero = 128,
    User = 256,
}

/// <summary>Стойности на параметрите. Неизползваните от справката се игнорират.</summary>
public sealed record ReportParameters
{
    public DateOnly? FromDate { get; init; }

    public DateOnly? ToDate { get; init; }

    public DateOnly? AsOfDate { get; init; }

    public long? WarehouseId { get; init; }

    public long? ProductId { get; init; }

    public long? CategoryId { get; init; }

    public long? PartnerId { get; init; }

    public long? UserId { get; init; }

    /// <summary>Брой дни: за изтичащи срокове (по подразбиране 30) и залежали артикули (по подразбиране 90).</summary>
    public int? Days { get; init; }

    public bool IncludeZero { get; init; }
}

/// <summary>Описание на справка за списъка в екрана „Справки“.</summary>
public sealed record ReportDescriptor(
    string Code,
    string Title,
    string Category,
    string Description,
    ReportParameterKinds Parameters,
    string RequiredPermission,
    string? DefaultGroupKey = null,
    int DefaultDays = 0)
{
    public bool Uses(ReportParameterKinds kind) => (Parameters & kind) == kind;
}
