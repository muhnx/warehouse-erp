using System.Threading;
using System.Threading.Tasks;
using Warehouse.Application.Common;

namespace Warehouse.Application.Catalog;

/// <summary>Номенклатура на артикулите: карта, мерни единици, баркодове, цени и активност.</summary>
public interface IProductService
{
    Task<PagedResult<ProductListItemDto>> SearchAsync(ProductSearch search, PageRequest page, CancellationToken cancellationToken = default);

    Task<ProductDetailsDto> GetAsync(long productId, CancellationToken cancellationToken = default);

    /// <summary>Търсене по баркод при сканиране. Връща null, ако баркодът не е намерен.</summary>
    Task<BarcodeLookupDto?> FindByBarcodeAsync(string barcode, CancellationToken cancellationToken = default);

    /// <summary>Кодът, който ще получи нов артикул, ако полето „Код“ остане празно (само за показване).</summary>
    Task<string> SuggestCodeAsync(CancellationToken cancellationToken = default);

    /// <summary>Баркодът, който ще получи нов артикул без въведен баркод, или null, ако автоматичният баркод е изключен.</summary>
    Task<string?> SuggestBarcodeAsync(CancellationToken cancellationToken = default);

    /// <summary>Добавя на съществуващ артикул автоматичен вътрешен EAN-13 баркод и го връща. Става основен, ако артикулът няма друг.</summary>
    Task<string> GenerateBarcodeAsync(long productId, CancellationToken cancellationToken = default);

    /// <summary>Създава артикул. Ако <see cref="ProductEditModel.Code"/> е празен, кодът се генерира автоматично.</summary>
    Task<long> CreateAsync(ProductEditModel model, decimal purchasePrice, decimal salePrice, CancellationToken cancellationToken = default);

    Task UpdateAsync(long productId, long expectedVersion, ProductEditModel model, CancellationToken cancellationToken = default);

    Task ChangePricesAsync(long productId, long expectedVersion, decimal purchasePrice, decimal salePrice, string? reason, CancellationToken cancellationToken = default);

    Task AddUnitAsync(long productId, long unitId, decimal factor, bool isDefaultForPurchase, bool isDefaultForSale, CancellationToken cancellationToken = default);

    Task RemoveUnitAsync(long productId, long unitId, CancellationToken cancellationToken = default);

    Task AddBarcodeAsync(long productId, string barcode, long? productUnitId, bool isPrimary, CancellationToken cancellationToken = default);

    Task RemoveBarcodeAsync(long productId, string barcode, CancellationToken cancellationToken = default);

    Task SetPrimaryBarcodeAsync(long productId, string barcode, CancellationToken cancellationToken = default);

    Task SetActiveAsync(long productId, long expectedVersion, bool isActive, CancellationToken cancellationToken = default);

    /// <summary>
    /// Изтрива артикул, който никога не е участвал в документи, движения, наличности, партиди, серийни номера,
    /// резервации или инвентаризации. Използван артикул не може да се изтрие, за да се запази историята: той се деактивира.
    /// </summary>
    Task DeleteAsync(long productId, long expectedVersion, CancellationToken cancellationToken = default);
}
