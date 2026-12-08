using System;
using Warehouse.Application.Abstractions;

namespace Warehouse.Desktop.Services;

/// <summary>
/// Сесия на влезлия потребител. Преди вход стойностите са празни;
/// входът в системата ги задава чрез <see cref="SignIn"/>.
/// </summary>
public sealed class CurrentUserContext : ICurrentUserContext
{
    public long? UserId { get; private set; }

    public string? UserName { get; private set; }

    /// <summary>Пълното име за показване в заглавната лента; при липса се показва потребителското име.</summary>
    public string? FullName { get; private set; }

    public string MachineName { get; } = Environment.MachineName;

    public Guid? SessionId { get; private set; }

    public void SignIn(long userId, string userName, string? fullName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);
        UserId = userId;
        UserName = userName;
        FullName = string.IsNullOrWhiteSpace(fullName) ? userName : fullName;
        SessionId = Guid.NewGuid();
    }

    public void SignOut()
    {
        UserId = null;
        UserName = null;
        FullName = null;
        SessionId = null;
    }
}
