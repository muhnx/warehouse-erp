using System.Windows;

namespace Warehouse.Desktop.Services;

public sealed class MessageBoxDialogService : IDialogService
{
    public void ShowInformation(string message, string title = "Информация") =>
        Show(message, title, MessageBoxImage.Information);

    public void ShowWarning(string message, string title = "Внимание") =>
        Show(message, title, MessageBoxImage.Warning);

    public void ShowError(string message, string title = "Грешка") =>
        Show(message, title, MessageBoxImage.Error);

    public bool Confirm(string message, string title = "Потвърждение")
    {
        Window? owner = GetOwner();
        MessageBoxResult result = owner is null
            ? MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            : MessageBox.Show(owner, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        return result == MessageBoxResult.Yes;
    }

    private static void Show(string message, string title, MessageBoxImage image)
    {
        Window? owner = GetOwner();
        if (owner is null)
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, image);
        }
        else
        {
            MessageBox.Show(owner, message, title, MessageBoxButton.OK, image);
        }
    }

    private static Window? GetOwner()
    {
        Window? main = System.Windows.Application.Current?.MainWindow;
        return main is { IsVisible: true } ? main : null;
    }
}
