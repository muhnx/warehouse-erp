using System.Threading;
using System.Threading.Tasks;

namespace Warehouse.Application.Abstractions;

/// <summary>
/// Създава нов, краткоживеещ контекст за всяка операция.
/// В настолно приложение няма HTTP заявка, която да ограничи живота на DbContext.
/// </summary>
public interface IWarehouseDbContextFactory
{
    Task<IWarehouseDbContext> CreateAsync(CancellationToken cancellationToken = default);
}
