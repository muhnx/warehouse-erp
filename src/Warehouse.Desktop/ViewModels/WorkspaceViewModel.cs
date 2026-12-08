using Warehouse.Application.Reports;
using System.Linq;
using System.IO;
using System.Globalization;
using System;
using System.Threading;
using System.Threading.Tasks;
using Warehouse.Application.Security;
using Warehouse.Desktop.Services;

namespace Warehouse.Desktop.ViewModels;

/// <summary>
/// Базов клас за екрани с операции към базата: показва индикатор по време на работа
/// и предава грешките на централния обработчик.
/// </summary>
public abstract class WorkspaceViewModel : ViewModelBase
{
    protected WorkspaceViewModel(ViewModelServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        Services = services;
    }

    protected ViewModelServices Services { get; }

    /// <summary>Правата на текущия потребител; зареждат се при първото отваряне на екрана.</summary>
    protected UserAccess? Access { get; private set; }

    protected async Task<UserAccess> LoadAccessAsync(CancellationToken cancellationToken)
    {
        Access = await Services.Permissions.GetAccessAsync(cancellationToken).ConfigureAwait(true);
        return Access;
    }

    protected bool Can(string permissionCode) => Access?.Has(permissionCode) == true;

    /// <summary>Изпълнява операция с индикатор. Връща false, ако е възникнала грешка (вече показана на потребителя).</summary>
    protected async Task<bool> RunAsync(Func<CancellationToken, Task> action, string operation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        IsBusy = true;
        try
        {
            await action(cancellationToken).ConfigureAwait(true);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            Services.Errors.Handle(ex, operation);
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Пита за файл и записва справката или списъка в избрания формат.</summary>
    protected async Task ExportViewAsync(ReportView view, ExportFormat format)
    {
        ArgumentNullException.ThrowIfNull(view);
        string fileName = SafeFileName(view.Table.Title) + "_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm", CultureInfo.InvariantCulture) + ExportFormats.Extension(format);
        string? path = Services.Dialogs.SaveFile("Експорт", ExportFormats.DialogFilter(format), fileName);
        if (path is null)
        {
            return;
        }

        if (await RunAsync(async ct =>
            {
                await using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
                await Services.Export.ExportAsync(view, format, stream, ct).ConfigureAwait(true);
            }, "Експорт").ConfigureAwait(true))
        {
            Services.Dialogs.ShowInformation($"Файлът е записан:\n{path}");
        }
    }

    /// <summary>Печат на справката или списъка; грешките на принтера се показват на потребителя.</summary>
    protected void PrintView(ReportView view)
    {
        try
        {
            Services.Printer.Print(view);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Printing.PrintSystemException)
        {
            Services.Errors.Handle(ex, "Печат");
        }
    }

    private static string SafeFileName(string title)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        string clean = new string(title.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return clean.Length == 0 ? "export" : clean;
    }
}
