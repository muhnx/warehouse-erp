using System;

namespace Warehouse.Domain.Security;

/// <summary>Резултат от хеширане на парола: хеш и сол в Base64 и броят итерации.</summary>
public sealed record PasswordHashResult
{
    public PasswordHashResult(string hash, string salt, int iterations)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hash);
        ArgumentException.ThrowIfNullOrWhiteSpace(salt);
        ArgumentOutOfRangeException.ThrowIfLessThan(iterations, 1);
        Hash = hash;
        Salt = salt;
        Iterations = iterations;
    }

    public string Hash { get; }

    public string Salt { get; }

    public int Iterations { get; }
}
