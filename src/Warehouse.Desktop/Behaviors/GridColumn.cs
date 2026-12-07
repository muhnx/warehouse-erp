using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Warehouse.Desktop.Presentation;

namespace Warehouse.Desktop.Behaviors;

/// <summary>
/// Свързва колоните на DataGrid с колоните на ViewModel-а по ключ: заглавие и видимост (избор на колони),
/// и групиране на редовете по избрано свойство. Само визуално поведение – данните остават във ViewModel-а.
/// </summary>
public static class GridColumn
{
    public static readonly DependencyProperty KeyProperty =
        DependencyProperty.RegisterAttached("Key", typeof(string), typeof(GridColumn), new PropertyMetadata(null));

    public static readonly DependencyProperty ColumnsProperty =
        DependencyProperty.RegisterAttached("Columns", typeof(IEnumerable<ListColumn>), typeof(GridColumn), new PropertyMetadata(null, OnColumnsChanged));

    public static readonly DependencyProperty GroupByProperty =
        DependencyProperty.RegisterAttached("GroupBy", typeof(string), typeof(GridColumn), new PropertyMetadata(null, OnGroupByChanged));

    public static string? GetKey(DataGridColumn column) => (string?)column.GetValue(KeyProperty);

    public static void SetKey(DataGridColumn column, string? value) => column.SetValue(KeyProperty, value);

    public static IEnumerable<ListColumn>? GetColumns(DataGrid grid) => (IEnumerable<ListColumn>?)grid.GetValue(ColumnsProperty);

    public static void SetColumns(DataGrid grid, IEnumerable<ListColumn>? value) => grid.SetValue(ColumnsProperty, value);

    public static string? GetGroupBy(DataGrid grid) => (string?)grid.GetValue(GroupByProperty);

    public static void SetGroupBy(DataGrid grid, string? value) => grid.SetValue(GroupByProperty, value);

    private static void OnColumnsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid || e.NewValue is not IEnumerable<ListColumn> columns)
        {
            return;
        }

        Dictionary<string, ListColumn> byKey = columns.ToDictionary(c => c.Key);
        foreach (DataGridColumn column in grid.Columns)
        {
            if (GetKey(column) is { } key && byKey.TryGetValue(key, out ListColumn? option))
            {
                column.Header = option.Header;
                BindingOperations.SetBinding(column, DataGridColumn.VisibilityProperty, new Binding(nameof(ListColumn.IsVisible))
                {
                    Source = option,
                    Converter = new BooleanToVisibilityConverter(),
                });
            }
        }
    }

    private static void OnGroupByChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid)
        {
            return;
        }

        if (grid.IsLoaded)
        {
            ApplyGrouping(grid);
        }
        else
        {
            grid.Loaded -= OnGridLoaded;
            grid.Loaded += OnGridLoaded;
        }
    }

    private static void OnGridLoaded(object sender, RoutedEventArgs e)
    {
        var grid = (DataGrid)sender;
        grid.Loaded -= OnGridLoaded;
        ApplyGrouping(grid);
    }

    private static void ApplyGrouping(DataGrid grid)
    {
        if (grid.ItemsSource is null)
        {
            return;
        }

        ICollectionView view = CollectionViewSource.GetDefaultView(grid.ItemsSource);
        view.GroupDescriptions.Clear();
        if (GetGroupBy(grid) is { Length: > 0 } path)
        {
            view.GroupDescriptions.Add(new PropertyGroupDescription(path));
            if (grid.GroupStyle.Count == 0 && grid.TryFindResource("ListGroupStyle") is GroupStyle style)
            {
                grid.GroupStyle.Add(style);
            }
        }
    }
}
