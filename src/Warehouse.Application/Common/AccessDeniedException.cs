using System;

namespace Warehouse.Application.Common;

/// <summary>Потребителят няма право за операцията. Показва се като предупреждение, без технически подробности.</summary>
public sealed class AccessDeniedException : Exception
{
    public AccessDeniedException()
        : base("Нямате право за тази операция.")
    {
    }

    public AccessDeniedException(string message)
        : base(message)
    {
    }

    public AccessDeniedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
