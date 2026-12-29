using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Warehouse.Application.Labels;
using Warehouse.Domain.Common;
using Warehouse.Domain.Settings;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Application;

/// <summary>Баркодове Code 128 и EAN-13, шаблони и подготовка на етикети.</summary>
public sealed class LabelsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Ean13_CheckDigit_MatchesKnownExample()
    {
        // Act
        int check = BarcodeEncoder.Ean13CheckDigit("400638133393");

        // Assert
        Assert.Equal(1, check);
    }

    [Fact]
    public void Ean13_Encode_HasGuardsAndFirstDigitParity()
    {
        // Act
        BarcodePattern pattern = BarcodeEncoder.Encode("4006381333931", BarcodeSymbology.Ean13);

        // Assert
        string bits = Bits(pattern);
        Assert.Equal(95, pattern.Width);
        Assert.StartsWith("101", bits, StringComparison.Ordinal);
        Assert.EndsWith("101", bits, StringComparison.Ordinal);
        Assert.Equal("01010", bits.Substring(45, 5));
        // Първа цифра 4 → набори LGLLGG: втората цифра (0) е в набор L, третата (0) – в набор G.
        Assert.Equal("0001101", bits.Substring(3, 7));
        Assert.Equal("0100111", bits.Substring(10, 7));
        // Последната цифра (1) е в набор R.
        Assert.Equal("1100110", bits.Substring(85, 7));
    }

    [Fact]
    public void Ean13_WrongCheckDigit_IsRejected()
    {
        // Act
        void Act() => BarcodeEncoder.Encode("4006381333932", BarcodeSymbology.Ean13);

        // Assert
        Assert.Throws<DomainException>(Act);
    }

    [Fact]
    public void Code128_SetB_EncodesStartDataChecksumAndStop()
    {
        // Act
        BarcodePattern pattern = BarcodeEncoder.Encode("ABC", BarcodeSymbology.Code128);

        // Assert
        string bits = Bits(pattern);
        // Старт B + 3 знака + контролна сума по 11 модула и стоп от 13 модула.
        Assert.Equal((5 * 11) + 13, pattern.Width);
        Assert.Equal("11010010000", bits[..11]);
        // Контролна сума: (104 + 33·1 + 34·2 + 35·3) mod 103 = 1 → шарка 222122.
        Assert.Equal("11001101100", bits.Substring(44, 11));
        Assert.Equal("1100011101011", bits[^13..]);
    }

    [Fact]
    public void Code128_EvenDigits_UsesSetC()
    {
        // Act
        BarcodePattern pattern = BarcodeEncoder.Encode("123456", BarcodeSymbology.Code128);

        // Assert
        Assert.Equal((5 * 11) + 13, pattern.Width);
        Assert.Equal("11010011100", Bits(pattern)[..11]);
    }

    [Fact]
    public void Code128_Cyrillic_IsRejected()
    {
        // Act
        void Act() => BarcodeEncoder.Encode("АРТ-1", BarcodeSymbology.Code128);

        // Assert
        Assert.Throws<DomainException>(Act);
    }

    [Theory]
    [InlineData("400638133393", BarcodeSymbology.Ean13, "4006381333931")]
    [InlineData("4006381333931", BarcodeSymbology.Ean13, "4006381333931")]
    [InlineData("4006381333932", BarcodeSymbology.Code128, "4006381333932")]
    [InlineData("P-001", BarcodeSymbology.Code128, "P-001")]
    public void Auto_ChoosesEan13OnlyForValidNumbers(string value, BarcodeSymbology expected, string text)
    {
        // Act
        BarcodePattern pattern = BarcodeEncoder.Encode(value, BarcodeSymbology.Auto);

        // Assert
        Assert.Equal(expected, pattern.Symbology);
        Assert.Equal(text, pattern.Text);
    }

    [Fact]
    public async Task Build_ForProductWithBarcode_RepeatsCopiesWithPriceBatchAndBarcode()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct, code: "L1");
        await scenario.Products.AddBarcodeAsync(productId, "4006381333931", null, isPrimary: true, Ct);
        ILabelService labels = scenario.Host.Get<ILabelService>();
        LabelTemplateDto template = Assert.Single(await labels.GetTemplatesAsync(Ct));

        // Act
        LabelSheet sheet = await labels.BuildAsync(template, new[] { new LabelItemRequest(productId, 2, "LOT-7", new DateOnly(2027, 3, 1)) }, Ct);

        // Assert
        Assert.Equal(2, sheet.Labels.Count);
        LabelData label = sheet.Labels[0];
        Assert.Equal("L1", label.ProductCode);
        Assert.Equal("15,00 €", label.PriceText);
        Assert.Equal("LOT-7", label.BatchNumber);
        Assert.Equal(BarcodeSymbology.Ean13, label.Barcode?.Symbology);
    }

    [Fact]
    public async Task Build_ProductCodeWithCyrillic_ReturnsLabelWithoutBarcodeAndReason()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        // Без автоматичен баркод етикетът използва кода на артикула, а кирилицата не може да се кодира.
        await scenario.SetSettingAsync(SettingKeys.AutoBarcode, "false", Ct);
        long productId = await scenario.CreateProductAsync(Ct, code: "АРТ1");
        ILabelService labels = scenario.Host.Get<ILabelService>();
        LabelTemplateDto template = (await labels.GetTemplatesAsync(Ct))[0];

        // Act
        LabelSheet sheet = await labels.BuildAsync(template, new[] { new LabelItemRequest(productId, 1) }, Ct);

        // Assert
        LabelData label = Assert.Single(sheet.Labels);
        Assert.Null(label.Barcode);
        Assert.NotNull(label.BarcodeError);
    }

    [Fact]
    public async Task Templates_SaveSheetTemplate_BecomesDefaultAndRejectsOversizedSheet()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        ILabelService labels = scenario.Host.Get<ILabelService>();
        var layout = new LabelLayout { SheetColumns = 3, SheetRows = 8, SheetMarginMm = 5m, Barcode = BarcodeSymbology.Code128 };
        var oversized = new LabelTemplateModel(null, 0, "Твърде голям", 70m, 40m, layout, false);

        // Act
        long id = await labels.SaveTemplateAsync(new LabelTemplateModel(null, 0, "A4 3×8", 66m, 35m, layout, false), Ct);
        var templates = await labels.GetTemplatesAsync(Ct);
        Task Oversized() => labels.SaveTemplateAsync(oversized, Ct);

        // Assert
        LabelTemplateDto saved = Assert.Single(templates);
        Assert.Equal(id, saved.Id);
        Assert.True(saved.IsDefault);
        Assert.Equal(BarcodeSymbology.Code128, saved.Layout.Barcode);
        Assert.Equal(3, saved.Layout.SheetColumns);
        await Assert.ThrowsAsync<DomainException>(Oversized);
    }

    [Fact]
    public async Task DocumentItems_UseLineQuantityBatchAndExpiry()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct, batches: true, expiry: true);
        (long documentId, _) = await scenario.DraftAsync(scenario.Delivery(), Ct, new Warehouse.Application.Documents.DocumentLineModel
        {
            ProductId = productId,
            Quantity = 3m,
            UnitPrice = 1m,
            BatchNumber = "B-1",
            ExpiryDate = new DateOnly(2027, 1, 31),
        });

        // Act
        var items = await scenario.Host.Get<ILabelService>().GetDocumentItemsAsync(documentId, Ct);

        // Assert
        LabelItemDto item = Assert.Single(items);
        Assert.Equal(3, item.Copies);
        Assert.Equal("B-1", item.BatchNumber);
        Assert.Equal(new DateOnly(2027, 1, 31), item.ExpiryDate);
    }

    private static string Bits(BarcodePattern pattern) => new(pattern.Modules.Select(m => m ? '1' : '0').ToArray());
}
