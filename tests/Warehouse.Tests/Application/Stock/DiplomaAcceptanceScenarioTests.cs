using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Warehouse.Application.Documents;
using Warehouse.Application.Reports;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Application.Stock;

/// <summary>
/// Приемни тестове по заданието на дипломния проект: контролният пример 0 → +20 → −7 = 13 с отказ за още 14,
/// отхвърляне на неположителни количества и справката за движенията за период.
/// </summary>
public sealed class DiplomaAcceptanceScenarioTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ControlExample_Zero_Plus20_Minus7_Leaves13_AndIssuing14MoreIsRejectedWithoutChange()
    {
        // Arrange: нов артикул с начална наличност нула.
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        Assert.Equal(0m, (await scenario.TotalsAsync(productId, Ct)).Quantity);

        // Act 1: доставка на 20 бр. и изписване на 7 бр.
        await scenario.ReceiveAsync(productId, 20m, 1.50m, Ct);
        await scenario.IssueAsync(productId, 7m, Ct);

        // Assert 1: остават 13 бр.
        Assert.Equal(13m, (await scenario.TotalsAsync(productId, Ct)).Quantity);

        // Act 2: опит за изписване на още 14 бр.
        (long documentId, long version) = await scenario.DraftAsync(
            scenario.InternalIssue(), Ct, new DocumentLineModel { ProductId = productId, Quantity = 14m });
        DomainException error = await Assert.ThrowsAsync<DomainException>(() => scenario.Posting.PostAsync(documentId, version, Ct));

        // Assert 2: отказ с ясно съобщение, документът не е приключен и остатъкът е непроменен.
        Assert.Contains("Недостатъчна наличност", error.Message, StringComparison.Ordinal);
        Assert.NotEqual(DocumentStatus.Posted, (await scenario.Documents.GetAsync(documentId, Ct)).Status);
        (decimal quantity, decimal value, _) = await scenario.TotalsAsync(productId, Ct);
        Assert.Equal(13m, quantity);
        Assert.Equal(19.50m, value);
        Assert.Equal(2, (await scenario.Stock.GetMovementsAsync(productId, null, null, null, Ct)).Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task DocumentLine_NonPositiveQuantity_IsRejectedAndStockIsUnchanged(int quantity)
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        long documentId = await scenario.Documents.CreateDraftAsync(scenario.Delivery(), Ct);
        long version = (await scenario.Documents.GetAsync(documentId, Ct)).Version;

        // Act
        Task AddLine() => scenario.Documents.AddLineAsync(
            documentId, version, new DocumentLineModel { ProductId = productId, Quantity = quantity, UnitPrice = 1m }, Ct);

        // Assert
        DomainException error = await Assert.ThrowsAsync<DomainException>(AddLine);
        Assert.Contains("Количество", error.Message, StringComparison.Ordinal);
        Assert.Empty((await scenario.Documents.GetAsync(documentId, Ct)).Lines);
        Assert.Equal(0m, (await scenario.TotalsAsync(productId, Ct)).Quantity);
    }

    [Fact]
    public async Task MovementsReport_ForPeriod_ShowsOnlyMovementsInsideThePeriod()
    {
        // Arrange: доставка преди периода, доставка и изписване в периода.
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        DateOnly periodStart = StockScenario.Today.AddDays(-3);
        await scenario.PostAsync(scenario.Delivery() with { DocumentDate = periodStart.AddDays(-5) }, Ct,
            new DocumentLineModel { ProductId = productId, Quantity = 5m, UnitPrice = 1m });
        await scenario.ReceiveAsync(productId, 20m, 1m, Ct);
        await scenario.IssueAsync(productId, 7m, Ct);

        // Act
        ReportTable table = await scenario.Host.Get<IReportService>().RunAsync(
            "product-movements",
            new ReportParameters { ProductId = productId, FromDate = periodStart, ToDate = StockScenario.Today },
            Ct);

        // Assert
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal(20m, table.Rows.Sum(r => (decimal)r[table.IndexOf("in")]!));
        Assert.Equal(7m, table.Rows.Sum(r => (decimal)r[table.IndexOf("out")]!));
    }
}
