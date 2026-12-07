using Warehouse.Domain.Common;

namespace Warehouse.Domain.Administration;

/// <summary>Шаблон за печат на етикет с баркод.</summary>
public sealed class LabelTemplate : AuditableEntity
{
    private LabelTemplate()
    {
        Name = string.Empty;
        LayoutJson = string.Empty;
    }

    public LabelTemplate(string name, decimal widthMm, decimal heightMm, string layoutJson)
    {
        Name = Guard.Required(name, "Наименование", 100);
        SetSize(widthMm, heightMm);
        LayoutJson = Guard.Required(layoutJson, "Оформление", 8000);
    }

    public string Name { get; private set; }

    public decimal WidthMm { get; private set; }

    public decimal HeightMm { get; private set; }

    public string LayoutJson { get; private set; }

    public bool IsDefault { get; private set; }

    public void Update(string name, decimal widthMm, decimal heightMm, string layoutJson)
    {
        Name = Guard.Required(name, "Наименование", 100);
        SetSize(widthMm, heightMm);
        LayoutJson = Guard.Required(layoutJson, "Оформление", 8000);
    }

    public void SetDefault(bool isDefault) => IsDefault = isDefault;

    private void SetSize(decimal widthMm, decimal heightMm)
    {
        if (widthMm <= 0 || widthMm > 300 || heightMm <= 0 || heightMm > 300)
        {
            throw new DomainException("Размерите на етикета трябва да са между 0 и 300 мм.");
        }

        WidthMm = decimal.Round(widthMm, 2, System.MidpointRounding.AwayFromZero);
        HeightMm = decimal.Round(heightMm, 2, System.MidpointRounding.AwayFromZero);
    }
}
