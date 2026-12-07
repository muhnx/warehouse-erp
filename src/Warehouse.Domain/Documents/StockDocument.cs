using System;
using System.Collections.Generic;
using System.Linq;
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;

namespace Warehouse.Domain.Documents;

/// <summary>
/// Общ модел за всички складови документи. Статусите следват жизнения цикъл
/// Чернова → Потвърден → Приключен → Сторниран, с анулиране преди приключване.
/// Само приключването (в Application) създава складови движения.
/// </summary>
public sealed class StockDocument : AuditableEntity
{
    public const int MaxNumberLength = 30;

    private readonly List<StockDocumentLine> _lines = new();

    private StockDocument()
    {
    }

    public StockDocument(DocumentType type, DateOnly documentDate, long? sourceWarehouseId, long? targetWarehouseId, long? partnerId, long authorUserId)
    {
        Type = type;
        DocumentDate = documentDate;
        SourceWarehouseId = sourceWarehouseId;
        TargetWarehouseId = targetWarehouseId;
        PartnerId = partnerId;
        AuthorUserId = Guard.Id(authorUserId, "Съставител");
        Status = DocumentStatus.Draft;
    }

    /// <summary>Окончателен номер; дава се при потвърждаване. Черновите нямат номер.</summary>
    public string? Number { get; private set; }

    public DocumentType Type { get; private set; }

    public DateOnly DocumentDate { get; private set; }

    public DocumentStatus Status { get; private set; }

    public long? SourceWarehouseId { get; private set; }

    public long? TargetWarehouseId { get; private set; }

    public long? PartnerId { get; private set; }

    public string? ExternalNumber { get; private set; }

    public long? ReferenceDocumentId { get; private set; }

    public long? ReversedByDocumentId { get; private set; }

    public long AuthorUserId { get; private set; }

    public long? ResponsibleUserId { get; private set; }

    public string? Notes { get; private set; }

    public DateTime? ConfirmedAtUtc { get; private set; }

    public long? ConfirmedByUserId { get; private set; }

    public DateTime? PostedAtUtc { get; private set; }

    public long? PostedByUserId { get; private set; }

    public DateTime? CancelledAtUtc { get; private set; }

    public long? CancelledByUserId { get; private set; }

    public string? CancelReason { get; private set; }

    public IReadOnlyList<StockDocumentLine> Lines => _lines.AsReadOnly();

    public DocumentTypeRule Rule => DocumentTypeRules.For(Type);

    public bool IsEditable => Status == DocumentStatus.Draft;

    public decimal TotalNetAmount => _lines.Sum(l => l.LineNetAmount);

    public void UpdateHeader(DateOnly documentDate, long? sourceWarehouseId, long? targetWarehouseId, long? partnerId, string? externalNumber, long? responsibleUserId, string? notes)
    {
        EnsureDraft();
        DocumentDate = documentDate;
        SourceWarehouseId = sourceWarehouseId;
        TargetWarehouseId = targetWarehouseId;
        PartnerId = partnerId;
        ExternalNumber = Guard.Optional(externalNumber, "Външен номер", 50);
        ResponsibleUserId = responsibleUserId;
        Notes = Guard.Optional(notes, "Бележки", 2000);
    }

    public void SetReference(long? referenceDocumentId)
    {
        EnsureDraft();
        ReferenceDocumentId = referenceDocumentId;
    }

    /// <summary>
    /// Добавя ред и проверява правилата, свързани с артикула (правило П05): партида, срок и сериен номер.
    /// </summary>
    public StockDocumentLine AddLine(Product product, int baseUnitDecimalPlaces, StockDocumentLineData data)
    {
        ArgumentNullException.ThrowIfNull(product);
        ArgumentNullException.ThrowIfNull(data);
        EnsureDraft();

        if (product.Id != data.ProductId)
        {
            throw new DomainException("Артикулът на реда не съвпада с подадения артикул.");
        }

        if (!product.IsActive)
        {
            throw new DomainException($"Артикулът {product.Code} е неактивен.");
        }

        var line = new StockDocumentLine(NextLineNo(), data, baseUnitDecimalPlaces);
        if (Type == DocumentType.StockCorrection && line.Direction is null)
        {
            throw new DomainException("Изберете дали редът на корекцията увеличава или намалява наличността.");
        }

        if (Type != DocumentType.StockCorrection && line.Direction is not null)
        {
            throw new DomainException("Посока на реда се задава само при корекция на наличност.");
        }

        ValidateTracking(product, line);
        _lines.Add(line);
        return line;
    }

