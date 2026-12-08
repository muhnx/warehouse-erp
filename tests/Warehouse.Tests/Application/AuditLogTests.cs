using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Audit;
using Warehouse.Application.Authentication;
using Warehouse.Application.Common;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Application;

/// <summary>Етап 7: търсене в журнала и проверка на веригата от контролни суми.</summary>
public sealed class AuditLogTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Search_FiltersByActionTextAndDate_AndFormatsValues()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        await scenario.CreateProductAsync(Ct, code: "AUD-1");
        await scenario.Host.Get<IAuthenticationService>().SignInAsync("nobody", "Wrong-Pass-1", Ct);
        IAuditLogService audit = scenario.Host.Get<IAuditLogService>();

        // Act
        PagedResult<AuditLogItemDto> created = await audit.SearchAsync(new AuditSearch { Action = AuditActions.Create, Text = "AUD-1" }, new PageRequest(), Ct);
        PagedResult<AuditLogItemDto> failed = await audit.SearchAsync(new AuditSearch { Action = AuditActions.LoginFailed }, new PageRequest(), Ct);
        PagedResult<AuditLogItemDto> future = await audit.SearchAsync(new AuditSearch { From = StockScenario.Today.AddDays(1) }, new PageRequest(), Ct);
        AuditFilterOptions options = await audit.GetFilterOptionsAsync(Ct);

        // Assert
        AuditLogItemDto product = Assert.Single(created.Items);
        Assert.Equal("tester", product.UserName);
        Assert.Equal("TEST-PC", product.MachineName);
        Assert.NotNull(product.SessionId);
        Assert.Contains("AUD-1", product.NewValues, StringComparison.Ordinal);
        Assert.Contains(Environment.NewLine, product.NewValues, StringComparison.Ordinal);
        Assert.Single(failed.Items);
        Assert.Empty(future.Items);
        Assert.Contains(AuditActions.Create, options.Actions);
        Assert.Contains(AuditActions.LoginFailed, options.Actions);
    }

    [Fact]
    public async Task Search_TextWithLikeWildcards_IsMatchedLiterally()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        await scenario.CreateProductAsync(Ct, code: "A%B");
        await scenario.CreateProductAsync(Ct, code: "AXB");
        IAuditLogService audit = scenario.Host.Get<IAuditLogService>();

        // Act
        PagedResult<AuditLogItemDto> result = await audit.SearchAsync(new AuditSearch { Action = AuditActions.Create, Text = "A%B" }, new PageRequest(), Ct);

        // Assert
        AuditLogItemDto item = Assert.Single(result.Items);
        Assert.Contains("A%B", item.NewValues, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Verify_IntactChain_IsValid()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 5m, 2m, Ct);

        // Act
        AuditVerificationResult result = await scenario.Host.Get<IAuditLogService>().VerifyAsync(Ct);

        // Assert
        Assert.True(result.IsValid, result.Message);
        Assert.True(result.CheckedCount >= 3);
    }

    [Fact]
    public async Task Verify_RecordChangedBypassingTriggers_IsDetected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        await scenario.CreateProductAsync(Ct, code: "TAMPER");
        long tamperedId;
        await using (WarehouseDbContext context = await scenario.OpenContextAsync(Ct))
        {
            tamperedId = await context.AuditLogs.Where(a => a.Action == AuditActions.Create).Select(a => a.Id).FirstAsync(Ct);
            // Злонамерена промяна директно във файла: защитният тригер се премахва временно.
            await context.Database.ExecuteSqlRawAsync("DROP TRIGGER \"TR_AuditLogs_NoUpdate\";", Ct);
            await context.Database.ExecuteSqlAsync($"UPDATE AuditLogs SET UserName = 'someone-else' WHERE Id = {tamperedId};", Ct);
        }

        // Act
        AuditVerificationResult result = await scenario.Host.Get<IAuditLogService>().VerifyAsync(Ct);

        // Assert
        Assert.False(result.IsValid);
        Assert.Equal(tamperedId, result.FirstInvalidId);
    }
}
