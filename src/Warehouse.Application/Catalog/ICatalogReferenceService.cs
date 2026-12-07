using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Warehouse.Application.Catalog;

/// <summary>Категории (йерархия без цикли), мерни единици и данъчни групи.</summary>
public interface ICatalogReferenceService
{
    Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(bool includeInactive, CancellationToken cancellationToken = default);

    Task<long> CreateCategoryAsync(string name, long? parentId, string? description, CancellationToken cancellationToken = default);

    Task UpdateCategoryAsync(long categoryId, long expectedVersion, string name, string? description, long? parentId, CancellationToken cancellationToken = default);

    Task SetCategoryActiveAsync(long categoryId, long expectedVersion, bool isActive, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<UnitOfMeasureDto>> GetUnitsAsync(bool includeInactive, CancellationToken cancellationToken = default);

    /// <summary>Потребителска мерна единица (кашон, палет, пакет и др.).</summary>
    Task<long> CreateUnitAsync(string code, string name, int decimalPlaces, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TaxGroupDto>> GetTaxGroupsAsync(CancellationToken cancellationToken = default);
}
