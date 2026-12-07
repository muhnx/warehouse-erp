using System;

namespace Warehouse.Domain.Common;

/// <summary>
/// Нарушение на бизнес правило или инвариант на домейна.
/// Съобщението е на български и може да се покаже на потребителя.
/// </summary>
public class DomainException : Exception
{
    public DomainException()
    {
    }

    public DomainException(string message)
        : base(message)
    {
    }

    public DomainException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
