using System;
using System.Collections.Generic;
using System.Linq;
using Warehouse.Domain.Common;

namespace Warehouse.Domain.Security;

/// <summary>Локален потребител. Паролата се пази само като осолен PBKDF2 хеш.</summary>
public sealed class User : AuditableEntity
{
    public const int MaxUserNameLength = 50;
    public const int MaxFullNameLength = 150;
    public const string InitialAdministratorUserName = "admin";

    private readonly List<UserRole> _roles = new();
    private readonly List<UserWarehouse> _warehouses = new();

    private User()
    {
        UserName = string.Empty;
        NormalizedUserName = string.Empty;
        FullName = string.Empty;
        PasswordHash = string.Empty;
        PasswordSalt = string.Empty;
    }

    public User(string userName, string fullName, PasswordHashResult password, bool mustChangePassword)
    {
        ArgumentNullException.ThrowIfNull(password);
        UserName = Guard.Required(userName, "Потребителско име", MaxUserNameLength);
        if (UserName.Any(char.IsWhiteSpace))
        {
            throw new DomainException("Потребителското име не може да съдържа интервали.");
        }

        NormalizedUserName = Codes.Normalize(UserName);
        FullName = Guard.Required(fullName, "Име", MaxFullNameLength);
        PasswordHash = password.Hash;
        PasswordSalt = password.Salt;
        PasswordIterations = password.Iterations;
        MustChangePassword = mustChangePassword;
        IsActive = true;
    }

    public string UserName { get; private set; }

    public string NormalizedUserName { get; private set; }

    public string FullName { get; private set; }

    public string? Email { get; private set; }

    /// <summary>Хеш в Base64.</summary>
    public string PasswordHash { get; private set; }

    /// <summary>Случайна сол в Base64.</summary>
    public string PasswordSalt { get; private set; }

    public int PasswordIterations { get; private set; }

    public DateTime? PasswordChangedAtUtc { get; private set; }

    public bool MustChangePassword { get; private set; }

    public int FailedLoginCount { get; private set; }

    public DateTime? LockoutEndUtc { get; private set; }

    public DateTime? LastLoginUtc { get; private set; }

    /// <summary>Лично разрешение за изписване при недостатъчна наличност.</summary>
    public bool AllowNegativeStock { get; private set; }

    public bool IsActive { get; private set; }

    public IReadOnlyList<UserRole> Roles => _roles.AsReadOnly();

    public IReadOnlyList<UserWarehouse> Warehouses => _warehouses.AsReadOnly();

    public void UpdateDetails(string fullName, string? email)
    {
        FullName = Guard.Required(fullName, "Име", MaxFullNameLength);
        Email = EmailAddress.Validate(email, "Имейл");
    }

    public void SetAllowNegativeStock(bool allow) => AllowNegativeStock = allow;

    /// <summary>Сменя паролата. При временна парола (зададена от администратор) се изисква смяна при следващ вход.</summary>
    public void ChangePassword(PasswordHashResult password, bool isTemporary, DateTime atUtc)
    {
        ArgumentNullException.ThrowIfNull(password);
        PasswordHash = password.Hash;
        PasswordSalt = password.Salt;
        PasswordIterations = password.Iterations;
        PasswordChangedAtUtc = Guard.Utc(atUtc, nameof(atUtc));
        MustChangePassword = isTemporary;
    }

    /// <summary>Подменя хеша с по-силен (повече итерации) без да променя статуса на паролата.</summary>
    public void UpgradePasswordHash(PasswordHashResult password)
    {
        ArgumentNullException.ThrowIfNull(password);
        PasswordHash = password.Hash;
        PasswordSalt = password.Salt;
        PasswordIterations = password.Iterations;
    }

    public bool IsLockedOut(DateTime nowUtc) => LockoutEndUtc is not null && LockoutEndUtc > nowUtc;

    /// <summary>Отчита неуспешен вход. Връща true, ако потребителят е заключен в резултат.</summary>
    public bool RegisterFailedLogin(int maxFailedAttempts, TimeSpan lockoutDuration, DateTime nowUtc)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFailedAttempts, 1);

        Guard.Utc(nowUtc, nameof(nowUtc));
        FailedLoginCount++;
        if (FailedLoginCount < maxFailedAttempts)
        {
            return false;
        }

        LockoutEndUtc = nowUtc.Add(lockoutDuration);
        FailedLoginCount = 0;
        return true;
    }

    public void RegisterSuccessfulLogin(DateTime nowUtc)
    {
        LastLoginUtc = Guard.Utc(nowUtc, nameof(nowUtc));
        FailedLoginCount = 0;
        LockoutEndUtc = null;
    }

    public void Unlock()
    {
        FailedLoginCount = 0;
        LockoutEndUtc = null;
    }

    /// <param name="isLastActiveAdministrator">Изчислява се от приложния слой.</param>
    public void Deactivate(bool isLastActiveAdministrator)
    {
        if (isLastActiveAdministrator)
        {
            throw new DomainException("Не може да деактивирате последния активен администратор.");
        }

        IsActive = false;
    }

    public void Activate() => IsActive = true;

    public void AssignRole(long roleId)
    {
        Guard.Id(roleId, "Роля");
        if (_roles.All(r => r.RoleId != roleId))
        {
            _roles.Add(new UserRole(roleId));
        }
    }

    public void RemoveRole(long roleId, bool isLastActiveAdministrator)
    {
        UserRole? role = _roles.FirstOrDefault(r => r.RoleId == roleId);
        if (role is null)
        {
            return;
        }

        if (isLastActiveAdministrator)
        {
            throw new DomainException("Не може да премахнете ролята на последния активен администратор.");
        }

        _roles.Remove(role);
    }

    public void AllowWarehouse(long warehouseId)
    {
        Guard.Id(warehouseId, "Склад");
        if (_warehouses.All(w => w.WarehouseId != warehouseId))
        {
            _warehouses.Add(new UserWarehouse(warehouseId));
        }
    }

    public void DisallowWarehouse(long warehouseId)
    {
        UserWarehouse? item = _warehouses.FirstOrDefault(w => w.WarehouseId == warehouseId);
        if (item is not null)
        {
            _warehouses.Remove(item);
        }
    }
}
