using Warehouse.Domain.Common;

namespace Warehouse.Domain.Catalog;

/// <summary>Данъчна група (ДДС ставка), използвана справочно в редовете на документите.</summary>
public sealed class TaxGroup : Entity
{
    private TaxGroup()
    {
        Code = string.Empty;
        Name = string.Empty;
    }

    public TaxGroup(string code, string name, decimal ratePercent)
    {
        Code = Guard.Required(code, "Код", 10);
        Name = Guard.Required(name, "Наименование", 50);
        RatePercent = Guard.Percent(ratePercent, "Ставка");
        IsActive = true;
    }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public decimal RatePercent { get; private set; }

    public bool IsActive { get; private set; }

    public void SetActive(bool isActive) => IsActive = isActive;
}
