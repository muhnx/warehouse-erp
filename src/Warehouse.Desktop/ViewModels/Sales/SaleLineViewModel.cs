using System;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Warehouse.Application.Sales;
using Warehouse.Domain.Common;

namespace Warehouse.Desktop.ViewModels.Sales;

/// <summary>Артикул в текущата продажба. Количеството се въвежда като текст, за да се приемат и запетая, и точка.</summary>
public sealed class SaleLineViewModel : ObservableObject
{
    private string _quantityText = "1";
    private decimal? _quantity = 1m;

    public SaleLineViewModel(SaleItemDto item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Item = item;
    }

    public SaleItemDto Item { get; }

    /// <summary>Един сериен номер е винаги една бройка.</summary>
    public bool CanChangeQuantity => Item.SerialNumberId is null;

    public string Details => Item.Serial is null ? Item.Code : $"{Item.Code} · сериен № {Item.Serial}";

    public string QuantityText
    {
        get => _quantityText;
        set
        {
            if (SetProperty(ref _quantityText, value ?? string.Empty))
            {
                Quantity = Parse(_quantityText);
            }
        }
    }

    /// <summary>Въведеното количество или null, ако не е валидно за мерната единица.</summary>
    public decimal? Quantity
    {
        get => _quantity;
        private set
        {
            if (SetProperty(ref _quantity, value))
            {
                OnPropertyChanged(nameof(NetAmount));
                OnPropertyChanged(nameof(GrossAmount));
                OnPropertyChanged(nameof(Warning));
            }
        }
    }

    /// <summary>Сумата без ДДС, закръглена както в документа.</summary>
    public decimal? NetAmount => Item.UnitPrice * Quantity is decimal amount ? DecimalPrecision.Amount(amount) : null;

    public decimal? GrossAmount => NetAmount is decimal net ? Item.WithTax(net) : null;

    /// <summary>Подсказка под реда: невалидно количество или повече от наличното.</summary>
    public string? Warning => Quantity switch
    {
        null when Item.BaseDecimalPlaces == 0 && Item.Factor == 1m => "Въведете цяло число, по-голямо от нула",
        null => "Въведете количество, по-голямо от нула",
        decimal quantity when quantity > Item.Available =>
            string.Format(CultureInfo.CurrentCulture, "Свободни в склада: {0:0.####} {1}", Item.Available, Item.UnitCode),
        _ => null,
    };

    public void Add(decimal delta)
    {
        decimal quantity = (Quantity ?? 0m) + delta;
        if (CanChangeQuantity && quantity > 0)
        {
            QuantityText = quantity.ToString("0.####", CultureInfo.CurrentCulture);
        }
    }

    private decimal? Parse(string text)
    {
        if (!decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal quantity)
            || quantity <= 0 || quantity > 1_000_000_000m)
        {
            return null;
        }

        // Дробна част, която основната единица не допуска (например 1,5 бр), би била закръглена при записа.
        decimal baseQuantity = quantity * Item.Factor;
        return DecimalPrecision.Quantity(quantity) == quantity && DecimalPrecision.Quantity(baseQuantity, Item.BaseDecimalPlaces) == baseQuantity
            ? quantity
            : null;
    }
}
