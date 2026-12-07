using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Catalog;
using Warehouse.Application.Documents;
using Warehouse.Application.Inventory;
using Warehouse.Application.Partners;
using Warehouse.Application.Posting;
using Warehouse.Application.Settings;
using Warehouse.Application.Stock;
using Warehouse.Application.Warehousing;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Settings;
using Warehouse.Domain.Stock;
using Warehouse.Domain.Warehousing;
using WarehouseEntity = Warehouse.Domain.Warehousing.Warehouse;
using Warehouse.Infrastructure.Persistence;

namespace Warehouse.Tests.TestSupport;

/// <summary>Помощник за интеграционните тестове на складовите операции: инициализирана база и кратки методи за документи.</summary>
public sealed class StockScenario : IAsyncDisposable
{
    private int _productCounter;

    private StockScenario(TestHost host, long mainWarehouseId, long pieceUnitId, long kilogramUnitId, long supplierId, long customerId)
    {
        Host = host;
        MainWarehouseId = mainWarehouseId;
        PieceUnitId = pieceUnitId;
        KilogramUnitId = kilogramUnitId;
        SupplierId = supplierId;
        CustomerId = customerId;
    }

    public static readonly DateOnly Today = new(2026, 12, 7);

    public TestHost Host { get; }

    public long MainWarehouseId { get; }

    public long PieceUnitId { get; }

    public long KilogramUnitId { get; }

    public long SupplierId { get; }

    public long CustomerId { get; }

    public IProductService Products => Host.Get<IProductService>();

    public IDocumentService Documents => Host.Get<IDocumentService>();

    public IStockPostingService Posting => Host.Get<IStockPostingService>();

    public IStockQueryService Stock => Host.Get<IStockQueryService>();

    public IWarehouseService Warehouses => Host.Get<IWarehouseService>();

    public IInventoryService Inventory => Host.Get<IInventoryService>();

    public static async Task<StockScenario> CreateAsync(CancellationToken cancellationToken)
    {
        var host = new TestHost();
        long mainId;
        long pieceId;
        long kilogramId;
        await using (WarehouseDbContext context = await host.CreateInitializedContextAsync(cancellationToken))
        {
            mainId = await context.Warehouses.Where(w => w.Code == WarehouseEntity.MainWarehouseCode).Select(w => w.Id).SingleAsync(cancellationToken);
            pieceId = await context.UnitsOfMeasure.Where(u => u.Code == "бр").Select(u => u.Id).SingleAsync(cancellationToken);
            kilogramId = await context.UnitsOfMeasure.Where(u => u.Code == "кг").Select(u => u.Id).SingleAsync(cancellationToken);
        }

        IPartnerService partners = host.Get<IPartnerService>();
        long supplierId = await partners.CreateAsync(
            new PartnerEditModel { Code = "D001", Type = PartnerType.LegalEntity, Name = "Доставчик ООД", IsSupplier = true }, cancellationToken);
        long customerId = await partners.CreateAsync(
            new PartnerEditModel { Code = "K001", Type = PartnerType.LegalEntity, Name = "Клиент ЕООД", IsCustomer = true }, cancellationToken);
        return new StockScenario(host, mainId, pieceId, kilogramId, supplierId, customerId);
    }

    public Task SetSettingAsync(string key, string value, CancellationToken cancellationToken) =>
        Host.Get<ISettingsService>().SetAsync(key, value, cancellationToken);

    public Task UseFifoAsync(CancellationToken cancellationToken) =>
        SetSettingAsync(SettingKeys.ValuationMethod, nameof(ValuationMethod.Fifo), cancellationToken);

    public Task<long> CreateProductAsync(
        CancellationToken cancellationToken,
        bool batches = false,
        bool serials = false,
        bool expiry = false,
        bool kilograms = false,
        string? code = null)
    {
        _productCounter++;
        return Products.CreateAsync(
            new ProductEditModel
            {
                Code = code ?? $"P{_productCounter:000}",
                Name = $"Артикул {_productCounter}",
                BaseUnitId = kilograms ? KilogramUnitId : PieceUnitId,
                TracksBatches = batches,
                TracksSerialNumbers = serials,
                TracksExpiry = expiry,
            },
            purchasePrice: 10m,
            salePrice: 15m,
            cancellationToken);
    }

