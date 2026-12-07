using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Warehouse.Application.Settings;

namespace Warehouse.Application;

public static class DependencyInjection
{
    /// <summary>Регистрира услугите на слоя Application.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ISettingsService, SettingsService>();

        return services;
    }
}
