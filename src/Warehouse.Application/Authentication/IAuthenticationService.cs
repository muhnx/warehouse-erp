using System.Threading;
using System.Threading.Tasks;

namespace Warehouse.Application.Authentication;

public enum SignInStatus
{
    Success = 1,
    InvalidCredentials = 2,
    LockedOut = 3,
    Inactive = 4,
}

/// <summary>Резултат от вход. При <see cref="SignInStatus.Success"/> има идентификатор на потребителя.</summary>
public sealed record SignInResult(SignInStatus Status, long? UserId, string? UserName, string? FullName, bool MustChangePassword, string Message);

/// <summary>Вход с потребителско име и парола, заключване след неуспешни опити и смяна на паролата.</summary>
public interface IAuthenticationService
{
    /// <summary>Проверява паролата. Не отваря сесията: това прави интерфейсът след успешен резултат.</summary>
    Task<SignInResult> SignInAsync(string userName, string password, CancellationToken cancellationToken = default);

    /// <summary>Смяна на паролата на текущия потребител. Изисква текущата парола.</summary>
    Task ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken cancellationToken = default);

    /// <summary>Записва изхода в журнала.</summary>
    Task SignOutAsync(CancellationToken cancellationToken = default);
}
