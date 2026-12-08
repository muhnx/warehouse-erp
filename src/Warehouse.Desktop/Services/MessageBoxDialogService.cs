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

    public string? OpenFile(string title, string filter)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = title,
            Filter = filter,
            CheckFileExists = true,
            Multiselect = false,
        };
        return dialog.ShowDialog(GetOwner()) == true ? dialog.FileName : null;
    }

    public string? SelectFolder(string title, string? initialFolder)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = title,
            Multiselect = false,
        };
        if (!string.IsNullOrWhiteSpace(initialFolder) && System.IO.Directory.Exists(initialFolder))
        {
            dialog.InitialDirectory = initialFolder;
        }

        return dialog.ShowDialog(GetOwner()) == true ? dialog.FolderName : null;
    }

    public string? SaveFile(string title, string filter, string defaultFileName)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = title,
            Filter = filter,
            FileName = defaultFileName,
            OverwritePrompt = true,
            AddExtension = true,
        };
        return dialog.ShowDialog(GetOwner()) == true ? dialog.FileName : null;
    }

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
        System.Windows.Application? application = System.Windows.Application.Current;
        if (application is null)
        {
            return null;
        }

        foreach (Window window in application.Windows)
        {
            if (window.IsActive && window.IsVisible)
            {
                return window;
            }
        }

        return application.MainWindow is { IsVisible: true } main ? main : null;
    }
}
