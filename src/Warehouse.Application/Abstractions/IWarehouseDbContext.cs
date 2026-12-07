using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Domain.Settings;

namespace Warehouse.Application.Abstractions;

/// <summary>
/// Unit of Work за една операция. Реализира се от WarehouseDbContext в Infrastructure.
/// Всеки екземпляр се създава чрез <see cref="IWarehouseDbContextFactory"/> и се освобождава след операцията.
/// </summary>
public interface IWarehouseDbContext : IAsyncDisposable
{
    DbSet<ApplicationSetting> ApplicationSettings { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
