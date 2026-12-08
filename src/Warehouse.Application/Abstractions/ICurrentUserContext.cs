using System;

namespace Warehouse.Application.Abstractions;

/// <summary>Данни за влезлия потребител в текущата сесия на приложението.</summary>
public interface ICurrentUserContext
{
    /// <summary>Идентификатор на влезлия потребител или <c>null</c> преди вход.</summary>
    long? UserId { get; }

    string? UserName { get; }

    /// <summary>Име на компютъра, записвано в журнала на действията.</summary>
    string MachineName { get; }

    /// <summary>Идентификатор на работната сесия (от входа до изхода); записва се в журнала.</summary>
    Guid? SessionId { get; }
}
