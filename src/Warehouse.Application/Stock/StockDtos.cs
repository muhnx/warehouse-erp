using System;
using System.Collections.Generic;
using Warehouse.Domain.Enums;

namespace Warehouse.Application.Stock;

public sealed record StockSearch
{
    public long? WarehouseId { get; init; }

    public long? ProductId { get; init; }

    public long? LocationId { get; init; }

    public long? BatchId { get; init; }

    public StockStatus? Status { get; init; }

    public bool IncludeZero { get; init; }
}

/// <summary>Ред наличност. Стойността е null без право за себестойност.</summary>
public sealed record StockBalanceDto(
    long WarehouseId,
    string WarehouseName,
    long? LocationId,
    string? LocationCode,
    long ProductId,
    string ProductCode,
    string ProductName,
    long? BatchId,
    string? BatchNumber,
    DateOnly? ExpiryDate,
    long? SerialNumberId,
    string? Serial,
    StockStatus Status,
    decimal Quantity,
    decimal ReservedQuantity,
    decimal AvailableQuantity,
    decimal? TotalCost);

/// <summary>Предложение откъде да се изпише (FEFO/FIFO).</summary>
public sealed record AllocationSuggestionDto(
    long? LocationId,
    string? LocationCode,
    long? BatchId,
    string? BatchNumber,
    DateOnly? ExpiryDate,
    long? SerialNumberId,
    string? Serial,
    decimal Quantity);

public sealed record AllocationProposalDto(IReadOnlyList<AllocationSuggestionDto> Suggestions, decimal Shortage);

/// <summary>Ред от складовия картон. Стойностите са null без право за себестойност.</summary>
public sealed record StockMovementDto(
    long Id,
    DateTime MovementDateUtc,
    DateOnly DocumentDate,
    long DocumentId,
    string? DocumentNumber,
    DocumentType DocumentType,
    long WarehouseId,
    string? LocationCode,
    string? BatchNumber,
    string? Serial,
    StockStatus Status,
    MovementDirection Direction,
    decimal Quantity,
    decimal? UnitCost,
    decimal? InValue,
    decimal? OutValue,
    decimal BalanceQuantityAfter,
    decimal? BalanceValueAfter);

public sealed record BatchDto(long Id, long ProductId, string BatchNumber, DateOnly? ExpiryDate, DateOnly? ProductionDate, DateTime ReceivedAtUtc, decimal Quantity);

public sealed record SerialNumberDto(long Id, long ProductId, string Serial, SerialNumberStatus Status, long? WarehouseId, long? LocationId, string? BatchNumber);

public sealed record ReservationDto(
    long Id,
    long WarehouseId,
    long ProductId,
    string ProductCode,
    string? CustomerName,
    string? SourceDocumentNumber,
    decimal Quantity,
    decimal FulfilledQuantity,
    decimal OpenQuantity,
    ReservationStatus Status,
    DateTime? ExpiresAtUtc);
