using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Warehouse.Desktop.Converters;

/// <summary>Скрива елемента, когато стойността е null или празен текст. С параметър „Invert“ – обратното.</summary>
[ValueConversion(typeof(object), typeof(Visibility))]
public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool hasValue = value is not null && (value is not string text || text.Length > 0);
        if (string.Equals(parameter as string, "Invert", StringComparison.Ordinal))
        {
            hasValue = !hasValue;
        }

        return hasValue ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
