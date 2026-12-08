using Warehouse.Domain.Common;

namespace Warehouse.Domain.Catalog;

/// <summary>Баркод на артикул. Кодът е уникален в цялата база.</summary>
public sealed class ProductBarcode : Entity
{
    public const int MaxCodeLength = 64;

    private ProductBarcode()
    {
        Code = string.Empty;
    }

    internal ProductBarcode(long productId, string code, long? productUnitId, bool isPrimary)
    {
        ProductId = productId;
        Code = Guard.Required(code, "Баркод", MaxCodeLength);
        if (Code.Contains(' ', System.StringComparison.Ordinal))
        {
            throw new DomainException("Баркодът не може да съдържа интервали.");
        }

        ProductUnitId = productUnitId;
        IsPrimary = isPrimary;
    }

    public long ProductId { get; private set; }

    /// <summary>Мерна единица, за която се отнася баркодът (напр. баркод на кашон). Празно = основна.</summary>
    public long? ProductUnitId { get; private set; }

    public string Code { get; private set; }

    public bool IsPrimary { get; private set; }

    internal void SetPrimary(bool isPrimary) => IsPrimary = isPrimary;
}
