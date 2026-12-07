using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Domain.Common;

namespace Warehouse.Application.Common;

internal static class DbContextExtensions
{
    /// <summary>Записва и превръща конфликта на версии в съобщение за потребителя.</summary>
    public static async Task SaveWithConcurrencyAsync(this IWarehouseDbContext context, CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException(ConcurrencyConflictException.DefaultMessage, ex);
        }
    }

    /// <summary>
    /// Задава версията, която потребителят е видял при зареждането. Ако записът междувременно е променен,
    /// SaveChanges ще хвърли конфликт вместо тихо да презапише чуждата промяна.
    /// </summary>
    public static void ExpectVersion<T>(this IWarehouseDbContext context, T entity, long expectedVersion)
        where T : class, IVersioned
    {
        if (entity.Version != expectedVersion)
        {
            throw new ConcurrencyConflictException();
        }

        context.Entry(entity).Property(nameof(IVersioned.Version)).OriginalValue = expectedVersion;
    }

    /// <summary>
    /// Отбелязва промяна в агрегата, когато се променят само дъщерните му редове. Обектът се маркира като променен
    /// и при същото време на промяна, за да се увеличи версията му и паралелните редакции да се засекат.
    /// </summary>
    public static void MarkChanged<T>(this IWarehouseDbContext context, T entity, DateTime atUtc, long? userId)
        where T : class, IAuditable
    {
        entity.MarkModified(atUtc, userId);
        var entry = context.Entry(entity);
        if (entry.State == EntityState.Unchanged)
        {
            entry.State = EntityState.Modified;
        }
    }

    public static T OrNotFound<T>(this T? entity, string message)
        where T : class =>
        entity ?? throw new DomainException(message);
}
