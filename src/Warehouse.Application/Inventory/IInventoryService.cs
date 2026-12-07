using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Warehouse.Application.Inventory;

/// <summary>
/// Инвентаризация: създаване → замразяване на отчетната наличност → преброяване (и повторно) → преглед →
/// одобрение с автоматични коригиращи документи → приключване.
/// </summary>
public interface IInventoryService
{
    Task<long> CreateAsync(InventoryCreateModel model, CancellationToken cancellationToken = default);

    /// <summary>Инвентаризациите в разрешените складове, най-новите първи.</summary>
    Task<IReadOnlyList<InventoryListItemDto>> SearchAsync(long? warehouseId, bool includeFinished, CancellationToken cancellationToken = default);

    Task<InventoryDto> GetAsync(long inventoryId, CancellationToken cancellationToken = default);

    /// <summary>Копира наличната стока в обхвата като отчетни количества и започва броенето.</summary>
    Task FreezeAsync(long inventoryId, long expectedVersion, CancellationToken cancellationToken = default);

    Task RecordCountAsync(long inventoryId, long lineId, decimal quantity, CancellationToken cancellationToken = default);

    /// <summary>Добавя ред за открит при броенето артикул без отчетна наличност и връща идентификатора на реда.</summary>
    Task<long> AddUnexpectedItemAsync(long inventoryId, long productId, long? locationId, long? batchId, long? serialNumberId, CancellationToken cancellationToken = default);

    Task FinishCountingAsync(long inventoryId, long expectedVersion, CancellationToken cancellationToken = default);

    Task RequestRecountAsync(long inventoryId, long expectedVersion, CancellationToken cancellationToken = default);

    Task<InventoryApprovalResult> ApproveAsync(long inventoryId, long expectedVersion, CancellationToken cancellationToken = default);

    Task CancelAsync(long inventoryId, long expectedVersion, string reason, CancellationToken cancellationToken = default);
}
