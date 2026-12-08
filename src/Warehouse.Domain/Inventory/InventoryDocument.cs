using System;
using System.Collections.Generic;
using System.Linq;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;

namespace Warehouse.Domain.Inventory;

/// <summary>
/// Инвентаризация: подготовка → броене → преглед → одобрена → приключена.
/// Свързана е с общ складов документ от вид „Инвентаризация“ за номерация и проследимост.
/// </summary>
public sealed class InventoryDocument : AuditableEntity
{
    private readonly List<InventoryLine> _lines = new();

    private InventoryDocument()
    {
        ScopeJson = "{}";
    }

    public InventoryDocument(long stockDocumentId, long warehouseId, InventoryScopeType scopeType, string scopeJson, bool isBlindCount)
    {
        StockDocumentId = Guard.Id(stockDocumentId, "Документ");
        WarehouseId = Guard.Id(warehouseId, "Склад");
        ScopeType = scopeType;
        ScopeJson = Guard.Required(scopeJson, "Обхват", 4000);
        IsBlindCount = isBlindCount;
        Stage = InventoryStage.Preparation;
    }

    public long StockDocumentId { get; private set; }

    public long WarehouseId { get; private set; }

    public InventoryScopeType ScopeType { get; private set; }

    /// <summary>Идентификатори на зона, категория или артикули във формат JSON.</summary>
    public string ScopeJson { get; private set; }

    /// <summary>Скрито преброяване: складовият служител не вижда отчетното количество.</summary>
    public bool IsBlindCount { get; private set; }

    public InventoryStage Stage { get; private set; }

    public DateTime? SnapshotAtUtc { get; private set; }

    public long? ApprovedByUserId { get; private set; }

    public DateTime? ApprovedAtUtc { get; private set; }

    public IReadOnlyList<InventoryLine> Lines => _lines.AsReadOnly();

    /// <summary>Замразява отчетната наличност: добавя редовете с отчетни количества и започва броенето.</summary>
    public void Freeze(IEnumerable<InventorySnapshotItem> snapshot, DateTime snapshotAtUtc)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        EnsureStage(InventoryStage.Preparation, "Замразяването е възможно само при подготовка.");

        foreach (InventorySnapshotItem item in snapshot)
        {
            AddLine(item);
        }

        SnapshotAtUtc = Guard.Utc(snapshotAtUtc, nameof(snapshotAtUtc));
        Stage = InventoryStage.Counting;
    }

    /// <summary>Добавя ред за артикул, открит при броенето, но липсващ в отчетната наличност.</summary>
    public InventoryLine AddUnexpectedItem(long productId, long? locationId, long? batchId, long? serialNumberId)
    {
        EnsureStage(InventoryStage.Counting, "Нови редове се добавят само по време на броенето.");
        return AddLine(new InventorySnapshotItem(productId, locationId, batchId, serialNumberId, 0m, 0m));
    }

    public InventoryCount RecordCount(long lineId, decimal quantity, long userId, DateTime countedAtUtc)
    {
        EnsureStage(InventoryStage.Counting, "Преброяване може да се въвежда само по време на броенето.");
        InventoryLine line = _lines.FirstOrDefault(l => l.Id == lineId)
            ?? throw new DomainException("Редът на инвентаризацията не е намерен.");
        return line.RecordCount(quantity, userId, countedAtUtc);
    }

    public void FinishCounting()
    {
        EnsureStage(InventoryStage.Counting, "Броенето не е започнало или вече е приключило.");
        if (_lines.Any(l => l.FinalQuantity is null))
        {
            throw new DomainException("Има непреброени редове.");
        }

        Stage = InventoryStage.Review;
    }

    /// <summary>Връща инвентаризацията за повторно преброяване на избрани редове.</summary>
    public void RequestRecount()
    {
        EnsureStage(InventoryStage.Review, "Повторно преброяване се заявява при преглед.");
        Stage = InventoryStage.Counting;
    }

    public void Approve(long userId, DateTime atUtc)
    {
        EnsureStage(InventoryStage.Review, "Одобрява се само инвентаризация в преглед.");
        ApprovedByUserId = Guard.Id(userId, "Одобрил");
        ApprovedAtUtc = Guard.Utc(atUtc, nameof(atUtc));
        Stage = InventoryStage.Approved;
    }

    /// <summary>Приключва след създаването на коригиращите документи.</summary>
    public void Close()
    {
        EnsureStage(InventoryStage.Approved, "Приключва се само одобрена инвентаризация.");
        Stage = InventoryStage.Closed;
    }

    /// <summary>Анулира инвентаризация, която още не е одобрена.</summary>
    public void Cancel()
    {
        if (Stage is InventoryStage.Approved or InventoryStage.Closed or InventoryStage.Cancelled)
        {
            throw new DomainException("Може да се анулира само инвентаризация, която още не е одобрена.");
        }

        Stage = InventoryStage.Cancelled;
    }

    private InventoryLine AddLine(InventorySnapshotItem item)
    {
        bool duplicate = _lines.Any(l => l.ProductId == item.ProductId && l.LocationId == item.LocationId
            && l.BatchId == item.BatchId && l.SerialNumberId == item.SerialNumberId);
        if (duplicate)
        {
            throw new DomainException("Артикулът вече е включен в инвентаризацията за това място, партида и сериен номер.");
        }

        var line = new InventoryLine(item);
        _lines.Add(line);
        return line;
    }

    private void EnsureStage(InventoryStage expected, string message)
    {
        if (Stage != expected)
        {
            throw new DomainException(message);
        }
    }
}
