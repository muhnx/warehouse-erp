using Warehouse.Application.Security;

namespace Warehouse.Desktop.Services;

/// <summary>Общите услуги, нужни на всеки екран: грешки, съобщения, диалогови прозорци и права.</summary>
public sealed class ViewModelServices
{
    public ViewModelServices(IErrorHandler errors, IDialogService dialogs, IWindowService windows, IPermissionService permissions)
    {
        Errors = errors;
        Dialogs = dialogs;
        Windows = windows;
        Permissions = permissions;
    }

    public IErrorHandler Errors { get; }

    public IDialogService Dialogs { get; }

    public IWindowService Windows { get; }

    public IPermissionService Permissions { get; }

    /// <summary>Пита за задължителен текст (причина). Връща null при отказ.</summary>
    public string? AskText(string title, string message)
    {
        var prompt = new ViewModels.PromptViewModel(this, title, message);
        return Windows.ShowDialog(prompt) ? prompt.Text.Trim() : null;
    }
}
