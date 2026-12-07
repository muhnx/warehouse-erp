using System.Threading;
using System.Threading.Tasks;

namespace Warehouse.Application.Settings;

public interface ISettingsService
{
    /// <summary>Връща стойността на настройката, стандартната стойност или <c>null</c>, ако ключът е непознат.</summary>
    Task<string?> GetAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Записва стойност. Създава настройката, ако не съществува.</summary>
    Task SetAsync(string key, string value, CancellationToken cancellationToken = default);
}
