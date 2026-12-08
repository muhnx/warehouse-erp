namespace Warehouse.Desktop.Services;

/// <summary>Диалогови съобщения. ViewModel класовете не използват MessageBox директно.</summary>
public interface IDialogService
{
    void ShowInformation(string message, string title = "Информация");

    void ShowWarning(string message, string title = "Внимание");

    void ShowError(string message, string title = "Грешка");

    /// <summary>Потвърждение за рискова операция. Бутонът по подразбиране е „Не“.</summary>
    bool Confirm(string message, string title = "Потвърждение");

    /// <summary>Избор на файл за отваряне. Връща пълния път или null при отказ.</summary>
    string? OpenFile(string title, string filter);

    /// <summary>Избор на файл за запис. Пита при презаписване. Връща пълния път или null при отказ.</summary>
    string? SaveFile(string title, string filter, string defaultFileName);

    /// <summary>Избор на папка. Връща пълния път или null при отказ.</summary>
    string? SelectFolder(string title, string? initialFolder);
}
