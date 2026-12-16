using System.Windows;

namespace Warehouse.Desktop.Behaviors;

/// <summary>
/// Сив текст-подсказка в празно текстово поле, например „Автоматично: ART-00012“.
/// Показва се от шаблона на полето (Styles.xaml), докато в полето няма въведен текст.
/// </summary>
public static class Placeholder
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(Placeholder), new PropertyMetadata(string.Empty));

    public static string GetText(DependencyObject element) => (string)element.GetValue(TextProperty);

    public static void SetText(DependencyObject element, string value) => element.SetValue(TextProperty, value);
}
