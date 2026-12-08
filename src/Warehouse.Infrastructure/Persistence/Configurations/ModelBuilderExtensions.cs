using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Warehouse.Domain.Common;

namespace Warehouse.Infrastructure.Persistence.Configurations;

/// <summary>Общи правила за конфигурациите на таблиците.</summary>
internal static class ModelBuilderExtensions
{
    public const int QuantityScale = 4;
    public const int PriceScale = 4;
    public const int AmountScale = 2;
    public const int UnitCostScale = 6;
    public const int Precision = 18;

    /// <summary>
    /// SQLite съхранява decimal като текст. В CHECK ограниченията стойността се преобразува към число,
    /// иначе сравнението би било текстово ('10' &lt; '9').
    /// </summary>
    public static string Num(string column) => $"CAST(\"{column}\" AS REAL)";

    public static PropertyBuilder<decimal> Quantity(this PropertyBuilder<decimal> builder) => builder.HasPrecision(Precision, QuantityScale);

    public static PropertyBuilder<decimal?> Quantity(this PropertyBuilder<decimal?> builder) => builder.HasPrecision(Precision, QuantityScale);

    public static PropertyBuilder<decimal> Price(this PropertyBuilder<decimal> builder) => builder.HasPrecision(Precision, PriceScale);

    public static PropertyBuilder<decimal> Amount(this PropertyBuilder<decimal> builder) => builder.HasPrecision(Precision, AmountScale);

    public static PropertyBuilder<decimal?> Amount(this PropertyBuilder<decimal?> builder) => builder.HasPrecision(Precision, AmountScale);

    public static PropertyBuilder<decimal> UnitCost(this PropertyBuilder<decimal> builder) => builder.HasPrecision(Precision, UnitCostScale);

    /// <summary>Одитни полета и версия за optimistic concurrency.</summary>
    public static void ConfigureAuditable<T>(this EntityTypeBuilder<T> builder)
        where T : AuditableEntity
    {
        builder.Property(e => e.CreatedAtUtc).IsRequired();
        builder.ConfigureVersion();
    }

    public static void ConfigureVersion<T>(this EntityTypeBuilder<T> builder)
        where T : class, IVersioned
    {
        builder.Property(e => e.Version).IsRequired().IsConcurrencyToken();
    }

    public static string VersionCheck(string table) => $"CK_{table}_Version";

    public const string VersionCheckSql = "\"Version\" >= 1";
}
