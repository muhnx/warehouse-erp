using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Warehouse.Application.Common;
using Warehouse.Application.Partners;
using Warehouse.Application.Sales;
using Warehouse.Application.Settings;
using Warehouse.Application.Warehousing;
using Warehouse.Desktop.Services;
using Warehouse.Desktop.Tests.Fakes;
using Warehouse.Desktop.ViewModels.Sales;
using Warehouse.Domain.Common;
using Xunit;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.Tests;

/// <summary>Екран „Продажба“: сканиране, избор от списъка, количества и запис.</summary>
public sealed class SaleViewModelTests
{
    private static readonly SaleItemDto Milk = new(1, "ART-00001", "Прясно мляко 1 л", 1, "бр", 1m, 0, 2.00m, 20m, 10m, false, null, null);
    private static readonly SaleItemDto Yogurt = Milk with { ProductId = 2, Code = "ART-00002", Name = "Кисело мляко 400 г", UnitPrice = 1.25m };

    private readonly FakeSales _sales = new();
    private readonly CurrentUserContext _user = new();
    private readonly TestServices _services = new(Code(Resources.Issues, Operations.Edit), Code(Resources.Issues, Operations.Post), Code(Resources.Partners, Operations.View));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Scan_SameBarcodeTwice_IncreasesQuantityAndF9SavesEverythingAtOnce()
    {
        // Arrange
        SaleViewModel sale = await CreateAsync();

        // Act
        await ScanAsync(sale, "380001");
        await ScanAsync(sale, "380001");
        await ScanAsync(sale, "380002");
        string total = sale.TotalText;
        await sale.SellCommand.ExecuteAsync(null);

        // Assert: 2 × 2,00 + 1,25 = 5,25 без ДДС, 6,30 с ДДС
        Assert.Equal(6.30m.ToString("N2", System.Globalization.CultureInfo.CurrentCulture) + " EUR", total);
        SaleModel sold = Assert.Single(_sales.Sold);
        Assert.Equal((10L, null), (sold.WarehouseId, sold.CustomerId));
        Assert.Equal((1L, 2m), (sold.Lines[0].ProductId, sold.Lines[0].Quantity));
        Assert.Equal((2L, 1m), (sold.Lines[1].ProductId, sold.Lines[1].Quantity));
        Assert.True(sale.IsEmpty);
        Assert.Contains("PRD-1", sale.LastSaleText, StringComparison.Ordinal);
        Assert.Empty(_services.Dialogs.Confirmations);
    }

    [Fact]
    public async Task Scan_NextCodeBeforePreviousIsFound_LosesNothing()
    {
        // Arrange
        SaleViewModel sale = await CreateAsync();
        _sales.Gate = new TaskCompletionSource();

        // Act: вторият код идва, докато първият още се търси
        Task first = ScanAsync(sale, "380001");
        Task second = ScanAsync(sale, "380002");
        _sales.Gate.SetResult();
        await Task.WhenAll(first, second);

        // Assert
        Assert.Collection(sale.Lines, l => Assert.Equal(1L, l.Item.ProductId), l => Assert.Equal(2L, l.Item.ProductId));
    }

    [Fact]
    public async Task Typing_ShowsMatches_ArrowAndEnterAddSelected()
    {
        // Arrange
        SaleViewModel sale = await CreateAsync();

        // Act
        sale.SearchText = "мляко";
        await sale.PendingSearch;
        int shown = sale.Suggestions.Count;
        sale.MoveSelectionCommand.Execute("1");
        await sale.AddCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal(2, shown);
        Assert.Equal(2L, Assert.Single(sale.Lines).Item.ProductId);
        Assert.Equal(string.Empty, sale.SearchText);
        Assert.False(sale.HasSuggestions);
    }

    [Fact]
    public async Task Enter_WithSeveralMatches_ShowsListInsteadOfGuessing()
    {
        // Arrange
        SaleViewModel sale = await CreateAsync();

        // Act
        await ScanAsync(sale, "мляко");

        // Assert
        Assert.True(sale.IsEmpty);
        Assert.Equal(2, sale.Suggestions.Count);
        Assert.Equal("мляко", sale.SearchText);
    }

    [Fact]
    public async Task UnknownBarcode_ShowsMessageWithoutDialog()
    {
        // Arrange
        SaleViewModel sale = await CreateAsync();

        // Act
        await ScanAsync(sale, "999");

        // Assert
        Assert.Contains("999", sale.Message, StringComparison.Ordinal);
        Assert.Empty(_services.Dialogs.Warnings);
        Assert.False(sale.SellCommand.CanExecute(null));
    }

    [Fact]
    public async Task Sell_Refused_KeepsCart()
    {
        // Arrange
        SaleViewModel sale = await CreateAsync();
        await ScanAsync(sale, "380001");
        _sales.Error = new DomainException("Недостатъчна наличност");

        // Act
        await sale.SellCommand.ExecuteAsync(null);

        // Assert
        Assert.Single(_services.Errors.Handled);
        Assert.Single(sale.Lines);
        Assert.Null(sale.LastSaleText);
        Assert.True(sale.SellCommand.CanExecute(null));
    }

