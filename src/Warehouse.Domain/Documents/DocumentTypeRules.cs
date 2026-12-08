using System.Collections.Generic;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;

namespace Warehouse.Domain.Documents;

/// <summary>Каква роля трябва да има контрагентът на документа.</summary>
public enum PartnerRequirement
{
    None = 0,
    Supplier = 1,
    Customer = 2,
}

/// <summary>Правила за един вид документ.</summary>
/// <param name="Prefix">Префикс на номера, напр. DOS-2026-000001.</param>
/// <param name="DisplayName">Наименование на български.</param>
/// <param name="RequiresSourceWarehouse">Документът изписва от склад източник или работи в един склад.</param>
/// <param name="RequiresTargetWarehouse">Документът заприхождава в склад получател.</param>
/// <param name="Partner">Изискване за контрагент.</param>
/// <param name="RequiresNotes">Задължителна причина в бележките (бракуване, корекция).</param>
/// <param name="IncreasesStock">Редовете въвеждат нова стока (изисква се срок на годност при партидни артикули).</param>
public sealed record DocumentTypeRule(
    string Prefix,
    string DisplayName,
    bool RequiresSourceWarehouse,
    bool RequiresTargetWarehouse,
    PartnerRequirement Partner,
    bool RequiresNotes,
    bool IncreasesStock);

/// <summary>Таблица с правилата за всички 15 вида документи.</summary>
public static class DocumentTypeRules
{
    private static readonly Dictionary<DocumentType, DocumentTypeRule> Rules = new()
    {
        [DocumentType.WarehouseReceipt] = new("SR", "Складова разписка", false, true, PartnerRequirement.None, false, true),
        [DocumentType.SupplierDelivery] = new("DOS", "Доставка от доставчик", false, true, PartnerRequirement.Supplier, false, true),
        [DocumentType.SupplierReturn] = new("VDS", "Връщане към доставчик", true, false, PartnerRequirement.Supplier, false, false),
        [DocumentType.Sale] = new("PRD", "Продажба / експедиция", true, false, PartnerRequirement.Customer, false, false),
        [DocumentType.CustomerReturn] = new("VKL", "Връщане от клиент", false, true, PartnerRequirement.Customer, false, true),
        [DocumentType.InternalIssue] = new("VIZ", "Вътрешно изписване", true, false, PartnerRequirement.None, false, false),
        [DocumentType.InternalReceipt] = new("VZP", "Вътрешно заприхождаване", false, true, PartnerRequirement.None, false, true),
        [DocumentType.Transfer] = new("TRF", "Трансфер между складове", true, true, PartnerRequirement.None, false, false),
        [DocumentType.LocationMove] = new("PRM", "Преместване между места", true, false, PartnerRequirement.None, false, false),
        [DocumentType.Scrap] = new("BRK", "Бракуване", true, false, PartnerRequirement.None, true, false),
        [DocumentType.StockCorrection] = new("KOR", "Корекция на наличност", true, false, PartnerRequirement.None, true, true),
        [DocumentType.Inventory] = new("INV", "Инвентаризация", true, false, PartnerRequirement.None, false, false),
        [DocumentType.Reservation] = new("REZ", "Резервиране", true, false, PartnerRequirement.None, false, false),
        [DocumentType.ReservationRelease] = new("ORZ", "Освобождаване на резервация", true, false, PartnerRequirement.None, false, false),
        [DocumentType.Reversal] = new("STR", "Сторниращ документ", false, false, PartnerRequirement.None, true, false),
    };

    public static IReadOnlyDictionary<DocumentType, DocumentTypeRule> All => Rules;

    public static DocumentTypeRule For(DocumentType type) =>
        Rules.TryGetValue(type, out DocumentTypeRule? rule)
            ? rule
            : throw new DomainException($"Непознат вид документ: {type}.");
}
