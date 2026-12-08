using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Audit;
using Warehouse.Application.Authentication;
using Warehouse.Application.Common;
using Warehouse.Application.Security;
using Warehouse.Application.Settings;
using Warehouse.Domain.Administration;
using Warehouse.Domain.Common;
using Warehouse.Domain.Security;
using Warehouse.Domain.Settings;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Tests.TestSupport;
using Xunit;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Tests.Application;

/// <summary>Етап 7: управление на потребители и роли, политика за вход и права за настройките.</summary>
public sealed class SecurityAdministrationTests
{
    private const string TemporaryPassword = "Vremenna-2026";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreateUser_StoresSaltedHashAndRequiresPasswordChangeAtFirstLogin()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IUserAdministrationService users = scenario.Host.Get<IUserAdministrationService>();
        long storekeeperRole = await RoleIdAsync(scenario, SystemRoles.Storekeeper);

        // Act
        long userId = await users.CreateAsync(NewUserIn("ivan", storekeeperRole, scenario.MainWarehouseId), TemporaryPassword, Ct);
        SignInResult login = await scenario.Host.Get<IAuthenticationService>().SignInAsync("ivan", TemporaryPassword, Ct);

        // Assert
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        User stored = await context.Users.Include(u => u.Warehouses).SingleAsync(u => u.Id == userId, Ct);
        Assert.NotEqual(TemporaryPassword, stored.PasswordHash);
        Assert.DoesNotContain(TemporaryPassword, stored.PasswordHash, StringComparison.Ordinal);
        Assert.False(string.IsNullOrEmpty(stored.PasswordSalt));
        Assert.True(stored.MustChangePassword);
        Assert.Equal(scenario.MainWarehouseId, Assert.Single(stored.Warehouses).WarehouseId);
        Assert.Equal(SignInStatus.Success, login.Status);
        Assert.True(login.MustChangePassword);
        AuditLog entry = await context.AuditLogs.SingleAsync(a => a.Action == AuditActions.Create && a.EntityType == "Потребител", Ct);
        Assert.Contains(SystemRoles.Storekeeper, entry.NewValuesJson, StringComparison.Ordinal);
        Assert.DoesNotContain(TemporaryPassword, entry.NewValuesJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateUser_WeakPasswordOrDuplicateName_IsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IUserAdministrationService users = scenario.Host.Get<IUserAdministrationService>();
        long viewerRole = await RoleIdAsync(scenario, SystemRoles.Viewer);
        await users.CreateAsync(NewUser("maria", viewerRole), TemporaryPassword, Ct);

        // Act
        Task Weak() => users.CreateAsync(NewUser("petar", viewerRole), "kratka", Ct);
        Task Duplicate() => users.CreateAsync(NewUser("MARIA", viewerRole), TemporaryPassword, Ct);
        Task NoRole() => users.CreateAsync(NewUser("georgi"), TemporaryPassword, Ct);

        // Assert
        await Assert.ThrowsAsync<DomainException>(Weak);
        await Assert.ThrowsAsync<DomainException>(Duplicate);
        await Assert.ThrowsAsync<DomainException>(NoRole);
    }

    [Fact]
    public async Task UpdateUser_OwnAccount_CannotBeDeactivatedOrLoseAdministratorRole()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IUserAdministrationService users = scenario.Host.Get<IUserAdministrationService>();
        UserDetailsDto admin = await users.GetAsync(1, Ct);
        long viewerRole = await RoleIdAsync(scenario, SystemRoles.Viewer);

        // Act
        Task Deactivate() => users.UpdateAsync(1, admin.Version, EditOf(admin) with { IsActive = false }, Ct);
        Task DropAdmin() => users.UpdateAsync(1, admin.Version, EditOf(admin) with { RoleIds = new[] { viewerRole } }, Ct);

