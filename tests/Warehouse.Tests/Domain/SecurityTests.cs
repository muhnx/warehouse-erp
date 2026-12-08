using System;
using System.Linq;
using Warehouse.Domain.Administration;
using Warehouse.Domain.Common;
using Warehouse.Domain.Security;
using Xunit;

namespace Warehouse.Tests.Domain;

public sealed class SecurityTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);
    private static readonly bool[] ExpectedLockoutSequence = { false, false, false, false, true };
    private static readonly PasswordHashResult Password = new("aGFzaA==", "c2FsdA==", 600_000);

    [Fact]
    public void RegisterFailedLogin_FifthAttempt_LocksUserForFifteenMinutes()
    {
        // Arrange
        var user = new User("ivan", "Иван Петров", Password, mustChangePassword: false);

        // Act
        bool[] results = Enumerable.Range(0, 5)
            .Select(_ => user.RegisterFailedLogin(5, TimeSpan.FromMinutes(15), Now))
            .ToArray();

        // Assert
        Assert.Equal(ExpectedLockoutSequence, results);
        Assert.True(user.IsLockedOut(Now.AddMinutes(14)));
        Assert.False(user.IsLockedOut(Now.AddMinutes(15)));
    }

    [Fact]
    public void RegisterSuccessfulLogin_AfterFailures_ResetsCounter()
    {
        // Arrange
        var user = new User("ivan", "Иван Петров", Password, false);
        user.RegisterFailedLogin(5, TimeSpan.FromMinutes(15), Now);

        // Act
        user.RegisterSuccessfulLogin(Now);

        // Assert
        Assert.Equal(0, user.FailedLoginCount);
        Assert.Equal(Now, user.LastLoginUtc);
    }

    [Fact]
    public void Deactivate_LastAdministrator_ThrowsDomainException()
    {
        // Arrange
        var user = new User("admin", "Администратор", Password, true);

        // Act
        Action act = () => user.Deactivate(isLastActiveAdministrator: true);

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void ChangePassword_ByUser_ClearsMustChangePassword()
    {
        // Arrange
        var user = new User("admin", "Администратор", Password, mustChangePassword: true);

        // Act
        user.ChangePassword(new PasswordHashResult("bmV3", "c2FsdDI=", 600_000), isTemporary: false, Now);

        // Assert
        Assert.False(user.MustChangePassword);
        Assert.Equal(Now, user.PasswordChangedAtUtc);
    }

    [Fact]
    public void SystemRoles_AllPermissionCodes_ExistInCatalog()
    {
        // Arrange
        var catalog = PermissionCatalog.All.Select(p => p.Code).ToHashSet(StringComparer.Ordinal);

        // Act
        var unknown = SystemRoles.All.SelectMany(r => r.PermissionCodes).Where(c => !catalog.Contains(c)).ToList();

        // Assert
        Assert.Empty(unknown);
        Assert.Equal(catalog.Count, PermissionCatalog.All.Count);
    }

    [Fact]
    public void SystemRoles_Matrix_FollowsStageOneDesign()
    {
        // Arrange
        SystemRoleDefinition manager = SystemRoles.All.Single(r => r.Name == SystemRoles.Manager);
        SystemRoleDefinition storekeeper = SystemRoles.All.Single(r => r.Name == SystemRoles.Storekeeper);
        SystemRoleDefinition viewer = SystemRoles.All.Single(r => r.Name == SystemRoles.Viewer);

        // Act
        // Assert
        Assert.DoesNotContain("Users.Manage", manager.PermissionCodes);
        Assert.DoesNotContain("Documents.Reverse", manager.PermissionCodes);
        Assert.Contains("Receipts.Cancel", manager.PermissionCodes);
        Assert.Contains("Inventory.Approve", manager.PermissionCodes);
        Assert.Contains("Receipts.Edit", storekeeper.PermissionCodes);
        Assert.DoesNotContain("Receipts.Post", storekeeper.PermissionCodes);
        Assert.DoesNotContain("Reports.ViewCost", storekeeper.PermissionCodes);
        Assert.Contains("Inventory.Count", storekeeper.PermissionCodes);
        Assert.All(viewer.PermissionCodes, c => Assert.True(c.EndsWith(".View", StringComparison.Ordinal) || c.StartsWith("Reports.", StringComparison.Ordinal)));
        Assert.False(storekeeper.GrantsAllWarehouses);
        Assert.True(manager.GrantsAllWarehouses);
    }

    [Fact]
    public void AuditLog_ChainedEntries_DetectTampering()
    {
        // Arrange
        AuditLog first = AuditLog.Create(Entry("Създаване"), previousHash: null);
        AuditLog second = AuditLog.Create(Entry("Промяна"), first.Hash);

        // Act
        typeof(AuditLog).GetProperty(nameof(AuditLog.Reason))!.SetValue(second, "подменено");

        // Assert
        Assert.True(first.HasValidHash());
        Assert.Equal(first.Hash, second.PreviousHash);
        Assert.False(second.HasValidHash());
        Assert.Equal(64, first.Hash.Length);
    }

    private static AuditEntryData Entry(string action) => new()
    {
        OccurredAtUtc = Now,
        UserId = 1,
        UserName = "admin",
        MachineName = "PC-1",
        Action = action,
        EntityType = "Product",
        EntityId = "5",
    };
}
