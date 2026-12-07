using System;
using System.Collections.Generic;
using System.Linq;
using Warehouse.Domain.Common;

namespace Warehouse.Domain.Stock;

/// <summary>Наличност, от която може да се изпише.</summary>
public sealed record AllocationCandidate(
    StockKey Key,
    decimal AvailableQuantity,
    DateOnly? ExpiryDate,
    DateTime? BatchReceivedAtUtc,
    string? LocationCode);

/// <summary>Количество, предложено от конкретна наличност.</summary>
public sealed record StockAllocation(StockKey Key, decimal Quantity, DateOnly? ExpiryDate);

/// <summary>Резултат от разпределението; <see cref="Shortage"/> е количеството, за което няма наличност.</summary>
public sealed record AllocationResult(IReadOnlyList<StockAllocation> Allocations, decimal Shortage)
{
    public bool IsComplete => Shortage == 0;
}

/// <summary>
/// Предложение откъде да се изпише (правило П07): FEFO – първо най-ранният срок на годност – за стоки със срок,
/// FIFO – първо най-старата партида – за останалите. Стока с изтекъл срок се предлага само при изрично разрешение.
/// </summary>
public static class StockAllocator
{
    public static AllocationResult Allocate(
        IEnumerable<AllocationCandidate> candidates,
        decimal quantity,
        DateOnly today,
        bool tracksExpiry,
        bool includeExpired)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        Guard.Positive(quantity, "Количество");

        IEnumerable<AllocationCandidate> usable = candidates
            .Where(c => c.AvailableQuantity > 0)
            .Where(c => includeExpired || c.ExpiryDate is not DateOnly expiry || expiry >= today);

        IOrderedEnumerable<AllocationCandidate> ordered = tracksExpiry
            ? usable.OrderBy(c => c.ExpiryDate ?? DateOnly.MaxValue).ThenBy(c => c.BatchReceivedAtUtc ?? DateTime.MaxValue)
            : usable.OrderBy(c => c.BatchReceivedAtUtc ?? DateTime.MinValue);

        var allocations = new List<StockAllocation>();
        decimal remaining = quantity;
        foreach (AllocationCandidate candidate in ordered.ThenBy(c => c.LocationCode ?? string.Empty, StringComparer.Ordinal))
        {
            if (remaining == 0)
            {
                break;
            }

            decimal taken = Math.Min(candidate.AvailableQuantity, remaining);
            allocations.Add(new StockAllocation(candidate.Key, taken, candidate.ExpiryDate));
            remaining -= taken;
        }

        return new AllocationResult(allocations, remaining);
    }
}