    public void ChangeLineQuantity(int lineNo, decimal quantity, int baseUnitDecimalPlaces)
    {
        EnsureDraft();
        StockDocumentLine line = _lines.FirstOrDefault(l => l.LineNo == lineNo)
            ?? throw new DomainException($"Ред {lineNo} не съществува.");
        line.ChangeQuantity(quantity, baseUnitDecimalPlaces);
    }

    public void RemoveLine(int lineNo)
    {
        EnsureDraft();
        StockDocumentLine line = _lines.FirstOrDefault(l => l.LineNo == lineNo)
            ?? throw new DomainException($"Ред {lineNo} не съществува.");
        _lines.Remove(line);
    }

    /// <summary>Чернова → Потвърден. Проверява заглавната част и дава окончателен номер, ако документът още няма.</summary>
    public void Confirm(Func<string> numberProvider, DateTime atUtc, long userId)
    {
        ArgumentNullException.ThrowIfNull(numberProvider);
        if (Status != DocumentStatus.Draft)
        {
            throw new DomainException("Може да се потвърди само документ в статус „Чернова“.");
        }

        ValidateForConfirmation();
        Number ??= Guard.Required(numberProvider(), "Номер", MaxNumberLength);
        Status = DocumentStatus.Confirmed;
        ConfirmedAtUtc = Guard.Utc(atUtc, nameof(atUtc));
        ConfirmedByUserId = userId;
    }

    /// <summary>Потвърден → Чернова (връщане за корекция). Номерът се запазва.</summary>
    public void ReturnToDraft()
    {
        if (Status != DocumentStatus.Confirmed)
        {
            throw new DomainException("За корекция може да се върне само потвърден документ.");
        }

        Status = DocumentStatus.Draft;
        ConfirmedAtUtc = null;
        ConfirmedByUserId = null;
    }

    /// <summary>Потвърден → Приключен. Повторно приключване не е възможно.</summary>
    public void MarkPosted(DateTime atUtc, long userId)
    {
        switch (Status)
        {
            case DocumentStatus.Confirmed:
                break;
            case DocumentStatus.Posted:
            case DocumentStatus.Reversed:
                throw new DomainException($"Документ {Number} вече е приключен.");
            case DocumentStatus.Cancelled:
                throw new DomainException("Анулиран документ не може да бъде приключен.");
            default:
                throw new DomainException("Документът трябва да бъде потвърден преди приключване.");
        }

        Status = DocumentStatus.Posted;
        PostedAtUtc = Guard.Utc(atUtc, nameof(atUtc));
        PostedByUserId = userId;
    }

    /// <summary>Анулиране преди приключване, със задължителна причина.</summary>
    public void Cancel(string reason, DateTime atUtc, long userId)
    {
        if (Status is not (DocumentStatus.Draft or DocumentStatus.Confirmed))
        {
            throw new DomainException("Може да се анулира само документ, който не е приключен. Приключен документ се сторнира.");
        }

        CancelReason = Guard.Required(reason, "Причина за анулиране", 500);
        Status = DocumentStatus.Cancelled;
        CancelledAtUtc = Guard.Utc(atUtc, nameof(atUtc));
        CancelledByUserId = userId;
    }

    /// <summary>Създава сторниращ документ (чернова) с огледални редове.</summary>
    public StockDocument CreateReversal(DateOnly documentDate, long authorUserId, string reason)
    {
        if (Status != DocumentStatus.Posted)
        {
            throw new DomainException("Може да се сторнира само приключен документ.");
        }

        if (Type == DocumentType.Reversal)
        {
            throw new DomainException("Сторниращ документ не може да бъде сторниран.");
        }

        var reversal = new StockDocument(DocumentType.Reversal, documentDate, SourceWarehouseId, TargetWarehouseId, PartnerId, authorUserId)
        {
            ReferenceDocumentId = Id,
            Notes = Guard.Required(reason, "Причина за сторниране", 2000),
        };

        foreach (StockDocumentLine line in _lines)
        {
            reversal._lines.Add(line.CopyForReversal(line.LineNo));
        }

        return reversal;
    }

