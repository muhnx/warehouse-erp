using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;

namespace Warehouse.Infrastructure.Persistence;

/// <summary>Адаптер между <see cref="IDbContextFactory{TContext}"/> на EF Core и абстракцията в Application.</summary>
internal sealed class WarehouseDbContextFactory : IWarehouseDbContextFactory
{
    private readonly IDbContextFactory<WarehouseDbContext> _innerFactory;

    public WarehouseDbContextFactory(IDbContextFactory<WarehouseDbContext> innerFactory)
    {
        _innerFactory = innerFactory ?? throw new ArgumentNullException(nameof(innerFactory));
    }

    public async Task<IWarehouseDbContext> CreateAsync(CancellationToken cancellationToken = default)
    {
        return await _innerFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
    }
}
