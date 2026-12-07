using System;

namespace Warehouse.Domain.Common;

/// <summary>Номенклатура или документ с одитни полета и версия.</summary>
public abstract class AuditableEntity : Entity, IAuditable, IVersioned
{
    public DateTime CreatedAtUtc { get; private set; }

    public long? CreatedByUserId { get; private set; }

    public DateTime? ModifiedAtUtc { get; private set; }

    public long? ModifiedByUserId { get; private set; }

    public long Version { get; private set; } = 1;

    public void MarkCreated(DateTime atUtc, long? userId)
    {
        CreatedAtUtc = Guard.Utc(atUtc, nameof(atUtc));
        CreatedByUserId = userId;
    }

    public void MarkModified(DateTime atUtc, long? userId)
    {
        ModifiedAtUtc = Guard.Utc(atUtc, nameof(atUtc));
        ModifiedByUserId = userId;
    }
}
