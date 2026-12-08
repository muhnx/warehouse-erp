using System;
using System.Globalization;
using System.Windows.Data;
using Warehouse.Desktop.Presentation;

namespace Warehouse.Desktop.Converters;

/// <summary>Показва изброими типове и логически стойности с наименованията им на български.</summary>
[ValueConversion(typeof(object), typeof(string))]
public sealed class DisplayNameConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => DisplayNames.Of(value);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
