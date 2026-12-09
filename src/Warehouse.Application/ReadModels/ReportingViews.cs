using System;
using Warehouse.Domain.Enums;

namespace Warehouse.Application.ReadModels;

/// <summary>
/// Ред от изгледа <c>vw_DocumentRegister</c>: заглавие на складов документ с имената на складовете, контрагента
/// и съставителя и броя на редовете. Изгледът събира на едно място данни от пет нормализирани таблици.
/// </summary>
public sealed class DocumentRegisterRow
{
    public long DocumentId { get; init; }

    public string Number { get; init; } = string.Empty;

    public DocumentType Type { get; init; }

    public DocumentStatus Status { get; init; }

    public DateOnly DocumentDate { get; init; }

    public long? SourceWarehouseId { get; init; }

    public string? SourceWarehouse { get; init; }

    public long? TargetWarehouseId { get; init; }

    public string? TargetWarehouse { get; init; }

    public long? PartnerId { get; init; }

    public string? PartnerName { get; init; }

    public string? AuthorName { get; init; }

    public int LineCount { get; init; }

    public string? ExternalNumber { get; init; }
}

/// <summary>Ред от изгледа <c>vw_ProductCatalog</c>: артикул с категория, мерна единица, ДДС група, основен баркод и доставчик.</summary>
public sealed class ProductCatalogRow
{
    public long ProductId { get; init; }

    public string Code { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public long? CategoryId { get; init; }

    public string? CategoryName { get; init; }

    public string UnitCode { get; init; } = string.Empty;

    public string? TaxGroupName { get; init; }

    public string? PrimaryBarcode { get; init; }

    public string? SupplierName { get; init; }

    public string? Manufacturer { get; init; }

    public decimal PurchasePrice { get; init; }

    public decimal SalePrice { get; init; }

    public decimal MinQuantity { get; init; }

    public bool IsActive { get; init; }
}

/// <summary>Ред от изгледа <c>vw_StockBalanceDetails</c>: складов остатък с кодовете на склада, мястото, артикула и партидата.</summary>
public sealed class StockBalanceDetailsRow
{
    public long BalanceId { get; init; }

    public long WarehouseId { get; init; }

    public string WarehouseCode { get; init; } = string.Empty;

    public string WarehouseName { get; init; } = string.Empty;

    public long? LocationId { get; init; }

    public string? LocationCode { get; init; }

    public long ProductId { get; init; }

    public string ProductCode { get; init; } = string.Empty;

    public string ProductName { get; init; } = string.Empty;

    public long? BatchId { get; init; }

    public string? BatchNumber { get; init; }

    public DateOnly? ExpiryDate { get; init; }

    public StockStatus Status { get; init; }

    public decimal Quantity { get; init; }

    public decimal ReservedQuantity { get; init; }

    public decimal TotalCost { get; init; }
}
