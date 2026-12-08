using System;
using System.Collections.Generic;
using Warehouse.Domain.Enums;

namespace Warehouse.Application.Documents;

/// <summary>Заглавна част на документ.</summary>
public sealed record DocumentHeaderModel
{
    public required DocumentType Type { get; init; }

    public required DateOnly DocumentDate { get; init; }

    public long? SourceWarehouseId { get; init; }

    public long? TargetWarehouseId { get; init; }

    public long? PartnerId { get; init; }

    public string? ExternalNumber { get; init; }

    public long? ReferenceDocumentId { get; init; }

    public long? ResponsibleUserId { get; init; }

    public string? Notes { get; init; }
}

/// <summary>
/// Ред на документ. Мерната единица по подразбиране е основната; цената и ДДС ставката по подразбиране
/// се вземат от артикула. Партидата и серийният номер се подават или като идентификатор, или като текст.
/// </summary>
public sealed record DocumentLineModel
{
    public required long ProductId { get; init; }

    public required decimal Quantity { get; init; }

    public long? UnitId { get; init; }

    public decimal? UnitPrice { get; init; }

    public decimal DiscountPercent { get; init; }

    public decimal? TaxRatePercent { get; init; }

    public long? BatchId { get; init; }

    public string? BatchNumber { get; init; }

    public DateOnly? ExpiryDate { get; init; }

    public long? SerialNumberId { get; init; }

    public string? Serial { get; init; }

    public long? SourceLocationId { get; init; }

    public long? TargetLocationId { get; init; }

    public StockStatus StockStatus { get; init; } = StockStatus.Available;

    public StockStatus? TargetStockStatus { get; init; }

    public MovementDirection? Direction { get; init; }

    public string? Note { get; init; }
}

public sealed record DocumentSearch
{
    public IReadOnlyCollection<DocumentType>? Types { get; init; }

    public DocumentStatus? Status { get; init; }

    public long? WarehouseId { get; init; }

    public long? PartnerId { get; init; }

    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    /// <summary>Част от номер, външен номер или бележка.</summary>
    public string? Text { get; init; }
}

public sealed record DocumentListItemDto(
    long Id,
    string? Number,
    DocumentType Type,
    string TypeName,
    DateOnly DocumentDate,
    DocumentStatus Status,
    string? SourceWarehouse,
    string? TargetWarehouse,
    string? Partner,
    string? ExternalNumber,
    long Version);

public sealed record DocumentLineDto(
    int LineNo,
    long ProductId,
    string ProductCode,
    string ProductName,
    decimal Quantity,
    string UnitCode,
    decimal BaseQuantity,
    decimal? UnitPrice,
    decimal DiscountPercent,
    decimal TaxRatePercent,
    decimal? LineNetAmount,
    string? BatchNumber,
    DateOnly? ExpiryDate,
    string? Serial,
    string? SourceLocation,
    string? TargetLocation,
    StockStatus StockStatus,
    StockStatus? TargetStockStatus,
    MovementDirection? Direction,
    string? Note);

public sealed record DocumentDto
{
    public required long Id { get; init; }

    public required long Version { get; init; }

    public string? Number { get; init; }

    public required string TypeName { get; init; }

    public required DocumentStatus Status { get; init; }

    public required DocumentHeaderModel Header { get; init; }

    public required long AuthorUserId { get; init; }

    public DateTime? PostedAtUtc { get; init; }

    public DateTime? CancelledAtUtc { get; init; }

    public string? CancelReason { get; init; }

    public long? ReversedByDocumentId { get; init; }

    public decimal? TotalNetAmount { get; init; }

    public required IReadOnlyList<DocumentLineDto> Lines { get; init; }
}