    /// <summary>Приключен → Сторниран, след като сторниращият документ е приключен.</summary>
    public void MarkReversed(long reversalDocumentId)
    {
        if (Status != DocumentStatus.Posted)
        {
            throw new DomainException(Status == DocumentStatus.Reversed
                ? $"Документ {Number} вече е сторниран."
                : "Може да се сторнира само приключен документ.");
        }

        ReversedByDocumentId = Guard.Id(reversalDocumentId, "Сторниращ документ");
        Status = DocumentStatus.Reversed;
    }

    /// <summary>Дали редът увеличава наличността. При корекция посоката е на ниво ред.</summary>
    public bool IncreasesStock(StockDocumentLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return Type == DocumentType.StockCorrection ? line.Direction == MovementDirection.In : Rule.IncreasesStock;
    }

    private void ValidateForConfirmation()
    {
        DocumentTypeRule rule = Rule;
        // Редовете на инвентаризацията са в InventoryDocument; самият документ INV няма складови редове.
        if (_lines.Count == 0 && Type != DocumentType.Inventory)
        {
            throw new DomainException("Документът няма редове.");
        }

        if (rule.RequiresSourceWarehouse && SourceWarehouseId is null)
        {
            throw new DomainException("Изберете склад източник.");
        }

        if (rule.RequiresTargetWarehouse && TargetWarehouseId is null)
        {
            throw new DomainException("Изберете склад получател.");
        }

        if (Type == DocumentType.Transfer && SourceWarehouseId == TargetWarehouseId)
        {
            throw new DomainException("Складът източник и складът получател трябва да са различни.");
        }

        if (rule.Partner != PartnerRequirement.None && PartnerId is null)
        {
            throw new DomainException(rule.Partner == PartnerRequirement.Supplier ? "Изберете доставчик." : "Изберете клиент.");
        }

        if (rule.RequiresNotes && string.IsNullOrWhiteSpace(Notes))
        {
            throw new DomainException("Въведете причина в бележките на документа.");
        }

        if (Type == DocumentType.LocationMove && _lines.Any(l => l.SourceLocationId == l.TargetLocationId && (l.TargetStockStatus is null || l.TargetStockStatus == l.StockStatus)))
        {
            throw new DomainException("При преместване мястото или статусът на стоката трябва да се промени.");
        }
    }

    private void ValidateTracking(Product product, StockDocumentLine line)
    {
        // При изписване партидата може да остане празна: тя се избира автоматично по FEFO/FIFO при приключването.
        if (product.TracksBatches && IncreasesStock(line) && line.BatchId is null && line.BatchNumber is null)
        {
            throw new DomainException($"Артикулът {product.Code} се проследява по партиди. Въведете партида.");
        }

        if (product.TracksExpiry && IncreasesStock(line) && line.BatchId is null && line.ExpiryDate is null)
        {
            throw new DomainException($"Артикулът {product.Code} има срок на годност. Въведете срока.");
        }

        if (product.TracksSerialNumbers)
        {
            if (line.SerialNumberId is null && line.Serial is null)
            {
                throw new DomainException($"Артикулът {product.Code} се проследява по серийни номера. Въведете сериен номер.");
            }

            if (line.BaseQuantity != 1)
            {
                throw new DomainException("Ред със сериен номер трябва да е с количество 1 в основна мерна единица.");
            }

            bool duplicate = _lines.Any(l => l.ProductId == line.ProductId
                && ((line.SerialNumberId is not null && l.SerialNumberId == line.SerialNumberId)
                    || (line.Serial is not null && string.Equals(l.Serial, line.Serial, StringComparison.Ordinal))));
            if (duplicate)
            {
                throw new DomainException($"Серийният номер {line.Serial} вече е въведен в документа.");
            }
        }
    }

    private int NextLineNo() => _lines.Count == 0 ? 1 : _lines.Max(l => l.LineNo) + 1;

    private void EnsureDraft()
    {
        if (Status != DocumentStatus.Draft)
        {
            throw new DomainException("Документът може да се редактира само в статус „Чернова“.");
        }
    }
}
