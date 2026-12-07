using System.Threading;
using System.Threading.Tasks;

namespace Warehouse.Application.Dashboard;

/// <summary>Данни за началния екран в рамките на разрешените за потребителя складове.</summary>
public interface IDashboardService
{
    Task<DashboardDto> GetAsync(CancellationToken cancellationToken = default);
}
