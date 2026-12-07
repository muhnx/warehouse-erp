using System.Threading;
using System.Threading.Tasks;

namespace Warehouse.Application.Security;

/// <summary>Проверка на правата във всяка операция (решение А12), независимо какво показва интерфейсът.</summary>
public interface IPermissionService
{
    Task<UserAccess> GetAccessAsync(CancellationToken cancellationToken = default);

    /// <summary>Хвърля AccessDeniedException, ако потребителят няма правото.</summary>
    Task<UserAccess> EnsureAsync(string permissionCode, CancellationToken cancellationToken = default);

    /// <summary>Хвърля AccessDeniedException, ако потребителят няма достъп до склада.</summary>
    Task EnsureWarehouseAsync(long warehouseId, CancellationToken cancellationToken = default);

    /// <summary>Изчиства кеша след промяна на роли, права или складове.</summary>
    void Invalidate();
}