        // Assert
        await Assert.ThrowsAsync<DomainException>(Deactivate);
        await Assert.ThrowsAsync<DomainException>(DropAdmin);
    }

    [Fact]
    public async Task UpdateUser_LastActiveAdministrator_CannotBeDeactivatedByAnotherManager()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long managerId = await CreateUserWithPermissionsAsync(scenario, "usermanager", Code(Resources.Users, Operations.Manage));
        scenario.Host.SignInAs(managerId, "usermanager");
        IUserAdministrationService users = scenario.Host.Get<IUserAdministrationService>();
        UserDetailsDto admin = await users.GetAsync(1, Ct);

        // Act
        Task Deactivate() => users.UpdateAsync(1, admin.Version, EditOf(admin) with { IsActive = false }, Ct);

        // Assert
        DomainException error = await Assert.ThrowsAsync<DomainException>(Deactivate);
        Assert.Contains("администратор", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UpdateUser_ChangesRolesWarehousesAndActivity_AndWritesAudit()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IUserAdministrationService users = scenario.Host.Get<IUserAdministrationService>();
        long viewerRole = await RoleIdAsync(scenario, SystemRoles.Viewer);
        long managerRole = await RoleIdAsync(scenario, SystemRoles.Manager);
        long userId = await users.CreateAsync(NewUser("elena", viewerRole), TemporaryPassword, Ct);
        UserDetailsDto before = await users.GetAsync(userId, Ct);

        // Act
        await users.UpdateAsync(userId, before.Version, EditOf(before) with
        {
            FullName = "Елена Петрова",
            IsActive = false,
            RoleIds = new[] { managerRole },
            WarehouseIds = new[] { scenario.MainWarehouseId },
        }, Ct);

        // Assert
        UserDetailsDto after = await users.GetAsync(userId, Ct);
        Assert.Equal("Елена Петрова", after.FullName);
        Assert.False(after.IsActive);
        Assert.Equal(new[] { managerRole }, after.RoleIds);
        Assert.Equal(new[] { scenario.MainWarehouseId }, after.WarehouseIds);
        SignInResult login = await scenario.Host.Get<IAuthenticationService>().SignInAsync("elena", TemporaryPassword, Ct);
        Assert.Equal(SignInStatus.Inactive, login.Status);
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        AuditLog entry = await context.AuditLogs.SingleAsync(a => a.Action == AuditActions.Update && a.EntityType == "Потребител", Ct);
        Assert.Contains(SystemRoles.Viewer, entry.OldValuesJson, StringComparison.Ordinal);
        Assert.Contains(SystemRoles.Manager, entry.NewValuesJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResetPassword_LockedUser_UnlocksAndRequiresNewPasswordChange()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IUserAdministrationService users = scenario.Host.Get<IUserAdministrationService>();
        IAuthenticationService authentication = scenario.Host.Get<IAuthenticationService>();
        await scenario.Host.Get<ISettingsService>().SetAsync(SettingKeys.LoginMaxFailedAttempts, "2", Ct);
        long userId = await users.CreateAsync(NewUser("stoyan", await RoleIdAsync(scenario, SystemRoles.Viewer)), TemporaryPassword, Ct);
        await authentication.SignInAsync("stoyan", "Greshna-1111", Ct);
        await authentication.SignInAsync("stoyan", "Greshna-2222", Ct);
        Assert.True((await users.GetAsync(userId, Ct)).IsLockedOut);
        scenario.Host.SignInAs(1, "admin");

        // Act
        await users.ResetPasswordAsync(userId, "Nova-Vremenna-77", Ct);
        SignInResult oldPassword = await authentication.SignInAsync("stoyan", TemporaryPassword, Ct);
        SignInResult newPassword = await authentication.SignInAsync("stoyan", "Nova-Vremenna-77", Ct);

        // Assert
        Assert.Equal(SignInStatus.InvalidCredentials, oldPassword.Status);
        Assert.Equal(SignInStatus.Success, newPassword.Status);
        Assert.True(newPassword.MustChangePassword);
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        Assert.True(await context.AuditLogs.AnyAsync(a => a.Action == AuditActions.PasswordReset && a.EntityId == userId.ToString(System.Globalization.CultureInfo.InvariantCulture), Ct));
    }

    [Fact]
    public async Task ResetPassword_OwnAccount_IsRejected()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IUserAdministrationService users = scenario.Host.Get<IUserAdministrationService>();

        // Act
        Task Reset() => users.ResetPasswordAsync(1, "Nova-Vremenna-77", Ct);

        // Assert
        await Assert.ThrowsAsync<DomainException>(Reset);
    }

    [Fact]
    public async Task Unlock_LockedUser_CanSignInAgainBeforeLockoutExpires()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IUserAdministrationService users = scenario.Host.Get<IUserAdministrationService>();
        IAuthenticationService authentication = scenario.Host.Get<IAuthenticationService>();
        await scenario.Host.Get<ISettingsService>().SetAsync(SettingKeys.LoginMaxFailedAttempts, "1", Ct);
        long userId = await users.CreateAsync(NewUser("nikola", await RoleIdAsync(scenario, SystemRoles.Viewer)), TemporaryPassword, Ct);
        await authentication.SignInAsync("nikola", "Greshna-1111", Ct);
        SignInResult locked = await authentication.SignInAsync("nikola", TemporaryPassword, Ct);
        scenario.Host.SignInAs(1, "admin");

        // Act
        await users.UnlockAsync(userId, Ct);
        SignInResult afterUnlock = await authentication.SignInAsync("nikola", TemporaryPassword, Ct);

        // Assert
        Assert.Equal(SignInStatus.LockedOut, locked.Status);
        Assert.Equal(SignInStatus.Success, afterUnlock.Status);
    }

    [Fact]
    public async Task UserAndRoleAdministration_WithoutPermission_IsDenied()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long viewerId = await CreateUserWithPermissionsAsync(scenario, "viewer", Code(Resources.Reports, Operations.View));
        scenario.Host.SignInAs(viewerId, "viewer");

        // Act
        Task ListUsers() => scenario.Host.Get<IUserAdministrationService>().GetUsersAsync(null, includeInactive: true, Ct);
        Task ListRoles() => scenario.Host.Get<IRoleService>().GetRolesAsync(Ct);
        Task ReadAudit() => scenario.Host.Get<IAuditLogService>().SearchAsync(new AuditSearch(), new PageRequest(), Ct);
        Task ChangeSetting() => scenario.Host.Get<ISettingsService>().SetAsync(SettingKeys.LoginLockoutMinutes, "30", Ct);

        // Assert
        await Assert.ThrowsAsync<AccessDeniedException>(ListUsers);
        await Assert.ThrowsAsync<AccessDeniedException>(ListRoles);
        await Assert.ThrowsAsync<AccessDeniedException>(ReadAudit);
        await Assert.ThrowsAsync<AccessDeniedException>(ChangeSetting);
        await scenario.Host.Get<ISettingsService>().SetAsync(SettingKeys.UiTheme, "Dark", Ct);
    }

    [Fact]
    public async Task AdministratorRole_CannotLosePermissionsOrBeRenamedOrDeleted()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IRoleService roles = scenario.Host.Get<IRoleService>();
        RoleDetailsDto admin = await roles.GetAsync(await RoleIdAsync(scenario, SystemRoles.Administrator), Ct);
        var fewer = new RoleEditModel(admin.Name, admin.Description, true, admin.PermissionIds.Skip(1).ToList());
        var renamed = new RoleEditModel("Шеф", admin.Description, true, admin.PermissionIds);
        var describe = new RoleEditModel(admin.Name, "Пълен достъп до системата", true, admin.PermissionIds);

        // Act
        Task RemovePermission() => roles.UpdateAsync(admin.Id, admin.Version, fewer, Ct);
        Task Rename() => roles.UpdateAsync(admin.Id, admin.Version, renamed, Ct);
        Task Delete() => roles.DeleteAsync(admin.Id, admin.Version, Ct);

        // Assert
        Assert.True(admin.IsLocked);
        await Assert.ThrowsAsync<DomainException>(RemovePermission);
        await Assert.ThrowsAsync<DomainException>(Rename);
        await Assert.ThrowsAsync<DomainException>(Delete);
        await roles.UpdateAsync(admin.Id, admin.Version, describe, Ct);
        Assert.Equal("Пълен достъп до системата", (await roles.GetAsync(admin.Id, Ct)).Description);
    }

    [Fact]
    public async Task CustomRole_GrantsOnlySelectedPermissions_AndCannotBeDeletedWhileAssigned()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IRoleService roles = scenario.Host.Get<IRoleService>();
        IUserAdministrationService users = scenario.Host.Get<IUserAdministrationService>();
        long reportsView = (await roles.GetPermissionsAsync(Ct)).Single(p => p.Code == Code(Resources.Reports, Operations.View)).Id;

        // Act
        long roleId = await roles.CreateAsync(new RoleEditModel("Счетоводител", "Само справки", false, new[] { reportsView }), Ct);
        Task DuplicateName() => roles.CreateAsync(new RoleEditModel("счетоводител", null, false, Array.Empty<long>()), Ct);
        long userId = await users.CreateAsync(NewUser("acc", roleId), TemporaryPassword, Ct);
        RoleListItemDto listed = (await roles.GetRolesAsync(Ct)).Single(r => r.Id == roleId);
        Task DeleteAssigned() => roles.DeleteAsync(roleId, listed.Version, Ct);

        // Assert
        await Assert.ThrowsAsync<DomainException>(DuplicateName);
        Assert.Equal(1, listed.PermissionCount);
        Assert.Equal(1, listed.UserCount);
        await Assert.ThrowsAsync<DomainException>(DeleteAssigned);
        scenario.Host.SignInAs(userId, "acc");
        UserAccess access = await scenario.Host.Get<IPermissionService>().GetAccessAsync(Ct);
        Assert.True(access.Has(Code(Resources.Reports, Operations.View)));
        Assert.False(access.Has(Code(Resources.Reports, Operations.Export)));
        Assert.False(access.CanAccessWarehouse(scenario.MainWarehouseId));
    }

    [Fact]
    public async Task CustomRole_NotAssigned_CanBeDeleted()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IRoleService roles = scenario.Host.Get<IRoleService>();
        long roleId = await roles.CreateAsync(new RoleEditModel("Временна", null, false, Array.Empty<long>()), Ct);
        RoleDetailsDto role = await roles.GetAsync(roleId, Ct);

        // Act
        await roles.DeleteAsync(roleId, role.Version, Ct);

        // Assert
        Assert.DoesNotContain(await roles.GetRolesAsync(Ct), r => r.Id == roleId);
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        Assert.True(await context.AuditLogs.AnyAsync(a => a.Action == AuditActions.Delete && a.EntityType == "Роля", Ct));
    }

    [Theory]
    [InlineData(SettingKeys.LoginMaxFailedAttempts, "0")]
    [InlineData(SettingKeys.LoginMaxFailedAttempts, "abc")]
    [InlineData(SettingKeys.LoginLockoutMinutes, "5000")]
    [InlineData(SettingKeys.BackupKeepCount, "0")]
    [InlineData(SettingKeys.BackupOnExit, "maybe")]
    [InlineData(SettingKeys.BackupFolder, "relative\\folder")]
    [InlineData(SettingKeys.ReservationValidityDays, "400")]
    [InlineData(SettingKeys.ReservationValidityDays, "-1")]
    public async Task SetSetting_InvalidValue_IsRejected(string key, string value)
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);

        // Act
        Task Set() => scenario.Host.Get<ISettingsService>().SetAsync(key, value, Ct);

        // Assert
        await Assert.ThrowsAsync<DomainException>(Set);
    }

    [Fact]
    public async Task SetSetting_ValidChange_IsAuditedWithOldAndNewValue()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);

        // Act
        await scenario.Host.Get<ISettingsService>().SetAsync(SettingKeys.LoginLockoutMinutes, "30", Ct);

        // Assert
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        AuditLog entry = await context.AuditLogs.SingleAsync(a => a.Action == AuditActions.SettingChange, Ct);
        Assert.Equal(SettingKeys.LoginLockoutMinutes, entry.EntityId);
        Assert.Contains(DefaultSettings.Values[SettingKeys.LoginLockoutMinutes], entry.OldValuesJson, StringComparison.Ordinal);
        Assert.Contains("30", entry.NewValuesJson, StringComparison.Ordinal);
    }

    private static UserEditModel NewUser(string userName, params long[] roleIds) => NewUserIn(userName, roleIds.FirstOrDefault(), null) with
    {
        RoleIds = roleIds,
    };

    private static UserEditModel NewUserIn(string userName, long roleId, long? warehouseId) => new()
    {
        UserName = userName,
        FullName = "Тестов " + userName,
        RoleIds = roleId == 0 ? Array.Empty<long>() : new[] { roleId },
        WarehouseIds = warehouseId is long id ? new[] { id } : Array.Empty<long>(),
    };

    private static UserEditModel EditOf(UserDetailsDto details) => new()
    {
        UserName = details.UserName,
        FullName = details.FullName,
        Email = details.Email,
        IsActive = details.IsActive,
        AllowNegativeStock = details.AllowNegativeStock,
        RoleIds = details.RoleIds,
        WarehouseIds = details.WarehouseIds,
    };

    private static async Task<long> RoleIdAsync(StockScenario scenario, string name)
    {
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        return await context.Roles.Where(r => r.Name == name).Select(r => r.Id).SingleAsync(Ct);
    }

    private static async Task<long> CreateUserWithPermissionsAsync(StockScenario scenario, string userName, params string[] permissionCodes)
    {
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        var role = new Role("Роля " + userName, null, grantsAllWarehouses: true);
        foreach (long permissionId in await context.Permissions.Where(p => permissionCodes.Contains(p.Code)).Select(p => p.Id).ToListAsync(Ct))
        {
            role.Grant(permissionId);
        }

        context.Roles.Add(role);
        await context.SaveChangesAsync(Ct);
        var user = new User(userName, "Тестов потребител", scenario.Host.Get<IPasswordHasher>().Hash("Viewer-Pass-2026!"), mustChangePassword: false);
        user.AssignRole(role.Id);
        context.Users.Add(user);
        await context.SaveChangesAsync(Ct);
        return user.Id;
    }
}
