using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using Warehouse.Application.Labels;

namespace Warehouse.Desktop.Services;

/// <summary>Печат на етикети: всеки етикет се изчертава във FixedDocument – по един на страница или в мрежа върху лист A4.</summary>
public interface ILabelPrinter
{
    /// <summary>Създава документа за печат (използва се и за преглед).</summary>
    FixedDocument BuildDocument(LabelSheet sheet);

    /// <summary>Показва диалога за печат и печата. Връща false, ако потребителят откаже.</summary>
    bool Print(LabelSheet sheet, string title);
}

public sealed class LabelPrinter : ILabelPrinter
{
    private const double DipPerMm = 96d / 25.4d;
    private const double DipPerPoint = 96d / 72d;
    private const double A4WidthMm = 210d;
    private const double A4HeightMm = 297d;

    public FixedDocument BuildDocument(LabelSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        LabelTemplateDto template = sheet.Template;
        LabelLayout layout = template.Layout;
        double labelWidth = (double)template.WidthMm * DipPerMm;
        double labelHeight = (double)template.HeightMm * DipPerMm;
        double pageWidth = layout.UsesSheet ? A4WidthMm * DipPerMm : labelWidth;
        double pageHeight = layout.UsesSheet ? A4HeightMm * DipPerMm : labelHeight;
        int perPage = layout.UsesSheet ? layout.SheetColumns * layout.SheetRows : 1;
        double margin = layout.UsesSheet ? (double)layout.SheetMarginMm * DipPerMm : 0d;

        var document = new FixedDocument();
        document.DocumentPaginator.PageSize = new Size(pageWidth, pageHeight);
        FixedPage? page = null;
        for (int i = 0; i < sheet.Labels.Count; i++)
        {
            int slot = i % perPage;
            if (slot == 0)
            {
                page = new FixedPage { Width = pageWidth, Height = pageHeight, Background = Brushes.White };
                var content = new PageContent();
                ((IAddChild)content).AddChild(page);
                document.Pages.Add(content);
            }

            Border label = BuildLabel(sheet.Labels[i], layout, labelWidth, labelHeight);
            if (layout.UsesSheet)
            {
                FixedPage.SetLeft(label, margin + ((slot % layout.SheetColumns) * labelWidth));
                FixedPage.SetTop(label, margin + ((slot / layout.SheetColumns) * labelHeight));
            }

            page!.Children.Add(label);
        }

        return document;
    }

    public bool Print(LabelSheet sheet, string title)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var dialog = new PrintDialog();
        if (!sheet.Template.Layout.UsesSheet)
        {
            // При принтер за етикети размерът на страницата е размерът на етикета.
            dialog.PrintTicket.PageMediaSize = new System.Printing.PageMediaSize(
                (double)sheet.Template.WidthMm * DipPerMm, (double)sheet.Template.HeightMm * DipPerMm);
        }

        if (dialog.ShowDialog() != true)
        {
            return false;
        }

        FixedDocument document = BuildDocument(sheet);
        dialog.PrintDocument(document.DocumentPaginator, title);
        return true;
    }

    private static Border BuildLabel(LabelData data, LabelLayout layout, double width, double height)
    {
        double nameSize = (double)layout.FontSize * DipPerPoint;
        double smallSize = nameSize * 0.8;
        var grid = new Grid { ClipToBounds = true, Background = Brushes.White };
        var border = new Border
        {
            Width = width,
            Height = height,
            Padding = new Thickness(1.5 * DipPerMm),
            Child = grid,
        };
        TextOptions.SetTextFormattingMode(border, TextFormattingMode.Display);
        // Редове: наименование, код и цена, партида и срок, баркод (заема остатъка), текст под баркода.
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        if (layout.ShowName)
        {
            AddText(grid, 0, data.ProductName, nameSize, FontWeights.SemiBold, maxLines: 2);
        }

        var codeLine = new DockPanel { LastChildFill = true };
        if (data.PriceText is not null)
        {
            var price = Text(data.PriceText, nameSize * 1.25, FontWeights.Bold);
            DockPanel.SetDock(price, Dock.Right);
            codeLine.Children.Add(price);
        }

        codeLine.Children.Add(Text(layout.ShowCode ? data.ProductCode : string.Empty, smallSize, FontWeights.Normal));
        Grid.SetRow(codeLine, 1);
        grid.Children.Add(codeLine);

        string tracking = string.Join("   ", new[]
        {
            data.BatchNumber is null ? null : "Партида: " + data.BatchNumber,
            data.ExpiryDate is DateOnly expiry ? "Годен до: " + expiry.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : null,
        }.Where(s => s is not null));
        if (tracking.Length > 0)
        {
            AddText(grid, 2, tracking, smallSize, FontWeights.Normal, maxLines: 1);
        }

        if (data.Barcode is { } barcode)
        {
            var bars = new Path
            {
                Data = BuildBarsGeometry(barcode),
                Fill = Brushes.Black,
                Stretch = Stretch.Fill,
                SnapsToDevicePixels = true,
                Margin = new Thickness(2 * DipPerMm, 1, 2 * DipPerMm, 0),
                MinHeight = 4 * DipPerMm,
            };
            Grid.SetRow(bars, 3);
            grid.Children.Add(bars);
            var caption = Text(barcode.Text, smallSize, FontWeights.Normal);
            caption.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetRow(caption, 4);
            grid.Children.Add(caption);
        }
        else if (data.BarcodeError is not null)
        {
            AddText(grid, 3, "Без баркод: " + data.BarcodeError, smallSize * 0.8, FontWeights.Normal, maxLines: 3);
        }

        border.Measure(new Size(width, height));
        border.Arrange(new Rect(0, 0, width, height));
        return border;
    }

    /// <summary>Чертите като правоъгълници; съседните черни модули се сливат в една черта.</summary>
    private static StreamGeometry BuildBarsGeometry(BarcodePattern barcode)
    {
        var geometry = new StreamGeometry();
        using (StreamGeometryContext context = geometry.Open())
        {
            int i = 0;
            while (i < barcode.Modules.Count)
            {
                if (!barcode.Modules[i])
                {
                    i++;
                    continue;
                }

                int start = i;
                while (i < barcode.Modules.Count && barcode.Modules[i])
                {
                    i++;
                }

                context.BeginFigure(new Point(start, 0), isFilled: true, isClosed: true);
                context.PolyLineTo(new[] { new Point(i, 0), new Point(i, 1), new Point(start, 1) }, isStroked: false, isSmoothJoin: false);
            }
        }

        geometry.Freeze();
        return geometry;
    }

    private static void AddText(Grid grid, int row, string text, double size, FontWeight weight, int maxLines)
    {
        TextBlock block = Text(text, size, weight);
        block.TextWrapping = maxLines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap;
        block.MaxHeight = size * 1.3 * maxLines;
        Grid.SetRow(block, row);
        grid.Children.Add(block);
    }

    private static TextBlock Text(string text, double size, FontWeight weight) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = weight,
        FontFamily = new FontFamily("Segoe UI"),
        Foreground = Brushes.Black,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };
}
