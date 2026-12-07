using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using ClosedXML.Excel;
using CsvHelper;
using CsvHelper.Configuration;
using Warehouse.Application.Import;
using Warehouse.Domain.Common;

namespace Warehouse.Infrastructure.Import;

/// <summary>
/// Чете CSV (CsvHelper, разделител „;“, „,“ или табулация – разпознава се автоматично) и Excel .xlsx (ClosedXML, първия лист).
/// Стойностите се връщат като текст; числата от Excel са с десетична точка, а датите – във формат гггг-ММ-дд.
/// </summary>
internal sealed class TabularFileReader : ITabularFileReader
{
    private static readonly char[] Delimiters = { ';', ',', '\t' };

    public IReadOnlyList<string> SupportedExtensions { get; } = new[] { ".csv", ".txt", ".xlsx" };

    public TabularData Read(Stream stream, string fileName)
    {
        ArgumentNullException.ThrowIfNull(stream);
        string extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        try
        {
            return extension switch
            {
                ".csv" or ".txt" => ReadCsv(stream, Path.GetFileName(fileName)!),
                ".xlsx" => ReadExcel(stream, Path.GetFileName(fileName)!),
                _ => throw new DomainException("Поддържат се файлове CSV (.csv, .txt) и Excel (.xlsx)."),
            };
        }
        catch (Exception ex) when (ex is CsvHelperException or InvalidDataException or IOException or FormatException
                                   or DocumentFormat.OpenXml.Packaging.OpenXmlPackageException or ArgumentException)
        {
            throw new DomainException($"Файлът „{Path.GetFileName(fileName)}“ не може да бъде прочетен: {ex.Message}", ex);
        }
    }

    private static TabularData ReadCsv(Stream stream, string fileName)
    {
        // UTF-8 с или без BOM; ако файлът не е валиден UTF-8 (напр. стар Excel експорт), се чете като Windows-1251.
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        byte[] bytes = buffer.ToArray();
        string text = Decode(bytes);
        char delimiter = DetectDelimiter(text);

        var configuration = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            Delimiter = delimiter.ToString(),
            HasHeaderRecord = false,
            BadDataFound = null,
            MissingFieldFound = null,
            DetectColumnCountChanges = false,
            TrimOptions = TrimOptions.Trim,
            IgnoreBlankLines = true,
        };

        using var reader = new StringReader(text);
        using var csv = new CsvReader(reader, configuration);
        var records = new List<string?[]>();
        while (csv.Read())
        {
            string?[] record = csv.Parser.Record ?? Array.Empty<string?>();
            records.Add(record);
            if (records.Count > TabularData.MaxRows + 1)
            {
                break;
            }
        }

        return Build(fileName, records);
    }

    private static TabularData ReadExcel(Stream stream, string fileName)
    {
        using var workbook = new XLWorkbook(stream);
        IXLWorksheet sheet = workbook.Worksheets.FirstOrDefault()
            ?? throw new DomainException("Excel файлът няма листове.");
        IXLRange? used = sheet.RangeUsed();
        var records = new List<string?[]>();
        if (used is not null)
        {
            int firstColumn = used.FirstColumn().ColumnNumber();
            int lastColumn = used.LastColumn().ColumnNumber();
            foreach (IXLRangeRow row in used.Rows())
            {
                var values = new string?[lastColumn - firstColumn + 1];
                for (int c = firstColumn; c <= lastColumn; c++)
                {
                    values[c - firstColumn] = CellText(row.Worksheet.Cell(row.RowNumber(), c));
                }

                records.Add(values);
                if (records.Count > TabularData.MaxRows + 1)
                {
                    break;
                }
            }
        }

        return Build($"{fileName} [{sheet.Name}]", records);
    }

    private static string? CellText(IXLCell cell)
    {
        XLCellValue value = cell.Value;
        return value.Type switch
        {
            XLDataType.Blank => null,
            XLDataType.Number => value.GetNumber().ToString("0.############", CultureInfo.InvariantCulture),
            XLDataType.Boolean => value.GetBoolean() ? "да" : "не",
            XLDataType.DateTime => value.GetDateTime().TimeOfDay == TimeSpan.Zero
                ? value.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : value.GetDateTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            XLDataType.TimeSpan => value.GetTimeSpan().ToString("c", CultureInfo.InvariantCulture),
            XLDataType.Error => null,
            _ => cell.GetFormattedString(),
        };
    }

    /// <summary>Първият непразен ред е заглавен; празните заглавия получават име „Колона N“.</summary>
    private static TabularData Build(string sourceName, List<string?[]> records)
    {
        int headerIndex = records.FindIndex(r => r.Any(v => !string.IsNullOrWhiteSpace(v)));
        if (headerIndex < 0)
        {
            throw new DomainException("Файлът е празен.");
        }

        string?[] headerRecord = records[headerIndex];
        int width = records.Skip(headerIndex).Max(r => r.Length);
        var headers = new List<string>(width);
        for (int i = 0; i < width; i++)
        {
            string? header = i < headerRecord.Length ? headerRecord[i]?.Trim() : null;
            headers.Add(string.IsNullOrEmpty(header) ? $"Колона {i + 1}" : header);
        }

        var rows = records.Skip(headerIndex + 1)
            .Select(r => (IReadOnlyList<string?>)r)
            .ToList();
        return new TabularData(sourceName, headers, rows);
    }

    private static string Decode(byte[] bytes)
    {
        var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        int offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        try
        {
            return strictUtf8.GetString(bytes, offset, bytes.Length - offset);
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1251).GetString(bytes);
        }
    }

    /// <summary>Разделителят, който се среща най-често в първия ред (извън кавички).</summary>
    private static char DetectDelimiter(string text)
    {
        string firstLine = text.Split('\n', 2)[0];
        var counts = Delimiters.ToDictionary(d => d, _ => 0);
        bool quoted = false;
        foreach (char c in firstLine)
        {
            if (c == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && counts.TryGetValue(c, out int count))
            {
                counts[c] = count + 1;
            }
        }

        KeyValuePair<char, int> best = counts.OrderByDescending(p => p.Value).First();
        return best.Value == 0 ? ';' : best.Key;
    }
}
