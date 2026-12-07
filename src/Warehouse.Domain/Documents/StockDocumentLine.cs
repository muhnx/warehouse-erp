using System;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;

namespace Warehouse.Domain.Documents;

/// <summary>Ред на складов документ.</summary>
public sealed class StockDocumentLine : Entity
{
    private StockDocumentLine()
    {
    }

    internal StockDocumentLine(int lineNo, StockDocumentLineData data, int baseUnitDecimalPlaces)
    {
        LineNo = lineNo;
        ProductId = Guard.Id(data.ProductId, "Артикул");
        Quantity = DecimalPrecision.Quantity(Guard.Positive(data.Quantity, "Количество"));
        UnitId = Guard.Id(data.UnitId, "Мерна единица");
        ProductUnitId = data.ProductUnitId;
        Factor = Guard.Positive(data.Factor, "Коефициент");
        BaseQuantity = DecimalPrecision.Quantity(Quantity * Factor, baseUnitDecimalPlaces);
        if (BaseQuantity <= 0)
        {
            throw new DomainException("Количеството в основна мерна единица след закръгляне е нула.");
        }

        UnitPrice = DecimalPrecision.Price(Guard.NotNegative(data.UnitPrice, "Единична цена"));
        DiscountPercent = Guard.Percent(data.DiscountPercent, "Отстъпка");
        TaxRatePercent = Guard.Percent(data.TaxRatePercent, "Данъчна ставка");
        LineNetAmount = DecimalPrecision.Amount(Quantity * UnitPrice * (1 - (DiscountPercent / 100m)));
        BatchId = data.BatchId;
        BatchNumber = Guard.Optional(data.BatchNumber, "Партида", 50);
        SerialNumberId = data.SerialNumberId;
        Serial = Guard.Optional(data.Serial, "Сериен номер", 100);
        ExpiryDate = data.ExpiryDate;
        SourceLocationId = data.SourceLocationId;
        TargetLocationId = data.TargetLocationId;
        StockStatus = data.StockStatus;
        TargetStockStatus = data.TargetStockStatus;
        Note = Guard.Optional(data.Note, "Забележка", 500);
        Direction = data.Direction;
    }

    public long DocumentId { get; private set; }

    public int LineNo { get; private set; }

    public long ProductId { get; private set; }

    public decimal Quantity { get; private set; }

    public long UnitId { get; private set; }

    public long? ProductUnitId { get; private set; }

    public decimal Factor { get; private set; }

    /// <summary>Количество в основна мерна единица – по него се водят наличностите.</summary>
    public decimal BaseQuantity { get; private set; }

    public decimal UnitPrice { get; private set; }

    public decimal DiscountPercent { get; private set; }

    public decimal TaxRatePercent { get; private set; }

    /// <summary>Стойност на реда без ДДС след отстъпка.</summary>
    public decimal LineNetAmount { get; private set; }

    public long? BatchId { get; private set; }

    public string? BatchNumber { get; private set; }

    public long? SerialNumberId { get; private set; }

    public string? Serial { get; private set; }

    public DateOnly? ExpiryDate { get; private set; }

    public long? SourceLocationId { get; private set; }

    public long? TargetLocationId { get; private set; }

    public StockStatus StockStatus { get; private set; }

    public StockStatus? TargetStockStatus { get; private set; }

    public string? Note { get; private set; }

    /// <summary>Посока на корекцията (само за документ „Корекция на наличност“).</summary>
    public MovementDirection? Direction { get; private set; }

    /// <summary>Нова стойност на количеството (например при повторно сканиране) с преизчисляване на основното количество и сумата.</summary>
    internal void ChangeQuantity(decimal quantity, int baseUnitDecimalPlaces)
    {
        decimal rounded = DecimalPrecision.Quantity(Guard.Positive(quantity, "Количество"));
        decimal baseQuantity = DecimalPrecision.Quantity(rounded * Factor, baseUnitDecimalPlaces);
        if (baseQuantity <= 0)
        {
            throw new DomainException("Количеството в основна мерна единица след закръгляне е нула.");
        }

        if (SerialNumberId is not null || Serial is not null)
        {
            if (baseQuantity != 1)
            {
                throw new DomainException("Ред със сериен номер трябва да е с количество 1 в основна мерна единица.");
            }
        }

        Quantity = rounded;
        BaseQuantity = baseQuantity;
        LineNetAmount = DecimalPrecision.Amount(Quantity * UnitPrice * (1 - (DiscountPercent / 100m)));
    }

    /// <summary>Свързва реда с партида, създадена при приключването.</summary>
    public void AssignBatch(long batchId) => BatchId = Guard.Id(batchId, "Партида");

    /// <summary>Свързва реда със сериен номер, създаден при приключването.</summary>
    public void AssignSerialNumber(long serialNumberId) => SerialNumberId = Guard.Id(serialNumberId, "Сериен номер");

    /// <summary>Точно копие на ред за сторниращ документ (без преизчисляване и закръгляне).</summary>
    internal StockDocumentLine CopyForReversal(int lineNo) => new()
    {
        LineNo = lineNo,
        ProductId = ProductId,
        Quantity = Quantity,
        UnitId = UnitId,
        ProductUnitId = ProductUnitId,
        Factor = Factor,
        BaseQuantity = BaseQuantity,
        UnitPrice = UnitPrice,
        DiscountPercent = DiscountPercent,
        TaxRatePercent = TaxRatePercent,
        LineNetAmount = LineNetAmount,
        BatchId = BatchId,
        BatchNumber = BatchNumber,
        SerialNumberId = SerialNumberId,
        Serial = Serial,
        ExpiryDate = ExpiryDate,
        SourceLocationId = SourceLocationId,
        TargetLocationId = TargetLocationId,
        StockStatus = StockStatus,
        TargetStockStatus = TargetStockStatus,
        Note = Note,
        Direction = Direction,
    };
}
