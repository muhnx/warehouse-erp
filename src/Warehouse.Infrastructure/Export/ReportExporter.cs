using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ClosedXML.Excel;
using CsvHelper;
using CsvHelper.Configuration;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using Warehouse.Application.Reports;

namespace Warehouse.Infrastructure.Export;

/// <summary>Експорт в CSV (CsvHelper), Excel (ClosedXML) и PDF (PDFsharp/MigraDoc). Всички библиотеки са с лиценз MIT или MS-PL/Apache 2.0.</summary>
internal sealed class ReportExporter : IReportExporter
{
    private static readonly CultureInfo Bulgarian = CultureInfo.GetCultureInfo("bg-BG");

    public async Task ExportAsync(ReportView view, ExportFormat format, Stream output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(output);
        switch (format)
        {
            case ExportFormat.Csv:
                await WriteCsvAsync(view, output, cancellationToken).ConfigureAwait(false);
                break;
            case ExportFormat.Excel:
                WriteExcel(view, output);
                break;
            case ExportFormat.Pdf:
                PdfFontResolver.EnsureRegistered();
                WritePdf(view, output);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(format), format, null);
        }
    }

    /// <summary>
    /// CSV с разделител „;“ и UTF-8 с BOM: така Excel с български регионални настройки го отваря директно,
    /// а десетичната запетая не се бърка с разделителя.
    /// </summary>
    private static async Task WriteCsvAsync(ReportView view, Stream output, CancellationToken cancellationToken)
    {
        var configuration = new CsvConfiguration(Bulgarian) { Delimiter = ";" };
        await using var writer = new StreamWriter(output, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true);
        await using var csv = new CsvWriter(writer, configuration);
        foreach (var column in view.Table.Columns)
        {
            csv.WriteField(column.Header);
        }

        await csv.NextRecordAsync().ConfigureAwait(false);
        foreach (ReportViewRow row in view.Rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int i = 0; i < view.Table.Columns.Count; i++)
            {
                ReportColumn column = view.Table.Columns[i];
                string text = i == 0 && row.Label is not null && row.Values[i] is null
                    ? row.Label
                    : CsvValue(row.Values[i], column.Kind);
                csv.WriteField(text);
            }

            await csv.NextRecordAsync().ConfigureAwait(false);
        }

        await csv.FlushAsync().ConfigureAwait(false);
    }

    /// <summary>Числата се пишат без разделител за хилядите, за да ги разпознае Excel като числа.</summary>
    private static string CsvValue(object? value, ReportColumnKind kind) => value switch
    {
        decimal number => number.ToString(kind == ReportColumnKind.Money ? "0.00" : "0.####", Bulgarian),
        int number => number.ToString(Bulgarian),
        _ => ReportFormat.Format(value, kind, Bulgarian),
    };

    private static void WriteExcel(ReportView view, Stream output)
    {
        using var workbook = new XLWorkbook();
        string sheetName = new string(view.Table.Title.Where(c => c is not (':' or '\\' or '/' or '?' or '*' or '[' or ']')).Take(31).ToArray());
        IXLWorksheet sheet = workbook.Worksheets.Add(sheetName.Length == 0 ? "Справка" : sheetName);
        int columns = view.Table.Columns.Count;
        sheet.Cell(1, 1).Value = view.Table.Title;
        sheet.Cell(1, 1).Style.Font.Bold = true;
        sheet.Cell(1, 1).Style.Font.FontSize = 14;
        int headerRow = 3;
        if (!string.IsNullOrWhiteSpace(view.Table.Subtitle))
        {
            sheet.Cell(2, 1).Value = view.Table.Subtitle;
            sheet.Cell(2, 1).Style.Font.Italic = true;
        }

        for (int c = 0; c < columns; c++)
        {
            IXLCell cell = sheet.Cell(headerRow, c + 1);
            cell.Value = view.Table.Columns[c].Header;
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#DDE5F0");
            cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        }

        int rowIndex = headerRow + 1;
        foreach (ReportViewRow row in view.Rows)
        {
            for (int c = 0; c < columns; c++)
            {
                ReportColumn column = view.Table.Columns[c];
                IXLCell cell = sheet.Cell(rowIndex, c + 1);
                object? value = row.Values[c];
                if (c == 0 && value is null && row.Label is not null)
                {
                    cell.Value = row.Label;
                    continue;
                }

                switch (value)
                {
                    case decimal number:
                        cell.Value = number;
                        cell.Style.NumberFormat.Format = ReportFormat.ExcelNumberFormat(column.Kind);
                        break;
                    case int number:
                        cell.Value = number;
                        cell.Style.NumberFormat.Format = ReportFormat.ExcelNumberFormat(ReportColumnKind.Count);
                        break;
                    case DateOnly date:
                        cell.Value = date.ToDateTime(TimeOnly.MinValue);
                        cell.Style.NumberFormat.Format = ReportFormat.ExcelNumberFormat(ReportColumnKind.Date);
                        break;
                    case DateTime dateTime:
                        cell.Value = dateTime;
                        cell.Style.NumberFormat.Format = ReportFormat.ExcelNumberFormat(ReportColumnKind.DateTime);
                        break;
                    case null:
                        break;
                    default:
                        cell.Value = ReportFormat.Format(value, column.Kind, Bulgarian);
                        break;
                }
            }

            if (!row.IsData)
            {
                IXLRange range = sheet.Range(rowIndex, 1, rowIndex, columns);
                range.Style.Font.Bold = true;
                if (row.Kind == ReportRowKind.GroupHeader)
                {
                    range.Style.Fill.BackgroundColor = XLColor.FromHtml("#F0F3F8");
                }
                else
                {
                    range.Style.Border.TopBorder = XLBorderStyleValues.Thin;
                }
            }

            rowIndex++;
        }

        sheet.SheetView.FreezeRows(headerRow);
        sheet.Columns(1, columns).AdjustToContents(headerRow, rowIndex, 8, 60);
        workbook.SaveAs(output);
    }

    private static void WritePdf(ReportView view, Stream output)
    {
        int columnCount = view.Table.Columns.Count;
        var document = new Document();
        document.Info.Title = view.Table.Title;
        Style normal = document.Styles[StyleNames.Normal]!;
        normal.Font.Name = PdfFontResolver.FamilyName;
        normal.Font.Size = columnCount > 9 ? 7 : 8;

        Section section = document.AddSection();
        section.PageSetup = document.DefaultPageSetup.Clone();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.Orientation = columnCount > 6 ? Orientation.Landscape : Orientation.Portrait;
        section.PageSetup.LeftMargin = Unit.FromCentimeter(1.2);
        section.PageSetup.RightMargin = Unit.FromCentimeter(1.2);
        section.PageSetup.TopMargin = Unit.FromCentimeter(1.5);
        section.PageSetup.BottomMargin = Unit.FromCentimeter(1.5);

        Paragraph title = section.AddParagraph(view.Table.Title);
        title.Format.Font.Size = 13;
        title.Format.Font.Bold = true;
        if (!string.IsNullOrWhiteSpace(view.Table.Subtitle))
        {
            Paragraph subtitle = section.AddParagraph(view.Table.Subtitle);
            subtitle.Format.Font.Italic = true;
        }

        section.AddParagraph($"Отпечатано: {DateTime.Now.ToString("dd.MM.yyyy HH:mm", Bulgarian)}").Format.SpaceAfter = Unit.FromPoint(6);

        Paragraph footer = section.Footers.Primary.AddParagraph();
        footer.Format.Alignment = ParagraphAlignment.Right;
        footer.AddText("Страница ");
        footer.AddPageField();
        footer.AddText(" от ");
        footer.AddNumPagesField();

        double pageWidth = (section.PageSetup.Orientation == Orientation.Landscape ? 29.7 : 21.0) - 2.4;
        double[] weights = view.Table.Columns.Select(c => c.Kind == ReportColumnKind.Text ? 2.0 : 1.0).ToArray();
        double totalWeight = weights.Sum();
        Table table = section.AddTable();
        table.Borders.Width = 0.25;
        table.Borders.Color = Colors.Gray;
        for (int c = 0; c < columnCount; c++)
        {
            Column column = table.AddColumn(Unit.FromCentimeter(pageWidth * weights[c] / totalWeight));
            column.Format.Alignment = view.Table.Columns[c].IsNumeric ? ParagraphAlignment.Right : ParagraphAlignment.Left;
        }

        Row header = table.AddRow();
        header.HeadingFormat = true;
        header.Format.Font.Bold = true;
        header.Shading.Color = new Color(0xDD, 0xE5, 0xF0);
        for (int c = 0; c < columnCount; c++)
        {
            header.Cells[c].AddParagraph(view.Table.Columns[c].Header);
        }

        foreach (ReportViewRow viewRow in view.Rows)
        {
            Row row = table.AddRow();
            if (viewRow.Kind == ReportRowKind.GroupHeader)
            {
                row.Format.Font.Bold = true;
                row.Shading.Color = new Color(0xF0, 0xF3, 0xF8);
                row.Cells[0].MergeRight = columnCount - 1;
                row.Cells[0].AddParagraph(viewRow.Label ?? string.Empty);
                continue;
            }

            if (!viewRow.IsData)
            {
                row.Format.Font.Bold = true;
            }

            for (int c = 0; c < columnCount; c++)
            {
                object? value = viewRow.Values[c];
                string text = c == 0 && value is null && viewRow.Label is not null
                    ? viewRow.Label
                    : ReportFormat.Format(value, view.Table.Columns[c].Kind, Bulgarian);
                row.Cells[c].AddParagraph(text);
            }
        }

        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        renderer.PdfDocument.Save(output, closeStream: false);
    }
}
