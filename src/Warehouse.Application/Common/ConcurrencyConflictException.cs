using System;

namespace Warehouse.Application.Common;

/// <summary>
/// Записът е променен от друг потребител след зареждането му. Потребителят трябва да презареди данните.
/// </summary>
public sealed class ConcurrencyConflictException : Exception
{
    public const string DefaultMessage = "Записът е променен от друг потребител. Презаредете данните и опитайте отново.";

    public ConcurrencyConflictException()
        : base(DefaultMessage)
    {
    }

    public ConcurrencyConflictException(string message)
        : base(message)
    {
    }

    public ConcurrencyConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
