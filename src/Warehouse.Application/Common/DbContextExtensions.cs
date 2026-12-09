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
    /// Записва изтриване. Ако базата го откаже, защото записът все пак се използва от друга таблица
    /// (външен ключ с ограничение RESTRICT), се показва разбираемо съобщение вместо техническа грешка.
    /// </summary>
    public static async Task SaveDeletionAsync(this IWarehouseDbContext context, string inUseMessage, CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (IsForeignKeyViolation(ex))
        {
            throw new DomainException(inUseMessage, ex);
        }
    }

    /// <summary>SQLite съобщава за нарушен външен ключ с текста „FOREIGN KEY constraint failed“.</summary>
    internal static bool IsForeignKeyViolation(DbUpdateException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current.Message.Contains("FOREIGN KEY constraint failed", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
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
