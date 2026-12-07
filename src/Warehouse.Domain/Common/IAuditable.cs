using System;

namespace Warehouse.Domain.Common;

/// <summary>Обект, за който се пазят дата и потребител на създаване и последна промяна.</summary>
public interface IAuditable
{
    DateTime CreatedAtUtc { get; }

    long? CreatedByUserId { get; }

    DateTime? ModifiedAtUtc { get; }

    long? ModifiedByUserId { get; }

    void MarkCreated(DateTime atUtc, long? userId);

    void MarkModified(DateTime atUtc, long? userId);
}
