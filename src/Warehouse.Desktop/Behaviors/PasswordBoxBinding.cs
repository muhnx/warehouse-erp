using System.Windows;
using System.Windows.Controls;

namespace Warehouse.Desktop.Behaviors;

/// <summary>
/// Позволява PasswordBox да се свърже с ViewModel. Паролата не е DependencyProperty по съображения за сигурност,
/// затова се предава при всяка промяна. Използва се само във формите за вход и смяна на парола.
/// </summary>
/// <remarks>
/// Стойността по подразбиране е <c>null</c>, а не празен низ. Абонаментът за <see cref="PasswordBox.PasswordChanged"/>
/// се прави при първата промяна на свойството. Ако по подразбиране беше празен низ, свързването с празната парола
/// на ViewModel-а не би било промяна, абонаментът нямаше да се направи и въведената парола нямаше да стига до ViewModel-а.
/// </remarks>
public static class PasswordBoxBinding
{
    public static readonly DependencyProperty PasswordProperty = DependencyProperty.RegisterAttached(
        "Password",
        typeof(string),
        typeof(PasswordBoxBinding),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnPasswordChanged));

    private static readonly DependencyProperty IsUpdatingProperty = DependencyProperty.RegisterAttached(
        "IsUpdating", typeof(bool), typeof(PasswordBoxBinding));

    public static string? GetPassword(DependencyObject element) => (string?)element.GetValue(PasswordProperty);

    public static void SetPassword(DependencyObject element, string? value) => element.SetValue(PasswordProperty, value);

    private static void OnPasswordChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not PasswordBox box)
        {
            return;
        }

        box.PasswordChanged -= OnPasswordBoxChanged;
        if (!(bool)box.GetValue(IsUpdatingProperty))
        {
            box.Password = e.NewValue as string ?? string.Empty;
        }

        box.PasswordChanged += OnPasswordBoxChanged;
    }

    private static void OnPasswordBoxChanged(object sender, RoutedEventArgs e)
    {
        var box = (PasswordBox)sender;
        box.SetValue(IsUpdatingProperty, true);
        SetPassword(box, box.Password);
        box.SetValue(IsUpdatingProperty, false);
    }
}
