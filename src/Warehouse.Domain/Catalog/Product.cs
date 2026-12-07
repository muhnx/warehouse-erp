using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;

namespace Warehouse.Domain.Catalog;

/// <summary>Артикул. Агрегат, който притежава допълнителните мерни единици и баркодовете си.</summary>
public sealed class Product : AuditableEntity
{
    public const int MaxCodeLength = 50;
    public const int MaxNameLength = 200;
    public const int MaxShortNameLength = 60;

    private readonly List<ProductUnit> _units = new();
    private readonly List<ProductBarcode> _barcodes = new();

    private Product()
    {
        Code = string.Empty;
        NormalizedCode = string.Empty;
        Name = string.Empty;
    }

    public Product(string code, string name, long baseUnitId, long? categoryId)
    {
        SetCode(code);
        Name = Guard.Required(name, "Наименование", MaxNameLength);
        BaseUnitId = Guard.Id(baseUnitId, "Основна мерна единица");
        CategoryId = categoryId;
        IsActive = true;
    }

    public string Code { get; private set; }

    /// <summary>Кодът с главни букви и без интервали; уникален индекс.</summary>
    public string NormalizedCode { get; private set; }

    public string Name { get; private set; }

    public string? ShortName { get; private set; }

    public string? Description { get; private set; }

    public long? CategoryId { get; private set; }

    public long BaseUnitId { get; private set; }

    public string? CatalogNumber { get; private set; }

    public string? Manufacturer { get; private set; }

    public long? DefaultSupplierId { get; private set; }

    public decimal PurchasePrice { get; private set; }

    public decimal SalePrice { get; private set; }

    public long? TaxGroupId { get; private set; }

    public decimal MinQuantity { get; private set; }

    public decimal? MaxQuantity { get; private set; }

    public decimal ReorderPoint { get; private set; }

    /// <summary>Относителен път до снимката в папката за снимки.</summary>
    public string? ImagePath { get; private set; }

    public bool TracksBatches { get; private set; }

    public bool TracksSerialNumbers { get; private set; }

    public bool TracksExpiry { get; private set; }

    public bool IsActive { get; private set; }

    public IReadOnlyCollection<ProductUnit> Units => _units.AsReadOnly();

    public IReadOnlyCollection<ProductBarcode> Barcodes => _barcodes.AsReadOnly();

    public string? PrimaryBarcode => _barcodes.FirstOrDefault(b => b.IsPrimary)?.Code;

    public void ChangeCode(string code) => SetCode(code);

    public void UpdateDetails(
        string name,
        string? shortName,
        string? description,
        long? categoryId,
        string? catalogNumber,
        string? manufacturer,
        long? defaultSupplierId,
        long? taxGroupId)
    {
        Name = Guard.Required(name, "Наименование", MaxNameLength);
        ShortName = Guard.Optional(shortName, "Кратко наименование", MaxShortNameLength);
        Description = Guard.Optional(description, "Описание", 2000);
        CategoryId = categoryId;
        CatalogNumber = Guard.Optional(catalogNumber, "Каталожен номер", 50);
        Manufacturer = Guard.Optional(manufacturer, "Производител", 100);
        DefaultSupplierId = defaultSupplierId;
        TaxGroupId = taxGroupId;
    }

    public void SetImage(string? relativePath) => ImagePath = Guard.Optional(relativePath, "Снимка", 260);

    public void SetStockLimits(decimal minQuantity, decimal? maxQuantity, decimal reorderPoint)
    {
        Guard.NotNegative(minQuantity, "Минимално количество");
        Guard.NotNegative(reorderPoint, "Точка за презареждане");
        if (maxQuantity is decimal max)
        {
            Guard.NotNegative(max, "Максимално количество");
            if (max < minQuantity)
            {
                throw new DomainException("Максималното количество не може да е по-малко от минималното.");
            }
        }

        MinQuantity = DecimalPrecision.Quantity(minQuantity);
        MaxQuantity = maxQuantity is null ? null : DecimalPrecision.Quantity(maxQuantity.Value);
        ReorderPoint = DecimalPrecision.Quantity(reorderPoint);
    }

    /// <summary>Променя цените и връща записите за историята на цените (само за реално променените).</summary>
    public IReadOnlyList<PriceHistory> ChangePrices(decimal purchasePrice, decimal salePrice, DateTime changedAtUtc, long? userId, string? reason)
    {
        decimal newPurchase = DecimalPrecision.Price(Guard.NotNegative(purchasePrice, "Покупна цена"));
        decimal newSale = DecimalPrecision.Price(Guard.NotNegative(salePrice, "Продажна цена"));
        var history = new List<PriceHistory>(2);

        if (newPurchase != PurchasePrice)
        {
            history.Add(new PriceHistory(Id, PriceKind.Purchase, PurchasePrice, newPurchase, changedAtUtc, userId, reason));
            PurchasePrice = newPurchase;
        }

        if (newSale != SalePrice)
        {
            history.Add(new PriceHistory(Id, PriceKind.Sale, SalePrice, newSale, changedAtUtc, userId, reason));
            SalePrice = newSale;
        }

        return history;
    }

