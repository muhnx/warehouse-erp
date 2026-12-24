using System;
using System.Collections.Generic;

namespace Warehouse.Application.Catalog;

/// <summary>Данни от формата за артикул.</summary>
public sealed record ProductEditModel
{
    public required string Code { get; init; }

    public required string Name { get; init; }

    public string? ShortName { get; init; }

    public string? Description { get; init; }

    public long? CategoryId { get; init; }

    public required long BaseUnitId { get; init; }

    public string? CatalogNumber { get; init; }

    public string? Manufacturer { get; init; }

    public long? DefaultSupplierId { get; init; }

    public long? TaxGroupId { get; init; }

    public decimal MinQuantity { get; init; }

    public decimal? MaxQuantity { get; init; }

    public decimal ReorderPoint { get; init; }

    public string? ImagePath { get; init; }

    public bool TracksBatches { get; init; }

    public bool TracksSerialNumbers { get; init; }

    public bool TracksExpiry { get; init; }

    /// <summary>
    /// Само при създаване: основен баркод на новия артикул. Празно – автоматичен вътрешен EAN-13 баркод,
    /// ако настройката „Автоматичен баркод“ е включена. При редакция не се използва.
    /// </summary>
    public string? Barcode { get; init; }
}

/// <summary>Филтър за списъка с артикули. Текстът се търси като част от код, наименование, баркод, каталожен номер и производител.</summary>
public sealed record ProductSearch
{
    public string? Text { get; init; }

    public long? CategoryId { get; init; }

    public long? SupplierId { get; init; }

    public string? Manufacturer { get; init; }

    public bool IncludeInactive { get; init; }
}

/// <summary>Ред от списъка с артикули. Покупната цена е null, ако потребителят няма право да я вижда.</summary>
public sealed record ProductListItemDto(
    long Id,
    string Code,
    string Name,
    string? CategoryName,
    string BaseUnitCode,
    string? PrimaryBarcode,
    string? Manufacturer,
    decimal? PurchasePrice,
    decimal? SalePrice,
    bool IsActive,
    long Version);

public sealed record ProductUnitDto(long UnitId, string UnitCode, decimal Factor, bool IsDefaultForPurchase, bool IsDefaultForSale, long ProductUnitId);

public sealed record ProductBarcodeDto(string Code, long? ProductUnitId, bool IsPrimary);

/// <summary>Пълна карта на артикул.</summary>
public sealed record ProductDetailsDto
{
    public required long Id { get; init; }

    public required long Version { get; init; }

    public required ProductEditModel Data { get; init; }

    public decimal? PurchasePrice { get; init; }

    public decimal? SalePrice { get; init; }

    public required bool IsActive { get; init; }

    public required bool HasMovements { get; init; }

    public required int BaseUnitDecimalPlaces { get; init; }

    public required IReadOnlyList<ProductUnitDto> Units { get; init; }

    public required IReadOnlyList<ProductBarcodeDto> Barcodes { get; init; }

    public required DateTime CreatedAtUtc { get; init; }

    public DateTime? ModifiedAtUtc { get; init; }
}

/// <summary>Резултат от сканиране: артикул и коефициентът на мерната единица на баркода.</summary>
public sealed record BarcodeLookupDto(
    long ProductId,
    string Code,
    string Name,
    long UnitId,
    string UnitCode,
    decimal Factor,
    bool TracksBatches,
    bool TracksSerialNumbers,
    bool TracksExpiry);
