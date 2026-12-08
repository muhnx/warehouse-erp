using System.Diagnostics.CodeAnalysis;
using Warehouse.Domain.Common;

namespace Warehouse.Domain.Warehousing;

/// <summary>Склад. Разрешените потребители се пазят в UserWarehouses.</summary>
public sealed class Warehouse : AuditableEntity
{
    public const int MaxCodeLength = 20;
    public const string MainWarehouseCode = "MAIN";

    private Warehouse()
    {
        Code = string.Empty;
        NormalizedCode = string.Empty;
        Name = string.Empty;
    }

    public Warehouse(string code, string name, string? address = null, string? responsiblePerson = null)
    {
        SetCode(code);
        Name = Guard.Required(name, "Наименование", 100);
        Address = Guard.Optional(address, "Адрес", 300);
        ResponsiblePerson = Guard.Optional(responsiblePerson, "Отговорно лице", 100);
        IsActive = true;
    }

    public string Code { get; private set; }

    public string NormalizedCode { get; private set; }

    public string Name { get; private set; }

    public string? Address { get; private set; }

    public string? ResponsiblePerson { get; private set; }

    public bool IsActive { get; private set; }

    public void Update(string name, string? address, string? responsiblePerson)
    {
        Name = Guard.Required(name, "Наименование", 100);
        Address = Guard.Optional(address, "Адрес", 300);
        ResponsiblePerson = Guard.Optional(responsiblePerson, "Отговорно лице", 100);
    }

    public void Deactivate(bool hasStockOrOpenDocuments)
    {
        if (hasStockOrOpenDocuments)
        {
            throw new DomainException("Складът има наличност или незавършени документи и не може да бъде деактивиран.");
        }

        IsActive = false;
    }

    public void Activate() => IsActive = true;

    [MemberNotNull(nameof(Code), nameof(NormalizedCode))]
    private void SetCode(string code)
    {
        Code = Guard.Required(code, "Код", MaxCodeLength);
        NormalizedCode = Codes.Normalize(Code);
    }
}