    [Fact]
    public async Task Cart_SurvivesOtherScreens_ButNotAnotherUser()
    {
        // Arrange
        SaleViewModel sale = await CreateAsync();
        await ScanAsync(sale, "380001");

        // Act
        await sale.LoadAsync(Ct);
        int afterReturn = sale.Lines.Count;
        _user.SignIn(2, "maria");
        await sale.LoadAsync(Ct);

        // Assert
        Assert.Equal(1, afterReturn);
        Assert.True(sale.IsEmpty);
    }

    [Theory]
    [InlineData("3", 0, true)]
    [InlineData("1,5", 0, false)]
    [InlineData("1,5", 3, true)]
    [InlineData("1.5", 3, true)]
    [InlineData("0", 0, false)]
    [InlineData("-2", 0, false)]
    [InlineData("", 0, false)]
    [InlineData("абв", 0, false)]
    public void Quantity_IsValidatedForUnit(string text, int decimals, bool valid)
    {
        // Arrange
        var line = new SaleLineViewModel(Milk with { BaseDecimalPlaces = decimals });

        // Act
        line.QuantityText = text;

        // Assert
        Assert.Equal(valid, line.Quantity is not null);
        Assert.Equal(valid, line.Warning is null);
    }

    [Fact]
    public void Quantity_OverAvailable_ShowsWarning()
    {
        // Arrange
        var line = new SaleLineViewModel(Milk);

        // Act
        line.QuantityText = "11";

        // Assert
        Assert.Contains("10", line.Warning, StringComparison.Ordinal);
    }

    private static Task ScanAsync(SaleViewModel sale, string code)
    {
        sale.SearchText = code;
        return sale.AddCommand.ExecuteAsync(null);
    }

    private async Task<SaleViewModel> CreateAsync()
    {
        _user.SignIn(1, "admin");
        var sale = new SaleViewModel(_services.Services, _sales, new FakePartners(), new FakeWarehouses(), new FakeSettings(), _user,
            () => throw new NotSupportedException());
        await sale.LoadAsync(Ct);
        return sale;
    }

    private sealed class FakeSales : ISaleService
    {
        public List<SaleModel> Sold { get; } = new();

        public Exception? Error { get; set; }

        public TaskCompletionSource? Gate { get; set; }

        public async Task<IReadOnlyList<SaleItemDto>> FindItemsAsync(string text, long warehouseId, CancellationToken cancellationToken = default)
        {
            if (Gate is not null)
            {
                await Gate.Task;
            }

            return text switch
            {
                "380001" => new[] { Milk },
                "380002" => new[] { Yogurt },
                "мляко" => new[] { Milk, Yogurt },
                _ => Array.Empty<SaleItemDto>(),
            };
        }

        public Task<SaleResultDto> SellAsync(SaleModel sale, CancellationToken cancellationToken = default)
        {
            if (Error is not null)
            {
                throw Error;
            }

            Sold.Add(sale);
            return Task.FromResult(new SaleResultDto(1, "PRD-1", true));
        }
    }

    private sealed class FakePartners : IPartnerService
    {
        public Task<PagedResult<PartnerListItemDto>> SearchAsync(PartnerSearch search, PageRequest page, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PagedResult<PartnerListItemDto>(
                new[] { new PartnerListItemDto(5, "K-0001", "Магазин ЕООД", null, null, null, false, true, true, 1) }, 1, 0, 500));

        public Task<PartnerDetailsDto> GetAsync(long partnerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<string> SuggestCodeAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<long> CreateAsync(PartnerEditModel model, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task UpdateAsync(long partnerId, long expectedVersion, PartnerEditModel model, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SetActiveAsync(long partnerId, long expectedVersion, bool isActive, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task DeleteAsync(long partnerId, long expectedVersion, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
    private sealed class FakeWarehouses : IWarehouseService
    {
        public Task<IReadOnlyList<WarehouseDto>> GetWarehousesAsync(bool includeInactive, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<WarehouseDto>>(new[] { new WarehouseDto(10, "MAIN", "Основен склад", null, null, true, 1) });

        public Task<string> SuggestWarehouseCodeAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<long> CreateWarehouseAsync(WarehouseEditModel model, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task UpdateWarehouseAsync(long warehouseId, long expectedVersion, WarehouseEditModel model, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SetWarehouseActiveAsync(long warehouseId, long expectedVersion, bool isActive, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task DeleteWarehouseAsync(long warehouseId, long expectedVersion, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<StorageLocationDto>> GetLocationsAsync(long warehouseId, bool includeInactive, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<string> SuggestLocationCodeAsync(long warehouseId, long? parentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<long> CreateLocationAsync(long warehouseId, long? parentId, string code, string? name, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task RenameLocationAsync(long locationId, long expectedVersion, string? name, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SetLocationActiveAsync(long locationId, long expectedVersion, bool isActive, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task DeleteLocationAsync(long locationId, long expectedVersion, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<long>> GetAllowedUsersAsync(long warehouseId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SetAllowedUsersAsync(long warehouseId, IReadOnlyCollection<long> userIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FakeSettings : ISettingsService
    {
        public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult<string?>("EUR");

        public Task SetAsync(string key, string value, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