    public Task<long> CreateWarehouseAsync(string code, CancellationToken cancellationToken) =>
        Warehouses.CreateWarehouseAsync(new WarehouseEditModel(code, $"Склад {code}", null, null), cancellationToken);

    /// <summary>Създава чернова с подадените редове и връща идентификатора и текущата версия.</summary>
    public async Task<(long Id, long Version)> DraftAsync(DocumentHeaderModel header, CancellationToken cancellationToken, params DocumentLineModel[] lines)
    {
        long id = await Documents.CreateDraftAsync(header, cancellationToken);
        foreach (DocumentLineModel line in lines)
        {
            long version = (await Documents.GetAsync(id, cancellationToken)).Version;
            await Documents.AddLineAsync(id, version, line, cancellationToken);
        }

        return (id, (await Documents.GetAsync(id, cancellationToken)).Version);
    }

    /// <summary>Създава и приключва документ. Връща идентификатора му.</summary>
    public async Task<long> PostAsync(DocumentHeaderModel header, CancellationToken cancellationToken, params DocumentLineModel[] lines)
    {
        (long id, long version) = await DraftAsync(header, cancellationToken, lines);
        await Posting.PostAsync(id, version, cancellationToken);
        return id;
    }

    public DocumentHeaderModel Delivery(long? warehouseId = null) => new()
    {
        Type = DocumentType.SupplierDelivery,
        DocumentDate = Today,
        TargetWarehouseId = warehouseId ?? MainWarehouseId,
        PartnerId = SupplierId,
    };

    public DocumentHeaderModel Sale(long? warehouseId = null) => new()
    {
        Type = DocumentType.Sale,
        DocumentDate = Today,
        SourceWarehouseId = warehouseId ?? MainWarehouseId,
        PartnerId = CustomerId,
    };

    public DocumentHeaderModel InternalIssue(long? warehouseId = null) => new()
    {
        Type = DocumentType.InternalIssue,
        DocumentDate = Today,
        SourceWarehouseId = warehouseId ?? MainWarehouseId,
    };

    public Task<long> ReceiveAsync(long productId, decimal quantity, decimal unitPrice, CancellationToken cancellationToken, long? warehouseId = null,
        long? locationId = null, string? batch = null, DateOnly? expiry = null, string? serial = null) =>
        PostAsync(Delivery(warehouseId), cancellationToken, new DocumentLineModel
        {
            ProductId = productId,
            Quantity = quantity,
            UnitPrice = unitPrice,
            TargetLocationId = locationId,
            BatchNumber = batch,
            ExpiryDate = expiry,
            Serial = serial,
        });

    public Task<long> IssueAsync(long productId, decimal quantity, CancellationToken cancellationToken, long? warehouseId = null) =>
        PostAsync(InternalIssue(warehouseId), cancellationToken, new DocumentLineModel { ProductId = productId, Quantity = quantity });

    /// <summary>Наличност на склада (всички места, партиди и статуси).</summary>
    public async Task<(decimal Quantity, decimal Value, decimal Reserved)> TotalsAsync(long productId, CancellationToken cancellationToken, long? warehouseId = null)
    {
        await using WarehouseDbContext context = await Host.Get<IDbContextFactory<WarehouseDbContext>>().CreateDbContextAsync(cancellationToken);
        long warehouse = warehouseId ?? MainWarehouseId;
        var balances = await context.StockBalances.AsNoTracking()
            .Where(b => b.ProductId == productId && b.WarehouseId == warehouse)
            .ToListAsync(cancellationToken);
        return (balances.Sum(b => b.Quantity), balances.Sum(b => b.TotalCost), balances.Sum(b => b.ReservedQuantity));
    }

    public async Task<WarehouseDbContext> OpenContextAsync(CancellationToken cancellationToken) =>
        await Host.Get<IDbContextFactory<WarehouseDbContext>>().CreateDbContextAsync(cancellationToken);

    public ValueTask DisposeAsync() => Host.DisposeAsync();
}
