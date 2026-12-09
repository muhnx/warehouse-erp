using System.Threading;
using System.Threading.Tasks;

namespace Warehouse.Application.Authentication;

/// <summary>Данни от формата за регистрация. Паролата се избира от самия потребител.</summary>
public sealed record RegistrationModel(string UserName, string FullName, string? Email, string Password);

/// <summary>
/// Саморегистрация от екрана за вход. Новият профил получава само роля „Наблюдател“ (преглед, без складове),
/// докато администратор не му даде други права. Администраторът може да изключи регистрацията от настройките.
/// </summary>
public interface IRegistrationService
{
    /// <summary>Дали регистрацията е разрешена в системните настройки.</summary>
    Task<bool> IsEnabledAsync(CancellationToken cancellationToken = default);

    /// <summary>Създава активен потребител с роля „Наблюдател“ и връща идентификатора му.</summary>
    Task<long> RegisterAsync(RegistrationModel model, CancellationToken cancellationToken = default);
}
