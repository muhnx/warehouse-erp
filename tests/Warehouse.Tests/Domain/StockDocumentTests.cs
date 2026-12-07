using System;
using System.Linq;
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Common;
using Warehouse.Domain.Documents;
using Warehouse.Domain.Enums;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Domain;

public sealed class StockDocumentTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = new(2026, 12, 7);

    [Fact]
    public void AddLine_DiscountedPrice_CalculatesBaseQuantityAndRoundedNetAmount()
    {
        // Arrange
        StockDocument document = NewDelivery();
        Product product = NewProduct();

        // Act
        StockDocumentLine line = document.AddLine(product, 0, new StockDocumentLineData
        {
            ProductId = product.Id,
            Quantity = 3m,
            UnitId = 2,
            Factor = 12m,
            UnitPrice = 1.115m,
            DiscountPercent = 10m,
        });

        // Assert
        Assert.Equal(1, line.LineNo);
        Assert.Equal(36m, line.BaseQuantity);
        Assert.Equal(3.01m, line.LineNetAmount); // 3 × 1.115 × 0.9 = 3.0105 → 3.01
    }

    [Fact]
    public void AddLine_BatchTrackedProductWithoutBatch_ThrowsDomainException()
    {
        // Arrange
        StockDocument document = NewDelivery();
        Product product = NewProduct();
        product.ConfigureTracking(tracksBatches: true, tracksSerialNumbers: false, tracksExpiry: false, hasMovements: false, baseUnitDecimalPlaces: 0);

        // Act
        Action act = () => document.AddLine(product, 0, new StockDocumentLineData { ProductId = product.Id, Quantity = 1m, UnitId = 1 });

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void AddLine_SerialTrackedProductWithQuantityTwo_ThrowsDomainException()
    {
        // Arrange
        StockDocument document = NewDelivery();
        Product product = NewProduct();
        product.ConfigureTracking(false, tracksSerialNumbers: true, false, false, 0);

        // Act
        Action act = () => document.AddLine(product, 0, new StockDocumentLineData { ProductId = product.Id, Quantity = 2m, UnitId = 1, Serial = "SN-1" });

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void Confirm_ValidDraft_AssignsNumberOnce()
    {
        // Arrange
        StockDocument document = NewDeliveryWithLine();
        var sequence = new DocumentNumberSequence(DocumentType.SupplierDelivery, 2026);

        // Act
        document.Confirm(sequence.Next, Now, userId: 1);
        document.ReturnToDraft();
        document.Confirm(sequence.Next, Now, userId: 1);

        // Assert
        Assert.Equal("DOS-2026-000001", document.Number);
        Assert.Equal(DocumentStatus.Confirmed, document.Status);
    }

    [Fact]
    public void Confirm_DeliveryWithoutSupplier_ThrowsDomainException()
    {
        // Arrange
        var document = new StockDocument(DocumentType.SupplierDelivery, Today, null, targetWarehouseId: 1, partnerId: null, authorUserId: 1);
        Product product = NewProduct();
        document.AddLine(product, 0, new StockDocumentLineData { ProductId = product.Id, Quantity = 1m, UnitId = 1 });

        // Act
        Action act = () => document.Confirm(() => "DOS-2026-000001", Now, 1);

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void Confirm_TransferToSameWarehouse_ThrowsDomainException()
    {
        // Arrange
        var document = new StockDocument(DocumentType.Transfer, Today, sourceWarehouseId: 1, targetWarehouseId: 1, null, 1);
        Product product = NewProduct();
        document.AddLine(product, 0, new StockDocumentLineData { ProductId = product.Id, Quantity = 1m, UnitId = 1 });

        // Act
        Action act = () => document.Confirm(() => "TRF-2026-000001", Now, 1);

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void MarkPosted_Twice_ThrowsDomainException()
    {
        // Arrange
        StockDocument document = NewDeliveryWithLine();
        document.Confirm(() => "DOS-2026-000001", Now, 1);
        document.MarkPosted(Now, 1);

        // Act
        Action act = () => document.MarkPosted(Now, 1);

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void Cancel_PostedDocument_ThrowsDomainException()
    {
        // Arrange
        StockDocument document = NewDeliveryWithLine();
        document.Confirm(() => "DOS-2026-000001", Now, 1);
        document.MarkPosted(Now, 1);

        // Act
        Action act = () => document.Cancel("грешка", Now, 1);

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void AddLine_ConfirmedDocument_ThrowsDomainException()
    {
        // Arrange
        StockDocument document = NewDeliveryWithLine();
        document.Confirm(() => "DOS-2026-000001", Now, 1);
        Product product = NewProduct();

        // Act
        Action act = () => document.AddLine(product, 0, new StockDocumentLineData { ProductId = product.Id, Quantity = 1m, UnitId = 1 });

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void CreateReversal_PostedDocument_CopiesLinesAndReferencesOriginal()
    {
        // Arrange
        StockDocument document = NewDeliveryWithLine().WithId(10);
        document.Confirm(() => "DOS-2026-000001", Now, 1);
        document.MarkPosted(Now, 1);

        // Act
        StockDocument reversal = document.CreateReversal(Today, authorUserId: 1, reason: "Грешно количество");

        // Assert
        Assert.Equal(DocumentType.Reversal, reversal.Type);
        Assert.Equal(DocumentStatus.Draft, reversal.Status);
        Assert.Equal(10, reversal.ReferenceDocumentId);
        Assert.Equal(document.Lines.Single().BaseQuantity, reversal.Lines.Single().BaseQuantity);
    }

    [Fact]
    public void MarkReversed_AlreadyReversed_ThrowsDomainException()
    {
        // Arrange
        StockDocument document = NewDeliveryWithLine();
        document.Confirm(() => "DOS-2026-000001", Now, 1);
        document.MarkPosted(Now, 1);
        document.MarkReversed(11);

        // Act
        Action act = () => document.MarkReversed(12);

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void Next_NewYearSequence_StartsFromOne()
    {
        // Arrange
        var sequence = new DocumentNumberSequence(DocumentType.Transfer, 2027);

        // Act
        string first = sequence.Next();
        string second = sequence.Next();

        // Assert
        Assert.Equal("TRF-2027-000001", first);
        Assert.Equal("TRF-2027-000002", second);
    }

    [Fact]
    public void Rules_AllDocumentTypes_HaveUniquePrefixes()
    {
        // Arrange
        DocumentType[] types = Enum.GetValues<DocumentType>();

        // Act
        var prefixes = types.Select(t => DocumentTypeRules.For(t).Prefix).ToList();

        // Assert
        Assert.Equal(types.Length, prefixes.Distinct(StringComparer.Ordinal).Count());
    }

    private static Product NewProduct() => new Product("P1", "Артикул", baseUnitId: 1, categoryId: null).WithId(5);

    private static StockDocument NewDelivery() =>
        new(DocumentType.SupplierDelivery, Today, sourceWarehouseId: null, targetWarehouseId: 1, partnerId: 3, authorUserId: 1);

    private static StockDocument NewDeliveryWithLine()
    {
        StockDocument document = NewDelivery();
        Product product = NewProduct();
        document.AddLine(product, 0, new StockDocumentLineData { ProductId = product.Id, Quantity = 4m, UnitId = 1, UnitPrice = 2m });
        return document;
    }
}