    /// <summary>
    /// Задава проследяването. След първото движение флаговете не се променят (правило П11).
    /// Срокът на годност се пази на партидата, затова изисква проследяване по партиди.
    /// </summary>
    public void ConfigureTracking(bool tracksBatches, bool tracksSerialNumbers, bool tracksExpiry, bool hasMovements, int baseUnitDecimalPlaces)
    {
        bool changed = tracksBatches != TracksBatches || tracksSerialNumbers != TracksSerialNumbers || tracksExpiry != TracksExpiry;
        if (changed && hasMovements)
        {
            throw new DomainException("Проследяването по партиди, серийни номера и срок не може да се променя след първото складово движение.");
        }

        if (tracksExpiry && !tracksBatches)
        {
            throw new DomainException("Проследяването по срок на годност изисква проследяване по партиди.");
        }

        if (tracksSerialNumbers && baseUnitDecimalPlaces != 0)
        {
            throw new DomainException("Артикул със серийни номера трябва да има основна мерна единица без дробни количества.");
        }

        TracksBatches = tracksBatches;
        TracksSerialNumbers = tracksSerialNumbers;
        TracksExpiry = tracksExpiry;
    }

    public void ChangeBaseUnit(long unitId, bool hasMovements)
    {
        Guard.Id(unitId, "Основна мерна единица");
        if (unitId == BaseUnitId)
        {
            return;
        }

        if (hasMovements)
        {
            throw new DomainException("Основната мерна единица не може да се променя след първото складово движение.");
        }

        if (_units.Any(u => u.UnitId == unitId))
        {
            throw new DomainException("Мерната единица вече е добавена като допълнителна.");
        }

        BaseUnitId = unitId;
    }

    public ProductUnit AddUnit(long unitId, decimal factor, bool isDefaultForPurchase, bool isDefaultForSale)
    {
        if (unitId == BaseUnitId)
        {
            throw new DomainException("Основната мерна единица не може да бъде добавена като допълнителна.");
        }

        if (_units.Any(u => u.UnitId == unitId))
        {
            throw new DomainException("Мерната единица вече е добавена към артикула.");
        }

        if (isDefaultForPurchase && _units.Any(u => u.IsDefaultForPurchase))
        {
            throw new DomainException("Артикулът вече има мерна единица по подразбиране за покупка.");
        }

        if (isDefaultForSale && _units.Any(u => u.IsDefaultForSale))
        {
            throw new DomainException("Артикулът вече има мерна единица по подразбиране за продажба.");
        }

        var unit = new ProductUnit(Id, unitId, factor, isDefaultForPurchase, isDefaultForSale);
        _units.Add(unit);
        return unit;
    }

    public void RemoveUnit(long unitId)
    {
        ProductUnit unit = _units.FirstOrDefault(u => u.UnitId == unitId)
            ?? throw new DomainException("Мерната единица не е добавена към артикула.");

        if (unit.Id != 0 && _barcodes.Any(b => b.ProductUnitId == unit.Id))
        {
            throw new DomainException("Мерната единица се използва от баркод и не може да бъде премахната.");
        }

        _units.Remove(unit);
    }

    /// <summary>Добавя баркод. Първият баркод става основен. Глобалната уникалност се проверява от базата.</summary>
    public ProductBarcode AddBarcode(string code, long? productUnitId, bool isPrimary)
    {
        string trimmed = Guard.Required(code, "Баркод", ProductBarcode.MaxCodeLength);
        if (_barcodes.Any(b => string.Equals(b.Code, trimmed, StringComparison.Ordinal)))
        {
            throw new DomainException($"Баркодът {trimmed} вече е добавен към артикула.");
        }

        bool makePrimary = isPrimary || _barcodes.Count == 0;
        if (makePrimary)
        {
            foreach (ProductBarcode existing in _barcodes)
            {
                existing.SetPrimary(false);
            }
        }

        var barcode = new ProductBarcode(Id, trimmed, productUnitId, makePrimary);
        _barcodes.Add(barcode);
        return barcode;
    }

    public void RemoveBarcode(string code)
    {
        ProductBarcode barcode = FindBarcode(code);
        _barcodes.Remove(barcode);
        if (barcode.IsPrimary && _barcodes.Count > 0)
        {
            _barcodes[0].SetPrimary(true);
        }
    }

    public void SetPrimaryBarcode(string code)
    {
        ProductBarcode target = FindBarcode(code);
        foreach (ProductBarcode barcode in _barcodes)
        {
            barcode.SetPrimary(ReferenceEquals(barcode, target));
        }
    }

    /// <summary>Деактивиране (правило П10): не е позволено при незавършени документи, резервации или наличност.</summary>
    public void Deactivate(bool hasOpenOperations)
    {
        if (hasOpenOperations)
        {
            throw new DomainException("Артикулът участва в незавършени операции или има наличност и не може да бъде деактивиран.");
        }

        IsActive = false;
    }

    public void Activate() => IsActive = true;

    [MemberNotNull(nameof(Code), nameof(NormalizedCode))]
    private void SetCode(string code)
    {
        Code = Guard.Required(code, "Код", MaxCodeLength);
        NormalizedCode = Codes.Normalize(Code);
    }

    private ProductBarcode FindBarcode(string code) =>
        _barcodes.FirstOrDefault(b => string.Equals(b.Code, code?.Trim(), StringComparison.Ordinal))
        ?? throw new DomainException($"Баркодът {code} не е намерен в артикула.");
}
