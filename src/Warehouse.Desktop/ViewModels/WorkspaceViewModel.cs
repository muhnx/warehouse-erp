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
}
