using System;
using System.Collections.Generic;
using Warehouse.Domain.Enums;

namespace Warehouse.Application.Inventory;

/// <summary>Обхват: склад (без допълнителни данни), зона, категория (с подкатегориите) или списък с артикули.</summary>
public sealed record InventoryScope(long? ZoneLocationId = null, long? CategoryId = null, IReadOnlyList<long>? ProductIds = null);

public sealed record InventoryCreateModel(long WarehouseId, DateOnly DocumentDate, InventoryScopeType ScopeType, InventoryScope Scope, bool IsBlindCount, string? Notes);

/// <summary>Ред на инвентаризация. При скрито броене отчетното количество и разликата са null за потребители без право да одобряват.</summary>
public sealed record InventoryLineDto(
    long Id,
    long ProductId,
    string ProductCode,
    string ProductName,
    string? LocationCode,
    string? BatchNumber,
    string? Serial,
    decimal? BookQuantity,
    decimal? CountedQuantity,
    decimal? RecountQuantity,
    decimal? FinalQuantity,
    decimal? Difference,
    decimal? DifferenceValue);

public sealed record InventoryDto(
    long Id,
    long StockDocumentId,
    string? Number,
    long WarehouseId,
    InventoryScopeType ScopeType,
    InventoryStage Stage,
    bool IsBlindCount,
    DateTime? SnapshotAtUtc,
    long Version,
    IReadOnlyList<InventoryLineDto> Lines);

/// <summary>Резултат от одобрението: номерата на създадените корекции.</summary>
public sealed record InventoryApprovalResult(IReadOnlyList<string> CorrectionNumbers, decimal ShortageValue, decimal SurplusValue);

public sealed record InventoryListItemDto(
    long Id,
    string? Number,
    DateOnly DocumentDate,
    long WarehouseId,
    string WarehouseName,
    InventoryScopeType ScopeType,
    InventoryStage Stage,
    bool IsBlindCount,
    int LineCount);
