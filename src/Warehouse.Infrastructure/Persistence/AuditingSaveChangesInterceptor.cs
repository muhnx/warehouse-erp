using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Warehouse.Application.Abstractions;
using Warehouse.Domain.Common;

namespace Warehouse.Infrastructure.Persistence;

/// <summary>
/// Попълва одитните полета и увеличава версията при всяка промяна. Старата версия остава
/// в условието WHERE на UPDATE, така че паралелна промяна завършва с DbUpdateConcurrencyException.
/// </summary>
internal sealed class AuditingSaveChangesInterceptor : SaveChangesInterceptor
{
    private readonly TimeProvider _timeProvider;
    private readonly ICurrentUserContext? _currentUser;

    public AuditingSaveChangesInterceptor(TimeProvider timeProvider, ICurrentUserContext? currentUser)
    {
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _currentUser = currentUser;
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Apply(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Apply(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Apply(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        long? userId = _currentUser?.UserId;

        foreach (EntityEntry entry in context.ChangeTracker.Entries())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    if (entry.Entity is AuditableEntity added && added.CreatedAtUtc == default)
                    {
                        added.MarkCreated(nowUtc, userId);
                    }

                    if (entry.Entity is IVersioned)
                    {
                        PropertyEntry version = entry.Property(nameof(IVersioned.Version));
                        if ((long)version.CurrentValue! < 1)
                        {
                            version.CurrentValue = 1L;
                        }
                    }

                    break;

                case EntityState.Modified:
                    if (entry.Entity is AuditableEntity modified)
                    {
                        modified.MarkModified(nowUtc, userId);
                    }

                    if (entry.Entity is IVersioned)
                    {
                        PropertyEntry version = entry.Property(nameof(IVersioned.Version));
                        version.CurrentValue = (long)version.OriginalValue! + 1;
                    }

                    break;
            }
        }
    }
}
