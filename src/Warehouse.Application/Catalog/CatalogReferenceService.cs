using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Audit;
using Warehouse.Application.Common;
using Warehouse.Application.Security;
using Warehouse.Domain.Catalog;
using Warehouse.Domain.Common;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Application.Catalog;

internal sealed class CatalogReferenceService : ICatalogReferenceService
{
    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly IPermissionService _permissions;
    private readonly IAuditWriter _audit;

    public CatalogReferenceService(IWarehouseDbContextFactory contextFactory, IPermissionService permissions, IAuditWriter audit)
    {
        _contextFactory = contextFactory;
        _permissions = permissions;
        _audit = audit;
    }

    public async Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(bool includeInactive, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        return await context.ProductCategories.AsNoTracking()
            .Where(c => includeInactive || c.IsActive)
            .OrderBy(c => c.Name)
            .Select(c => new CategoryDto(c.Id, c.ParentId, c.Name, c.Description, c.IsActive, c.Version))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<long> CreateCategoryAsync(string name, long? parentId, string? description, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        if (parentId is long parent && !await context.ProductCategories.AnyAsync(c => c.Id == parent, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException("Родителската категория не съществува.");
        }

        var category = new ProductCategory(name, parentId, description);
        await EnsureNameIsFreeAsync(context, category.Name, parentId, null, cancellationToken).ConfigureAwait(false);
        context.ProductCategories.Add(category);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        await _audit.AddAsync(context, AuditActions.Create, "Категория", Id(category.Id), newValues: new { category.Name, parentId },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        return category.Id;
    }

    public async Task UpdateCategoryAsync(long categoryId, long expectedVersion, string name, string? description, long? parentId, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        ProductCategory category = (await context.ProductCategories.FirstOrDefaultAsync(c => c.Id == categoryId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Категорията не е намерена.");
        context.ExpectVersion(category, expectedVersion);
        var before = new { category.Name, category.Description, category.ParentId };

        if (parentId != category.ParentId)
        {
            Dictionary<long, long?> parentMap = await context.ProductCategories
                .ToDictionaryAsync(c => c.Id, c => c.ParentId, cancellationToken)
                .ConfigureAwait(false);
            if (parentId is long parent && !parentMap.ContainsKey(parent))
            {
                throw new DomainException("Родителската категория не съществува.");
            }

            category.ChangeParent(parentId, parentMap);
        }

        category.Update(name, description);
        await EnsureNameIsFreeAsync(context, category.Name, category.ParentId, categoryId, cancellationToken).ConfigureAwait(false);
        await _audit.AddAsync(context, AuditActions.Update, "Категория", Id(categoryId), before,
            new { category.Name, category.Description, category.ParentId }, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetCategoryActiveAsync(long categoryId, long expectedVersion, bool isActive, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        ProductCategory category = (await context.ProductCategories.FirstOrDefaultAsync(c => c.Id == categoryId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Категорията не е намерена.");
        context.ExpectVersion(category, expectedVersion);
        category.SetActive(isActive);
        await _audit.AddAsync(context, isActive ? AuditActions.Activate : AuditActions.Deactivate, "Категория", Id(categoryId),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<UnitOfMeasureDto>> GetUnitsAsync(bool includeInactive, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        return await context.UnitsOfMeasure.AsNoTracking()
            .Where(u => includeInactive || u.IsActive)
            .OrderBy(u => u.Code)
            .Select(u => new UnitOfMeasureDto(u.Id, u.Code, u.Name, u.DecimalPlaces, u.IsSystem, u.IsActive))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<long> CreateUnitAsync(string code, string name, int decimalPlaces, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        var unit = new UnitOfMeasure(code, name, decimalPlaces, isSystem: false);
        // SQLite сравнява без значение на регистъра само латиница, затова кодовете (често на кирилица) се сравняват в паметта.
        List<string> codes = await context.UnitsOfMeasure.AsNoTracking().Select(u => u.Code).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (codes.Any(c => string.Equals(c, unit.Code, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DomainException($"Вече има мерна единица с код {unit.Code}.");
        }

        context.UnitsOfMeasure.Add(unit);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        await _audit.AddAsync(context, AuditActions.Create, "Мерна единица", Id(unit.Id), newValues: new { unit.Code, unit.Name, unit.DecimalPlaces },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        return unit.Id;
    }

    public async Task<IReadOnlyList<TaxGroupDto>> GetTaxGroupsAsync(CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Products, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        List<TaxGroup> groups = await context.TaxGroups.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        return groups
            .OrderByDescending(t => t.RatePercent)
            .Select(t => new TaxGroupDto(t.Id, t.Code, t.Name, t.RatePercent, t.IsActive))
            .ToList();
    }

    private static async Task EnsureNameIsFreeAsync(IWarehouseDbContext context, string name, long? parentId, long? exceptId, CancellationToken cancellationToken)
    {
        bool taken = await context.ProductCategories
            .AnyAsync(c => c.ParentId == parentId && c.Name == name && c.Id != exceptId, cancellationToken)
            .ConfigureAwait(false);
        if (taken)
        {
            throw new DomainException($"Вече има категория „{name}“ на това ниво.");
        }
    }

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
}
