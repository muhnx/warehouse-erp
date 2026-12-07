using System.Windows;

namespace Warehouse.Desktop.Presentation;

/// <summary>
/// Пренася DataContext до елементи извън визуалното дърво (например колони на DataGrid),
/// за да може видимостта им да се обвърже със свойство на ViewModel-а.
/// </summary>
public sealed class BindingProxy : Freezable
{
    public static readonly DependencyProperty DataProperty =
        DependencyProperty.Register(nameof(Data), typeof(object), typeof(BindingProxy), new PropertyMetadata(null));

    public object? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    protected override Freezable CreateInstanceCore() => new BindingProxy();
}
