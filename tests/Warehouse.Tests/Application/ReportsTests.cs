using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Common;
using Warehouse.Application.Preferences;
using Warehouse.Application.Reports;
using Warehouse.Domain.Security;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Tests.TestSupport;
using Xunit;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Tests.Application;

/// <summary>Справки, подредба с междинни суми, експорт и запазени филтри (етап 6).</summary>
public sealed class ReportsTests
{
    private static readonly string[] VisibleColumns = { "code", "quantity" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task StockCard_AfterDeliveryAndIssue_ShowsRunningBalanceAndClosingValue()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 10m, 2m, Ct);
        await scenario.IssueAsync(productId, 3m, Ct);

        // Act
        ReportTable table = await scenario.Host.Get<IReportService>().RunAsync("stock-card", new ReportParameters { ProductId = productId }, Ct);

        // Assert
        Assert.Equal(4, table.Rows.Count);
        object?[] closing = table.Rows[^1];
        Assert.Equal(7m, closing[table.IndexOf("balance")]);
        Assert.Equal(14m, closing[table.IndexOf("balanceValue")]);
        Assert.Equal(10m, table.Rows[1][table.IndexOf("in")]);
        Assert.Equal(3m, table.Rows[2][table.IndexOf("out")]);
    }

    [Fact]
    public async Task StockCard_WithoutProduct_IsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);

        // Act
        Task Act() => scenario.Host.Get<IReportService>().RunAsync("stock-card", new ReportParameters(), Ct);

        // Assert
        await Assert.ThrowsAsync<Warehouse.Domain.Common.DomainException>(Act);
    }

    [Fact]
    public async Task TurnoverSheet_ForPeriod_ReturnsOpeningInOutAndClosing()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 10m, 2m, Ct);
        await scenario.IssueAsync(productId, 3m, Ct);

        // Act
        ReportTable table = await scenario.Host.Get<IReportService>().RunAsync("turnover-sheet",
            new ReportParameters { FromDate = StockScenario.Today.AddDays(-1), ToDate = StockScenario.Today }, Ct);

        // Assert
        object?[] row = Assert.Single(table.Rows);
        Assert.Equal(0m, row[table.IndexOf("openingQuantity")]);
        Assert.Equal(10m, row[table.IndexOf("inQuantity")]);
        Assert.Equal(3m, row[table.IndexOf("outQuantity")]);
        Assert.Equal(7m, row[table.IndexOf("closingQuantity")]);
        Assert.Equal(14m, row[table.IndexOf("closingValue")]);
    }

    [Fact]
    public async Task CurrentStock_UserWithoutPricePermissions_HidesCostColumnsAndDeniesValueReport()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long productId = await scenario.CreateProductAsync(Ct);
        await scenario.ReceiveAsync(productId, 4m, 5m, Ct);
        long userId = await CreateUserWithPermissionsAsync(scenario, "viewer", Code(Resources.Reports, Operations.View));
        scenario.Host.SignInAs(userId, "viewer");
        IReportService reports = scenario.Host.Get<IReportService>();

        // Act
        ReportTable table = await reports.RunAsync("current-stock", new ReportParameters(), Ct);
        Task ValueReport() => reports.RunAsync("warehouse-value", new ReportParameters(), Ct);

        // Assert
        Assert.DoesNotContain(table.Columns, c => c.Sensitivity != PriceSensitivity.None);
        Assert.Equal(4m, Assert.Single(table.Rows)[table.IndexOf("quantity")]);
        await Assert.ThrowsAsync<AccessDeniedException>(ValueReport);
    }

    [Fact]
    public void Layout_GroupedByColumn_AddsGroupHeadersSubtotalsAndGrandTotal()
    {
        // Arrange
        var table = new ReportTable("Тест", new[]
        {
            ReportColumn.Text("warehouse", "Склад"), ReportColumn.Text("code", "Код"), ReportColumn.Quantity("quantity", "Количество"),
        }, new[]
        {
            new object?[] { "Б", "A1", 2m },
            new object?[] { "А", "A2", 3m },
            new object?[] { "Б", "A3", 5m },
        });

        // Act
        ReportView view = ReportLayout.Build(table, new ReportLayoutOptions("warehouse", "code"));

        // Assert
        Assert.Equal(
            new[]
            {
                ReportRowKind.GroupHeader, ReportRowKind.Data, ReportRowKind.Subtotal,
                ReportRowKind.GroupHeader, ReportRowKind.Data, ReportRowKind.Data, ReportRowKind.Subtotal,
                ReportRowKind.Total,
            },
            view.Rows.Select(r => r.Kind));
        Assert.Equal(3m, view.Rows[2].Values[2]);
        Assert.Equal(7m, view.Rows[6].Values[2]);
        Assert.Equal(10m, view.Rows[^1].Values[2]);
        Assert.Equal(3, view.DataRowCount);
    }

    [Theory]
    [InlineData(ExportFormat.Csv)]
    [InlineData(ExportFormat.Excel)]
    [InlineData(ExportFormat.Pdf)]
    public async Task Export_ReportView_ProducesValidFile(ExportFormat format)
    {
        // Arrange
        await using var host = new TestHost();
        await (await host.CreateInitializedContextAsync(Ct)).DisposeAsync();
        var table = new ReportTable("Наличност", new[] { ReportColumn.Text("name", "Артикул"), ReportColumn.Quantity("quantity", "Количество") },
            new[] { new object?[] { "Мляко; прясно", 1.5m }, new object?[] { "Сирене", 2m } }, "Към 07.12.2026");
        ReportView view = ReportLayout.Build(table);
        using var output = new MemoryStream();

        // Act
        await host.Get<IExportService>().ExportAsync(view, format, output, Ct);

        // Assert
        byte[] bytes = output.ToArray();
        Assert.NotEmpty(bytes);
        switch (format)
        {
            case ExportFormat.Csv:
                Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
                string text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
                Assert.Contains("Артикул;Количество", text, StringComparison.Ordinal);
                Assert.Contains("\"Мляко; прясно\"", text, StringComparison.Ordinal);
                break;
            case ExportFormat.Excel:
                using (var workbook = new XLWorkbook(new MemoryStream(bytes)))
                {
                    IXLWorksheet sheet = workbook.Worksheets.First();
                    Assert.Equal("Наличност", sheet.Cell(1, 1).GetString());
                    Assert.Contains(sheet.CellsUsed(), c => c.GetString() == "Сирене");
                }

                break;
            case ExportFormat.Pdf:
                Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
                break;
        }
    }

    [Fact]
    public async Task Preferences_SaveAndDeleteFilter_RoundTripsValues()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IUserPreferenceService preferences = scenario.Host.Get<IUserPreferenceService>();
        var filter = new SavedFilter("Склад 1", new System.Collections.Generic.Dictionary<string, string?> { ["warehouse"] = "1", ["text"] = null });

        // Act
        await preferences.SaveFilterAsync("report:current-stock", filter, Ct);
        await preferences.SaveVisibleColumnsAsync("report:current-stock", VisibleColumns, Ct);
        ViewPreferences saved = await preferences.GetAsync("report:current-stock", Ct);
        await preferences.DeleteFilterAsync("report:current-stock", "Склад 1", Ct);
        ViewPreferences afterDelete = await preferences.GetAsync("report:current-stock", Ct);

        // Assert
        SavedFilter loaded = Assert.Single(saved.Filters);
        Assert.Equal("1", loaded.Values["warehouse"]);
        Assert.Equal(VisibleColumns, saved.VisibleColumns);
        Assert.Empty(afterDelete.Filters);
    }

    private static async Task<long> CreateUserWithPermissionsAsync(StockScenario scenario, string userName, params string[] permissionCodes)
    {
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        var role = new Role("Роля " + userName, null, grantsAllWarehouses: true);
        foreach (long permissionId in await context.Permissions.Where(p => permissionCodes.Contains(p.Code)).Select(p => p.Id).ToListAsync(Ct))
        {
            role.Grant(permissionId);
        }

        context.Roles.Add(role);
        await context.SaveChangesAsync(Ct);
        var user = new User(userName, "Тестов потребител", scenario.Host.Get<IPasswordHasher>().Hash("Viewer-Pass-2026!"), mustChangePassword: false);
        user.AssignRole(role.Id);
        context.Users.Add(user);
        await context.SaveChangesAsync(Ct);
        return user.Id;
    }
}
