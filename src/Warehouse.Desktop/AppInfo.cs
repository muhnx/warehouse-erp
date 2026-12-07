using System.Reflection;

namespace Warehouse.Desktop;

/// <summary>Информация за версията на приложението.</summary>
public static class AppInfo
{
    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
        ?? "неизвестна";
}
