using Warehouse.Application.Preferences;
using Warehouse.Application.Reports;
using Warehouse.Application.Security;

namespace Warehouse.Desktop.Services;

/// <summary>Общите услуги, нужни на всеки екран: грешки, съобщения, диалогови прозорци, права, настройки на изгледа, експорт и печат.</summary>
public sealed class ViewModelServices
{
    public ViewModelServices(
        IErrorHandler errors,
        IDialogService dialogs,
        IWindowService windows,
        IPermissionService permissions,
        IUserPreferenceService preferences,
        IExportService export,
        IReportPrinter printer)
    {
        Errors = errors;
        Dialogs = dialogs;
        Windows = windows;
        Permissions = permissions;
        Preferences = preferences;
        Export = export;
        Printer = printer;
    }

    public IErrorHandler Errors { get; }

    public IDialogService Dialogs { get; }

    public IWindowService Windows { get; }

    public IPermissionService Permissions { get; }

    /// <summary>Запазени филтри и видими колони на потребителя.</summary>
    public IUserPreferenceService Preferences { get; }

    public IExportService Export { get; }

    public IReportPrinter Printer { get; }

    /// <summary>Пита за задължителен текст (причина). Връща null при отказ.</summary>
    public string? AskText(string title, string message)
    {
        var prompt = new ViewModels.PromptViewModel(this, title, message);
        return Windows.ShowDialog(prompt) ? prompt.Text.Trim() : null;
    }
}
