using Warehouse.Domain.Security;

namespace Warehouse.Application.Abstractions;

public enum PasswordVerificationResult
{
    Failed = 0,
    Success = 1,

    /// <summary>Паролата е вярна, но хешът е с по-малко итерации от текущите и трябва да се обнови.</summary>
    SuccessRehashNeeded = 2,
}

/// <summary>Осолено хеширане на пароли. Реализацията е в Infrastructure (PBKDF2-HMAC-SHA256).</summary>
public interface IPasswordHasher
{
    PasswordHashResult Hash(string password);

    PasswordVerificationResult Verify(string password, string hash, string salt, int iterations);
}
