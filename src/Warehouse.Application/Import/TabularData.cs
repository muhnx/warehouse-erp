using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Warehouse.Application.Import;

/// <summary>Прочетена таблица от CSV или Excel файл: заглавен ред и редове с данни като текст.</summary>
public sealed class TabularData
{
    /// <summary>Най-много редове с данни в един файл за импорт.</summary>
    public const int MaxRows = 50_000;

    public TabularData(string sourceName, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string?>> rows)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(rows);
        SourceName = sourceName ?? string.Empty;
        Headers = headers;
        Rows = rows;
    }

    /// <summary>Име на файла (и на листа при Excel).</summary>
    public string SourceName { get; }

    public IReadOnlyList<string> Headers { get; }

    public IReadOnlyList<IReadOnlyList<string?>> Rows { get; }

    /// <summary>Стойността в клетката; празен текст се връща като null.</summary>
    public string? Cell(int rowIndex, int columnIndex)
    {
        IReadOnlyList<string?> row = Rows[rowIndex];
        if (columnIndex < 0 || columnIndex >= row.Count)
        {
            return null;
        }

        string? value = row[columnIndex]?.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    /// <summary>Номерът на реда във файла (заглавният ред е 1).</summary>
    public static int FileRowNumber(int rowIndex) => rowIndex + 2;

    /// <summary>Първите редове за преглед преди импорта.</summary>
    public IReadOnlyList<IReadOnlyList<string?>> Preview(int count) => Rows.Take(count).ToList();
}

/// <summary>Чете CSV и Excel (.xlsx) файлове като таблица с текстови стойности.</summary>
public interface ITabularFileReader
{
    /// <summary>Разширенията, които могат да се четат (с точка, малки букви).</summary>
    IReadOnlyList<string> SupportedExtensions { get; }

    /// <summary>Чете първия лист (при Excel) или целия файл (при CSV). Първият непразен ред е заглавен.</summary>
    TabularData Read(Stream stream, string fileName);
}
