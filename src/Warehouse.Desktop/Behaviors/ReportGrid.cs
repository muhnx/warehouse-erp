using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Warehouse.Application.Reports;

namespace Warehouse.Desktop.Behaviors;

/// <summary>Създава колоните на DataGrid според подредената справка (колоните се знаят едва след изпълнението ѝ).</summary>
public static class ReportGrid
{
    public static readonly DependencyProperty ViewProperty =
        DependencyProperty.RegisterAttached("View", typeof(ReportView), typeof(ReportGrid), new PropertyMetadata(null, OnViewChanged));

    public static ReportView? GetView(DataGrid grid) => (ReportView?)grid.GetValue(ViewProperty);

    public static void SetView(DataGrid grid, ReportView? value) => grid.SetValue(ViewProperty, value);

    private static void OnViewChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid)
        {
            return;
        }

        grid.Columns.Clear();
        if (e.NewValue is not ReportView view)
        {
            grid.ItemsSource = null;
            return;
        }

        Style? numberStyle = grid.TryFindResource("NumberCellStyle") as Style;
        for (int i = 0; i < view.Table.Columns.Count; i++)
        {
            ReportColumn column = view.Table.Columns[i];
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = column.Header,
                Binding = new Binding { Converter = new ReportCellConverter(i, column.Kind), Mode = BindingMode.OneWay },
                ElementStyle = column.IsNumeric ? numberStyle : null,
                Width = column.Kind == ReportColumnKind.Text ? new DataGridLength(1, DataGridLengthUnitType.Star) : DataGridLength.Auto,
                MinWidth = column.Kind == ReportColumnKind.Text ? 120 : 70,
                CanUserSort = false,
            });
        }

        grid.ItemsSource = view.Rows;
    }

    /// <summary>Текст на клетка: стойността по формата на колоната, а в първата колона на групите и сумите – надписът.</summary>
    private sealed class ReportCellConverter : IValueConverter
    {
        private readonly int _index;
        private readonly ReportColumnKind _kind;

        public ReportCellConverter(int index, ReportColumnKind kind)
        {
            _index = index;
            _kind = kind;
        }

        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is not ReportViewRow row)
            {
                return string.Empty;
            }

            if (_index == 0 && row.Values[0] is null && row.Label is not null)
            {
                return row.Label;
            }

            return ReportFormat.Format(row.Values[_index], _kind, culture);
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
    }
}
