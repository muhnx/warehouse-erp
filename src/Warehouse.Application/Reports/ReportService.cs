using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Common;
using Warehouse.Application.Security;
using Warehouse.Domain.Common;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Application.Reports;

internal sealed class ReportService : IReportService
{
    private readonly IReadOnlyList<IReportDefinition> _definitions;
    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly IPermissionService _permissions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ReportService> _logger;

    public ReportService(
        IEnumerable<IReportDefinition> definitions,
        IWarehouseDbContextFactory contextFactory,
        IPermissionService permissions,
        TimeProvider timeProvider,
        ILogger<ReportService> logger)
    {
        _definitions = definitions.ToList();
        _contextFactory = contextFactory;
        _permissions = permissions;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<IReadOnlyList<ReportDescriptor>> GetAvailableAsync(CancellationToken cancellationToken = default)
    {
        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Reports, Operations.View), cancellationToken).ConfigureAwait(false);
        return _definitions.Select(d => d.Descriptor).Where(d => access.Has(d.RequiredPermission)).ToList();
    }

    public async Task<ReportTable> RunAsync(string reportCode, ReportParameters parameters, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reportCode);
        ArgumentNullException.ThrowIfNull(parameters);
        IReportDefinition definition = _definitions.FirstOrDefault(d => string.Equals(d.Descriptor.Code, reportCode, StringComparison.Ordinal))
            ?? throw new DomainException($"Непозната справка „{reportCode}“.");

        UserAccess access = await _permissions.EnsureAsync(Code(Resources.Reports, Operations.View), cancellationToken).ConfigureAwait(false);
        if (!access.Has(definition.Descriptor.RequiredPermission))
        {
            throw new AccessDeniedException($"Нямате право за справка „{definition.Descriptor.Title}“.");
        }

        Validate(definition.Descriptor, parameters);

        await using IWarehouseDbContext db = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        List<long> warehouseIds = (await db.Warehouses.AsNoTracking().Select(w => w.Id).ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(access.CanAccessWarehouse)
            .ToList();
        DateOnly today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        var context = new ReportContext(db, access, warehouseIds, today, _timeProvider.LocalTimeZone);

        ReportTable table = await definition.BuildAsync(context, parameters, cancellationToken).ConfigureAwait(false);
        bool canSeeCost = access.Has(Code(Resources.Reports, Operations.ViewCost));
        bool canSeeSalePrice = access.Has(Code(Resources.Reports, Operations.ViewSalePrice));
        table = table.SelectColumns(c => c.Sensitivity switch
        {
            PriceSensitivity.Cost => canSeeCost,
            PriceSensitivity.SalePrice => canSeeSalePrice,
            PriceSensitivity.CostAndSalePrice => canSeeCost && canSeeSalePrice,
            _ => true,
        });

        string subtitle = await DescribeAsync(context, definition.Descriptor, parameters, table.Subtitle, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Справка {Report}: {Rows} реда", reportCode, table.Rows.Count);
        return table.WithSubtitle(subtitle);
    }

    public async Task<IReadOnlyList<ReportUserChoice>> GetUsersAsync(CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.AuditLog, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext db = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        return await db.Users.AsNoTracking()
            .OrderBy(u => u.UserName)
            .Select(u => new ReportUserChoice(u.Id, u.UserName, u.FullName))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private static void Validate(ReportDescriptor descriptor, ReportParameters parameters)
    {
        if (descriptor.Uses(ReportParameterKinds.Period) && parameters.FromDate is DateOnly from && parameters.ToDate is DateOnly to && from > to)
        {
            throw new DomainException("Началната дата е след крайната.");
        }

        if (descriptor.Uses(ReportParameterKinds.Days) && parameters.Days is int days && (days < 1 || days > 3650))
        {
            throw new DomainException("Броят дни трябва да е между 1 и 3650.");
        }
    }

    /// <summary>Текст с избраните параметри за заглавието при печат и експорт.</summary>
    private static async Task<string> DescribeAsync(ReportContext context, ReportDescriptor descriptor, ReportParameters parameters, string? extra, CancellationToken cancellationToken)
    {
        var parts = new List<string>();
        if (descriptor.Uses(ReportParameterKinds.Period))
        {
            parts.Add(ReportContext.Period(context.From(parameters), context.To(parameters)));
        }

        if (descriptor.Uses(ReportParameterKinds.AsOfDate))
        {
            parts.Add($"Към дата: {(parameters.AsOfDate ?? context.Today):dd.MM.yyyy}");
        }

        if (descriptor.Uses(ReportParameterKinds.Warehouse))
        {
            parts.Add(parameters.WarehouseId is null ? "Склад: всички достъпни" : "Склад: " + await context.WarehouseAsync(parameters.WarehouseId, cancellationToken).ConfigureAwait(false));
        }

        if (descriptor.Uses(ReportParameterKinds.Product) && parameters.ProductId is long productId)
        {
            IReadOnlyDictionary<long, ReportProduct> products = await context.ProductsAsync(cancellationToken).ConfigureAwait(false);
            if (products.TryGetValue(productId, out ReportProduct? product))
            {
                parts.Add($"Артикул: {product.Code} – {product.Name}");
            }
        }

        if (descriptor.Uses(ReportParameterKinds.Category) && parameters.CategoryId is long categoryId)
        {
            string? name = await context.Db.ProductCategories.AsNoTracking().Where(c => c.Id == categoryId).Select(c => c.Name)
                .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            parts.Add($"Категория: {name}");
        }

        if (descriptor.Uses(ReportParameterKinds.Partner) && parameters.PartnerId is long partnerId)
        {
            parts.Add("Контрагент: " + await context.PartnerAsync(partnerId, cancellationToken).ConfigureAwait(false));
        }

        if (descriptor.Uses(ReportParameterKinds.User) && parameters.UserId is long userId)
        {
            parts.Add("Потребител: " + await context.UserAsync(userId, cancellationToken).ConfigureAwait(false));
        }

        if (descriptor.Uses(ReportParameterKinds.Days))
        {
            parts.Add($"Дни: {parameters.Days ?? descriptor.DefaultDays}");
        }

        if (!string.IsNullOrWhiteSpace(extra))
        {
            parts.Add(extra);
        }

        return new StringBuilder().AppendJoin("; ", parts).ToString();
    }
}
