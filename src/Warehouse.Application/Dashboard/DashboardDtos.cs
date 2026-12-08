using System;
using System.Collections.Generic;
using Warehouse.Domain.Enums;

namespace Warehouse.Application.Dashboard;

/// <summary>Показателите на началния екран. Стойностите са null без право за себестойност.</summary>
public sealed record DashboardDto(
    int ActiveProducts,
    decimal? StockValue,
    int ProductsBelowMinimum,
    int ProductsWithoutStock,
    int ExpiringBatches,
    int ExpiredBatches,
    int OpenDocuments,
    int MovementsToday,
    IReadOnlyList<RecentDocumentDto> RecentDocuments,
    IReadOnlyList<ProductActivityDto> TopMovedProducts,
    IReadOnlyList<ProductActivityDto> SlowMovingProducts,
    int ExpiryWarningDays,
    int SlowMovingDays);

public sealed record RecentDocumentDto(long Id, string? Number, string TypeName, DateOnly DocumentDate, DocumentStatus Status, DateTime? PostedAtUtc);

/// <summary>Артикул в класация: количество (движено или налично) и дата на последното движение.</summary>
public sealed record ProductActivityDto(long ProductId, string Code, string Name, decimal Quantity, DateTime? LastMovementUtc);
