using System;
using System.Diagnostics.CodeAnalysis;
using System.Net.Mail;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;

namespace Warehouse.Domain.Partners;

/// <summary>Контрагент: доставчик, клиент или и двете.</summary>
public sealed class BusinessPartner : AuditableEntity
{
    public const int MaxCodeLength = 30;
    public const int MaxNameLength = 200;

    private BusinessPartner()
    {
        Code = string.Empty;
        NormalizedCode = string.Empty;
        Name = string.Empty;
    }

    public BusinessPartner(string code, PartnerType type, string name, bool isSupplier, bool isCustomer)
    {
        SetCode(code);
        Type = type;
        Name = Guard.Required(name, "Наименование", MaxNameLength);
        SetRoles(isSupplier, isCustomer);
        IsActive = true;
    }

    public string Code { get; private set; }

    public string NormalizedCode { get; private set; }

    public PartnerType Type { get; private set; }

    public string Name { get; private set; }

    /// <summary>ЕИК (юридическо лице) или друг идентификатор.</summary>
    public string? Eik { get; private set; }

    public string? VatNumber { get; private set; }

    public string? Address { get; private set; }

    public string? City { get; private set; }

    public string? ContactPerson { get; private set; }

    public string? Phone { get; private set; }

    public string? Email { get; private set; }

    public string? BankName { get; private set; }

    public string? Iban { get; private set; }

    public string? Bic { get; private set; }

    public string? Notes { get; private set; }

    public bool IsSupplier { get; private set; }

    public bool IsCustomer { get; private set; }

    public bool IsActive { get; private set; }

    public void ChangeCode(string code) => SetCode(code);

    public void Update(PartnerType type, string name, string? eik, string? vatNumber, string? notes)
    {
        Type = type;
        Name = Guard.Required(name, "Наименование", MaxNameLength);
        Eik = ValidateEik(type, Guard.Optional(eik, "ЕИК", 20));
        VatNumber = Guard.Optional(vatNumber, "ДДС номер", 20)?.ToUpperInvariant();
        Notes = Guard.Optional(notes, "Бележки", 2000);
    }

    public void UpdateContacts(string? address, string? city, string? contactPerson, string? phone, string? email)
    {
        Address = Guard.Optional(address, "Адрес", 300);
        City = Guard.Optional(city, "Град", 100);
        ContactPerson = Guard.Optional(contactPerson, "Лице за контакт", 100);
        Phone = Guard.Optional(phone, "Телефон", 50);
        Email = ValidateEmail(Guard.Optional(email, "Електронна поща", 200));
    }

    public void UpdateBankDetails(string? bankName, string? iban, string? bic)
    {
        BankName = Guard.Optional(bankName, "Банка", 100);
        Iban = Guard.Optional(iban, "IBAN", 34)?.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        Bic = Guard.Optional(bic, "BIC", 11)?.ToUpperInvariant();
    }

    public void SetRoles(bool isSupplier, bool isCustomer)
    {
        if (!isSupplier && !isCustomer)
        {
            throw new DomainException("Контрагентът трябва да е доставчик, клиент или и двете.");
        }

        IsSupplier = isSupplier;
        IsCustomer = isCustomer;
    }

    public void SetActive(bool isActive) => IsActive = isActive;

    [MemberNotNull(nameof(Code), nameof(NormalizedCode))]
    private void SetCode(string code)
    {
        Code = Guard.Required(code, "Код", MaxCodeLength);
        NormalizedCode = Codes.Normalize(Code);
    }

    /// <summary>ЕИК на юридическо лице в България е 9 или 13 цифри.</summary>
    private static string? ValidateEik(PartnerType type, string? eik)
    {
        if (eik is null || type != PartnerType.LegalEntity)
        {
            return eik;
        }

        return Guard.Digits(eik, "ЕИК", 9, 13);
    }

    private static string? ValidateEmail(string? email)
    {
        if (email is null)
        {
            return null;
        }

        if (!MailAddress.TryCreate(email, out MailAddress? parsed) || !string.Equals(parsed.Address, email, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException("Електронната поща е невалидна.");
        }

        return email;
    }
}
