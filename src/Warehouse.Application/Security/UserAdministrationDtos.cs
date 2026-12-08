using System;
using System.Collections.Generic;

namespace Warehouse.Application.Security;

/// <summary>Ред в списъка с потребители.</summary>
public sealed record UserListItemDto(
    long Id,
    string UserName,
    string FullName,
    string? Email,
    string Roles,
    bool IsActive,
    bool IsLockedOut,
    bool MustChangePassword,
    DateTime? LastLoginUtc);

/// <summary>Данни на потребител за редактора.</summary>
public sealed record UserDetailsDto
{
    public required long Id { get; init; }

    public required long Version { get; init; }

    public required string UserName { get; init; }

    public required string FullName { get; init; }

    public string? Email { get; init; }

    public required bool IsActive { get; init; }

    public required bool IsLockedOut { get; init; }

    public required bool MustChangePassword { get; init; }

    public required bool AllowNegativeStock { get; init; }

    public required IReadOnlyList<long> RoleIds { get; init; }

    public required IReadOnlyList<long> WarehouseIds { get; init; }

    public DateTime? LastLoginUtc { get; init; }

    public DateTime? PasswordChangedAtUtc { get; init; }

    public required DateTime CreatedAtUtc { get; init; }

    public DateTime? ModifiedAtUtc { get; init; }
}

/// <summary>Данни от редактора на потребител.</summary>
public sealed record UserEditModel
{
    public required string UserName { get; init; }

    public required string FullName { get; init; }

    public string? Email { get; init; }

    public bool IsActive { get; init; } = true;

    public bool AllowNegativeStock { get; init; }

    public IReadOnlyCollection<long> RoleIds { get; init; } = Array.Empty<long>();

    public IReadOnlyCollection<long> WarehouseIds { get; init; } = Array.Empty<long>();
}

/// <summary>Роля за избор в редактора на потребител.</summary>
public sealed record RoleChoiceDto(long Id, string Name, string? Description, bool GrantsAllWarehouses, bool IsSystem);

/// <summary>Ред в списъка с роли.</summary>
public sealed record RoleListItemDto(long Id, long Version, string Name, string? Description, bool IsSystem, bool GrantsAllWarehouses, int PermissionCount, int UserCount);

/// <summary>Право от каталога, групирано по ресурс.</summary>
public sealed record PermissionDto(long Id, string Code, string Resource, string ResourceName, string Operation, string Description);

/// <summary>Роля с правата ѝ за редактора.</summary>
public sealed record RoleDetailsDto(long Id, long Version, string Name, string? Description, bool IsSystem, bool GrantsAllWarehouses, bool IsLocked, IReadOnlyList<long> PermissionIds);

/// <summary>Данни от редактора на роля.</summary>
public sealed record RoleEditModel(string Name, string? Description, bool GrantsAllWarehouses, IReadOnlyCollection<long> PermissionIds);

/// <summary>Склад за избор на достъп на потребител.</summary>
public sealed record WarehouseChoiceDto(long Id, string Code, string Name, bool IsActive);
