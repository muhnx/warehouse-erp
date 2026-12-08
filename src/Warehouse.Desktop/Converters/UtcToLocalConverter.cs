using System;
using System.Globalization;
using System.Windows.Data;

namespace Warehouse.Desktop.Converters;

/// <summary>Показва дата и час от UTC в местно време („dd.MM.yyyy HH:mm“).</summary>
[ValueConversion(typeof(DateTime), typeof(string))]
public sealed class UtcToLocalConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not DateTime utc)
        {
            return string.Empty;
        }

        DateTime local = DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
        return local.ToString(parameter as string ?? "dd.MM.yyyy HH:mm", culture);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
