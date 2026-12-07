using Warehouse.Domain.Enums;

namespace Warehouse.Application.Partners;

/// <summary>Данни от формата за контрагент.</summary>
public sealed record PartnerEditModel
{
    public required string Code { get; init; }

    public required PartnerType Type { get; init; }

    public required string Name { get; init; }

    public string? Eik { get; init; }

    public string? VatNumber { get; init; }

    public string? Address { get; init; }

    public string? City { get; init; }

    public string? ContactPerson { get; init; }

    public string? Phone { get; init; }

    public string? Email { get; init; }

    public string? BankName { get; init; }

    public string? Iban { get; init; }

    public string? Bic { get; init; }

    public string? Notes { get; init; }

    public bool IsSupplier { get; init; }

    public bool IsCustomer { get; init; }
}

public sealed record PartnerSearch(string? Text = null, bool? IsSupplier = null, bool? IsCustomer = null, bool IncludeInactive = false);

public sealed record PartnerListItemDto(long Id, string Code, string Name, string? Eik, string? City, string? Phone, bool IsSupplier, bool IsCustomer, bool IsActive, long Version);

public sealed record PartnerDetailsDto(long Id, long Version, bool IsActive, PartnerEditModel Data);
