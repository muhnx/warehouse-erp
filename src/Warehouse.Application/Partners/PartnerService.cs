using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Audit;
using Warehouse.Application.Common;
using Warehouse.Application.Security;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Partners;
using static Warehouse.Domain.Security.PermissionCatalog;

// Изразите с ToLower() в LINQ заявките не се изпълняват в .NET, а се превеждат до SQL функцията lower(),
// която инфраструктурата подменя с версия по инвариантната култура. Затова CA1304/CA1311/CA1862 не са приложими
// (Contains с StringComparison не се превежда до SQL).
#pragma warning disable CA1304, CA1311, CA1862

namespace Warehouse.Application.Partners;

internal sealed class PartnerService : IPartnerService
{
    private const string EntityType = "Контрагент";

    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly IPermissionService _permissions;
    private readonly IAuditWriter _audit;

    public PartnerService(IWarehouseDbContextFactory contextFactory, IPermissionService permissions, IAuditWriter audit)
    {
        _contextFactory = contextFactory;
        _permissions = permissions;
        _audit = audit;
    }

    public async Task<PagedResult<PartnerListItemDto>> SearchAsync(PartnerSearch search, PageRequest page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(page);
        await _permissions.EnsureAsync(Code(Resources.Partners, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        IQueryable<BusinessPartner> query = context.BusinessPartners.AsNoTracking();
        if (!search.IncludeInactive)
        {
            query = query.Where(p => p.IsActive);
        }

        if (search.IsSupplier is bool supplier)
        {
            query = query.Where(p => p.IsSupplier == supplier);
        }

        if (search.IsCustomer is bool customer)
        {
            query = query.Where(p => p.IsCustomer == customer);
        }

        if (!string.IsNullOrWhiteSpace(search.Text))
        {
            string text = search.Text.Trim().ToLowerInvariant();
            string normalized = Codes.Normalize(search.Text.Trim());
            query = query.Where(p => p.NormalizedCode.Contains(normalized) || p.Name.ToLower().Contains(text)
                || (p.Eik != null && p.Eik.Contains(text)) || (p.VatNumber != null && p.VatNumber.ToLower().Contains(text))
                || (p.City != null && p.City.ToLower().Contains(text))
                || (p.ContactPerson != null && p.ContactPerson.ToLower().Contains(text))
                || (p.Phone != null && p.Phone.Contains(text)));
        }

        int total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query
            .OrderBy(p => p.Name)
            .Skip(page.SafePageIndex * page.SafePageSize)
            .Take(page.SafePageSize)
            .Select(p => new PartnerListItemDto(p.Id, p.Code, p.Name, p.Eik, p.City, p.Phone, p.IsSupplier, p.IsCustomer, p.IsActive, p.Version))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return new PagedResult<PartnerListItemDto>(items, total, page.SafePageIndex, page.SafePageSize);
    }

    public async Task<PartnerDetailsDto> GetAsync(long partnerId, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Partners, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        BusinessPartner partner = (await context.BusinessPartners.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == partnerId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Контрагентът не е намерен.");
        return new PartnerDetailsDto(partner.Id, partner.Version, partner.IsActive, ToModel(partner));
    }

    public async Task<string> SuggestCodeAsync(CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Partners, Operations.View), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        return await NextCodeAsync(context, cancellationToken).ConfigureAwait(false);
    }

    public async Task<long> CreateAsync(PartnerEditModel model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        await _permissions.EnsureAsync(Code(Resources.Partners, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        // Празен код = следващият автоматичен код (напр. K-0001).
        bool autoCode = AutoCodes.IsAuto(model.Code);
        string code = autoCode ? await NextCodeAsync(context, cancellationToken).ConfigureAwait(false) : model.Code;
        var partner = new BusinessPartner(code, model.Type, model.Name, model.IsSupplier, model.IsCustomer);
        Apply(partner, model);
        await EnsureUniqueAsync(context, partner, cancellationToken).ConfigureAwait(false);
        context.BusinessPartners.Add(partner);
        await AutoCodes.SaveNewAsync(
                context,
                autoCode,
                async () => partner.ChangeCode(await NextCodeAsync(context, cancellationToken).ConfigureAwait(false)),
                cancellationToken)
            .ConfigureAwait(false);
        await _audit.AddAsync(context, AuditActions.Create, EntityType, Id(partner.Id), newValues: model with { Code = partner.Code },
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        return partner.Id;
    }

    public async Task UpdateAsync(long partnerId, long expectedVersion, PartnerEditModel model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        await _permissions.EnsureAsync(Code(Resources.Partners, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        BusinessPartner partner = await LoadAsync(context, partnerId, expectedVersion, cancellationToken).ConfigureAwait(false);
        PartnerEditModel before = ToModel(partner);
        if (AutoCodes.IsAuto(model.Code))
        {
            model = model with { Code = partner.Code };
        }

        partner.ChangeCode(model.Code);
        partner.SetRoles(model.IsSupplier, model.IsCustomer);
        Apply(partner, model);
        await EnsureUniqueAsync(context, partner, cancellationToken).ConfigureAwait(false);
        await _audit.AddAsync(context, AuditActions.Update, EntityType, Id(partnerId), before, model, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetActiveAsync(long partnerId, long expectedVersion, bool isActive, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Partners, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        BusinessPartner partner = await LoadAsync(context, partnerId, expectedVersion, cancellationToken).ConfigureAwait(false);
        if (!isActive)
        {
            bool openDocuments = await context.StockDocuments
                .AnyAsync(d => d.PartnerId == partnerId && (d.Status == DocumentStatus.Draft || d.Status == DocumentStatus.Confirmed), cancellationToken)
                .ConfigureAwait(false);
            bool activeReservations = await context.Reservations
                .AnyAsync(r => r.CustomerId == partnerId && r.Status == ReservationStatus.Active, cancellationToken)
                .ConfigureAwait(false);
            if (openDocuments || activeReservations)
            {
                throw new DomainException("Контрагентът участва в незавършени документи или активни резервации и не може да бъде деактивиран.");
            }
        }

        partner.SetActive(isActive);
        await _audit.AddAsync(context, isActive ? AuditActions.Activate : AuditActions.Deactivate, EntityType, Id(partnerId),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(long partnerId, long expectedVersion, CancellationToken cancellationToken = default)
    {
        await _permissions.EnsureAsync(Code(Resources.Partners, Operations.Edit), cancellationToken).ConfigureAwait(false);
        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        BusinessPartner partner = await LoadAsync(context, partnerId, expectedVersion, cancellationToken).ConfigureAwait(false);
        string inUseMessage = $"Контрагент {partner.Code} „{partner.Name}“ вече е използван в документи, партиди, резервации или артикули " +
                              "и не може да бъде изтрит, за да се запази историята. Можете да го деактивирате.";
        bool used = await context.StockDocuments.AnyAsync(d => d.PartnerId == partnerId, cancellationToken).ConfigureAwait(false)
                    || await context.Batches.AnyAsync(b => b.SupplierId == partnerId, cancellationToken).ConfigureAwait(false)
                    || await context.Reservations.AnyAsync(r => r.CustomerId == partnerId, cancellationToken).ConfigureAwait(false)
                    || await context.Products.AnyAsync(p => p.DefaultSupplierId == partnerId, cancellationToken).ConfigureAwait(false);
        if (used)
        {
            throw new DomainException(inUseMessage);
        }

        context.BusinessPartners.Remove(partner);
        await _audit.AddAsync(context, AuditActions.Delete, EntityType, Id(partnerId),
            oldValues: ToModel(partner), cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveDeletionAsync(inUseMessage, cancellationToken).ConfigureAwait(false);
    }

    private static void Apply(BusinessPartner partner, PartnerEditModel model)
    {
        partner.Update(model.Type, model.Name, model.Eik, model.VatNumber, model.Notes);
        partner.UpdateContacts(model.Address, model.City, model.ContactPerson, model.Phone, model.Email);
        partner.UpdateBankDetails(model.BankName, model.Iban, model.Bic);
    }

    private static PartnerEditModel ToModel(BusinessPartner p) => new()
    {
        Code = p.Code,
        Type = p.Type,
        Name = p.Name,
        Eik = p.Eik,
        VatNumber = p.VatNumber,
        Address = p.Address,
        City = p.City,
        ContactPerson = p.ContactPerson,
        Phone = p.Phone,
        Email = p.Email,
        BankName = p.BankName,
        Iban = p.Iban,
        Bic = p.Bic,
        Notes = p.Notes,
        IsSupplier = p.IsSupplier,
        IsCustomer = p.IsCustomer,
    };

    private static Task<string> NextCodeAsync(IWarehouseDbContext context, CancellationToken cancellationToken) =>
        AutoCodes.NextAsync(context, CodeSeries.Partners, context.BusinessPartners.Select(p => p.NormalizedCode), cancellationToken);

    private static async Task EnsureUniqueAsync(IWarehouseDbContext context, BusinessPartner partner, CancellationToken cancellationToken)
    {
        string code = partner.NormalizedCode;
        long id = partner.Id;
        if (await context.BusinessPartners.AnyAsync(p => p.NormalizedCode == code && p.Id != id, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException($"Вече има контрагент с код {partner.Code}.");
        }

        if (partner.Eik is string eik
            && await context.BusinessPartners.AnyAsync(p => p.Eik == eik && p.Id != id, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException($"Вече има контрагент с ЕИК {eik}.");
        }
    }

    private static async Task<BusinessPartner> LoadAsync(IWarehouseDbContext context, long partnerId, long expectedVersion, CancellationToken cancellationToken)
    {
        BusinessPartner partner = (await context.BusinessPartners.FirstOrDefaultAsync(p => p.Id == partnerId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Контрагентът не е намерен.");
        context.ExpectVersion(partner, expectedVersion);
        return partner;
    }

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
}
