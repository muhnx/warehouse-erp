using System;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Warehouse.Infrastructure.Persistence.Conventions;

/// <summary>
/// SQLite съхранява DateTime като текст без часова зона. Всички времена в модела са UTC,
/// затова при четене се маркират като <see cref="DateTimeKind.Utc"/>.
/// </summary>
internal sealed class UtcDateTimeConverter : ValueConverter<DateTime, DateTime>
{
    public UtcDateTimeConverter()
        : base(
            value => value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime(),
            value => DateTime.SpecifyKind(value, DateTimeKind.Utc))
    {
    }
}
