using System;
using Warehouse.Application.Abstractions;

namespace Warehouse.Desktop.Services;

/// <summary>
/// Сесия на влезлия потребител. Преди вход стойностите са празни;
/// входът в системата ще ги задава чрез <see cref="SignIn"/>.
/// </summary>
public sealed class CurrentUserContext : ICurrentUserContext
{
    public long? UserId { get; private set; }

    public string? UserName { get; private set; }

    public string MachineName { get; } = Environment.MachineName;

    public void SignIn(long userId, string userName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);
        UserId = userId;
        UserName = userName;
    }

    public void SignOut()
    {
        UserId = null;
        UserName = null;
    }
}
