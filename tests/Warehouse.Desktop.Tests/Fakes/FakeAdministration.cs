using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Warehouse.Application.Backups;
using Warehouse.Application.Security;

namespace Warehouse.Desktop.Tests.Fakes;

public sealed class FakeUserAdministration : IUserAdministrationService
{
    public UserDetailsDto? Existing { get; set; }

    public List<(UserEditModel Model, string Password)> Created { get; } = new();

    public List<(long Id, long Version, UserEditModel Model)> Updated { get; } = new();

    public List<(long Id, string Password)> Resets { get; } = new();

    public Task<IReadOnlyList<UserListItemDto>> GetUsersAsync(string? text, bool includeInactive, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<UserListItemDto>>(Array.Empty<UserListItemDto>());

    public Task<UserDetailsDto> GetAsync(long userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Existing ?? throw new InvalidOperationException("Няма потребител."));

    public Task<IReadOnlyList<RoleChoiceDto>> GetRoleChoicesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<RoleChoiceDto>>(new[]
        {
            new RoleChoiceDto(1, "Администратор", null, GrantsAllWarehouses: true, IsSystem: true),
            new RoleChoiceDto(3, "Складов служител", null, GrantsAllWarehouses: false, IsSystem: true),
        });

    public Task<IReadOnlyList<WarehouseChoiceDto>> GetWarehouseChoicesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<WarehouseChoiceDto>>(new[]
        {
            new WarehouseChoiceDto(10, "MAIN", "Основен склад", IsActive: true),
            new WarehouseChoiceDto(11, "W2", "Склад 2", IsActive: true),
        });

    public Task<long> CreateAsync(UserEditModel model, string temporaryPassword, CancellationToken cancellationToken = default)
    {
        Created.Add((model, temporaryPassword));
        return Task.FromResult(100L);
    }

    public Task UpdateAsync(long userId, long expectedVersion, UserEditModel model, CancellationToken cancellationToken = default)
    {
        Updated.Add((userId, expectedVersion, model));
        return Task.CompletedTask;
    }

    public Task ResetPasswordAsync(long userId, string temporaryPassword, CancellationToken cancellationToken = default)
    {
        Resets.Add((userId, temporaryPassword));
        return Task.CompletedTask;
    }

    public Task UnlockAsync(long userId, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public sealed class FakeRoles : IRoleService
{
    public RoleDetailsDto? Details { get; set; }

    public List<RoleEditModel> Saved { get; } = new();

    public Task<IReadOnlyList<RoleListItemDto>> GetRolesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<RoleListItemDto>>(Array.Empty<RoleListItemDto>());

    public Task<IReadOnlyList<PermissionDto>> GetPermissionsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<PermissionDto>>(new[]
        {
            new PermissionDto(1, "Products.View", "Products", "Артикули", "View", "Преглед на артикули"),
            new PermissionDto(2, "Products.Edit", "Products", "Артикули", "Edit", "Редакция на артикули"),
            new PermissionDto(3, "Reports.View", "Reports", "Справки", "View", "Преглед на справки"),
        });

    public Task<RoleDetailsDto> GetAsync(long roleId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Details ?? throw new InvalidOperationException("Няма роля."));

    public Task<long> CreateAsync(RoleEditModel model, CancellationToken cancellationToken = default)
    {
        Saved.Add(model);
        return Task.FromResult(50L);
    }

    public Task UpdateAsync(long roleId, long expectedVersion, RoleEditModel model, CancellationToken cancellationToken = default)
    {
        Saved.Add(model);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(long roleId, long expectedVersion, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public sealed class FakeBackups : IBackupService
{
    public List<string> Restored { get; } = new();

    public BackupSettingsDto? SavedSettings { get; private set; }

    public Task<BackupSettingsDto> GetSettingsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new BackupSettingsDto(string.Empty, @"C:\ProgramData\WarehouseErp\Backups", 20, true, 0));

    public Task SaveSettingsAsync(BackupSettingsDto settings, CancellationToken cancellationToken = default)
    {
        SavedSettings = settings;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<BackupItemDto>> GetBackupsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<BackupItemDto>>(new[]
        {
            new BackupItemDto(1, @"C:\Backups\warehouse_20261207_100000_manual.db", new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc), 2048, Warehouse.Domain.Enums.BackupKind.Manual, true, true, "admin"),
        });

    public Task<BackupItemDto> CreateBackupAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException("Не се използва в тестовете.");

    public Task<BackupItemDto?> CreateOnExitBackupAsync(CancellationToken cancellationToken = default) => Task.FromResult<BackupItemDto?>(null);

    public Task<BackupItemDto?> RunScheduledBackupAsync(CancellationToken cancellationToken = default) => Task.FromResult<BackupItemDto?>(null);

    public Task<BackupVerificationDto> VerifyAsync(string filePath, CancellationToken cancellationToken = default) =>
        Task.FromResult(new BackupVerificationDto(true, "Архивът е цял."));

    public Task<RestoreResultDto> RestoreAsync(string filePath, CancellationToken cancellationToken = default)
    {
        Restored.Add(filePath);
        return Task.FromResult(new RestoreResultDto(filePath, @"C:\Backups\protective.db"));
    }
}
