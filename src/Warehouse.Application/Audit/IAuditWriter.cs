using System.Threading;
using System.Threading.Tasks;
using Warehouse.Application.Abstractions;

namespace Warehouse.Application.Audit;

/// <summary>
/// Добавя запис в журнала в същия контекст, така че записът се съхранява в транзакцията на операцията:
/// или и двете се запазват, или нито едно.
/// </summary>
public interface IAuditWriter
{
    Task AddAsync(
        IWarehouseDbContext context,
        string action,
        string entityType,
        string? entityId,
        object? oldValues = null,
        object? newValues = null,
        string? reason = null,
        CancellationToken cancellationToken = default);
}
