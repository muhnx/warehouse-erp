using System.Threading;
using System.Threading.Tasks;

namespace Warehouse.Desktop.Navigation;

/// <summary>ViewModel, който зарежда данни асинхронно след навигиране към него.</summary>
public interface ILoadable
{
    Task LoadAsync(CancellationToken cancellationToken);
}
