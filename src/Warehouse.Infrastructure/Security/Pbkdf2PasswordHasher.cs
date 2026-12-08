using System;
using System.Security.Cryptography;
using System.Text;
using Warehouse.Application.Abstractions;
using Warehouse.Domain.Security;

namespace Warehouse.Infrastructure.Security;

/// <summary>PBKDF2-HMAC-SHA256 с 16-байтова случайна сол и 32-байтов хеш.</summary>
internal sealed class Pbkdf2PasswordHasher : IPasswordHasher
{
    /// <summary>Препоръка на OWASP за PBKDF2-HMAC-SHA256.</summary>
    public const int DefaultIterations = 600_000;

    private const int SaltSize = 16;
    private const int HashSize = 32;

    private readonly int _iterations;

    public Pbkdf2PasswordHasher()
        : this(DefaultIterations)
    {
    }

    /// <summary>По-малък брой итерации се използва само в тестове за скорост.</summary>
    internal Pbkdf2PasswordHasher(int iterations)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(iterations, 1);
        _iterations = iterations;
    }

    public PasswordHashResult Hash(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] hash = Derive(password, salt, _iterations);
        return new PasswordHashResult(Convert.ToBase64String(hash), Convert.ToBase64String(salt), _iterations);
    }

    public PasswordVerificationResult Verify(string password, string hash, string salt, int iterations)
    {
        if (string.IsNullOrEmpty(password) || iterations < 1)
        {
            return PasswordVerificationResult.Failed;
        }

        byte[] expected;
        byte[] saltBytes;
        try
        {
            expected = Convert.FromBase64String(hash);
            saltBytes = Convert.FromBase64String(salt);
        }
        catch (FormatException)
        {
            return PasswordVerificationResult.Failed;
        }

        byte[] actual = Derive(password, saltBytes, iterations);
        if (!CryptographicOperations.FixedTimeEquals(actual, expected))
        {
            return PasswordVerificationResult.Failed;
        }

        return iterations < _iterations ? PasswordVerificationResult.SuccessRehashNeeded : PasswordVerificationResult.Success;
    }

    private static byte[] Derive(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, HashSize);
}
