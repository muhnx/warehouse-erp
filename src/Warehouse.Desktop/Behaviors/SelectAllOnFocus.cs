using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Warehouse.Desktop.Behaviors;

/// <summary>Маркира текста при фокус – удобно за полета за количество и за баркод скенер.</summary>
public static class SelectAllOnFocus
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(SelectAllOnFocus), new PropertyMetadata(false, OnChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box)
        {
            return;
        }

        if ((bool)e.NewValue)
        {
            box.GotKeyboardFocus += OnGotFocus;
            box.PreviewMouseLeftButtonDown += OnMouseDown;
        }
        else
        {
            box.GotKeyboardFocus -= OnGotFocus;
            box.PreviewMouseLeftButtonDown -= OnMouseDown;
        }
    }

    private static void OnGotFocus(object sender, KeyboardFocusChangedEventArgs e) => ((TextBox)sender).SelectAll();

    private static void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        var box = (TextBox)sender;
        if (!box.IsKeyboardFocusWithin)
        {
            box.Focus();
            e.Handled = true;
        }
    }
}
