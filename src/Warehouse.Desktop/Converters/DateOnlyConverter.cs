using System;
using System.Globalization;
using System.Windows.Data;

namespace Warehouse.Desktop.Converters;

/// <summary>Връзка между <see cref="DateOnly"/> във ViewModel и <see cref="DateTime"/> в DatePicker.</summary>
public sealed class DateOnlyConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not DateOnly date)
        {
            return null;
        }

        return targetType == typeof(string) ? date.ToString("dd.MM.yyyy", culture) : date.ToDateTime(TimeOnly.MinValue);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DateTime dateTime ? DateOnly.FromDateTime(dateTime) : null;
}
