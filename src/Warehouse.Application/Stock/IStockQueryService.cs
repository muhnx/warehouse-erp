using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Warehouse.Application.Stock;

/// <summary>Наличности, предложения за изписване, складов картон, партиди, серийни номера и резервации.</summary>
public interface IStockQueryService
{
    Task<IReadOnlyList<StockBalanceDto>> GetBalancesAsync(StockSearch search, CancellationToken cancellationToken = default);

    /// <summary>Предложение FEFO/FIFO. Стока с изтекъл срок се включва само при право за изписването ѝ.</summary>
    Task<AllocationProposalDto> SuggestAllocationAsync(long warehouseId, long productId, decimal quantity, DateOnly documentDate, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StockMovementDto>> GetMovementsAsync(long productId, long? warehouseId, DateOnly? fromDate, DateOnly? toDate, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BatchDto>> GetBatchesAsync(long productId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SerialNumberDto>> GetSerialNumbersAsync(long productId, bool inStockOnly, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReservationDto>> GetReservationsAsync(long? warehouseId, long? productId, bool activeOnly, CancellationToken cancellationToken = default);

    /// <summary>Маркира изтеклите резервации и освобождава количествата им. Връща броя изтекли резервации.</summary>
    Task<int> ExpireReservationsAsync(CancellationToken cancellationToken = default);
}
