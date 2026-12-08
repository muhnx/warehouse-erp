using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Warehouse.Application.Reports;

namespace Warehouse.Desktop.Services;

/// <summary>Печат на справка или списък към всеки инсталиран принтер чрез стандартния WPF механизъм (FlowDocument).</summary>
public interface IReportPrinter
{
    /// <summary>Показва диалога за печат. Връща false, ако потребителят се откаже.</summary>
    bool Print(ReportView view);
}

public sealed class ReportPrinter : IReportPrinter
{
    private static readonly Brush HeaderBackground = new SolidColorBrush(Color.FromRgb(0xDD, 0xE5, 0xF0));
    private static readonly Brush GroupBackground = new SolidColorBrush(Color.FromRgb(0xF0, 0xF3, 0xF8));

    static ReportPrinter()
    {
        HeaderBackground.Freeze();
        GroupBackground.Freeze();
    }

    public bool Print(ReportView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var dialog = new PrintDialog();
        if (view.Table.Columns.Count > 6)
        {
            dialog.PrintTicket.PageOrientation = System.Printing.PageOrientation.Landscape;
        }

        if (dialog.ShowDialog() != true)
        {
            return false;
        }

        FlowDocument document = Build(view, dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
        IDocumentPaginatorSource source = document;
        dialog.PrintDocument(source.DocumentPaginator, view.Table.Title);
        return true;
    }

    private static FlowDocument Build(ReportView view, double width, double height)
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        var document = new FlowDocument
        {
            PageWidth = width,
            PageHeight = height,
            PagePadding = new Thickness(40),
            ColumnWidth = double.PositiveInfinity,
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = view.Table.Columns.Count > 9 ? 9 : 10,
        };

        document.Blocks.Add(new Paragraph(new Bold(new Run(view.Table.Title))) { FontSize = 16, Margin = new Thickness(0, 0, 0, 4) });
        if (!string.IsNullOrWhiteSpace(view.Table.Subtitle))
        {
            document.Blocks.Add(new Paragraph(new Italic(new Run(view.Table.Subtitle))) { Margin = new Thickness(0, 0, 0, 2) });
        }

        document.Blocks.Add(new Paragraph(new Run("Отпечатано: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm", culture))) { Margin = new Thickness(0, 0, 0, 8) });

        var table = new Table { CellSpacing = 0, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5) };
        foreach (ReportColumn column in view.Table.Columns)
        {
            table.Columns.Add(new TableColumn { Width = new GridLength(column.Kind == ReportColumnKind.Text ? 2 : 1, GridUnitType.Star) });
        }

        var header = new TableRowGroup();
        var headerRow = new TableRow { Background = HeaderBackground, FontWeight = FontWeights.SemiBold };
        foreach (ReportColumn column in view.Table.Columns)
        {
            headerRow.Cells.Add(Cell(column.Header, column.IsNumeric));
        }

        header.Rows.Add(headerRow);
        table.RowGroups.Add(header);

        var body = new TableRowGroup();
        foreach (ReportViewRow row in view.Rows)
        {
            var tableRow = new TableRow();
            if (row.Kind == ReportRowKind.GroupHeader)
            {
                tableRow.Background = GroupBackground;
                tableRow.FontWeight = FontWeights.SemiBold;
                tableRow.Cells.Add(new TableCell(new Paragraph(new Run(row.Label))) { ColumnSpan = view.Table.Columns.Count, Padding = new Thickness(3) });
                body.Rows.Add(tableRow);
                continue;
            }

            if (!row.IsData)
            {
                tableRow.FontWeight = FontWeights.SemiBold;
            }

            for (int i = 0; i < view.Table.Columns.Count; i++)
            {
                ReportColumn column = view.Table.Columns[i];
                string text = i == 0 && row.Values[i] is null && row.Label is not null ? row.Label : ReportFormat.Format(row.Values[i], column.Kind, culture);
                tableRow.Cells.Add(Cell(text, column.IsNumeric));
            }

            body.Rows.Add(tableRow);
        }

        table.RowGroups.Add(body);
        document.Blocks.Add(table);
        document.Blocks.Add(new Paragraph(new Run($"Редове: {view.DataRowCount.ToString("N0", culture)}")) { Margin = new Thickness(0, 6, 0, 0) });
        return document;
    }

    private static TableCell Cell(string text, bool alignRight) =>
        new(new Paragraph(new Run(text)) { TextAlignment = alignRight ? TextAlignment.Right : TextAlignment.Left, Margin = new Thickness(0) })
        {
            Padding = new Thickness(3, 1, 3, 1),
            BorderBrush = Brushes.LightGray,
            BorderThickness = new Thickness(0, 0, 0.5, 0.5),
        };
}
