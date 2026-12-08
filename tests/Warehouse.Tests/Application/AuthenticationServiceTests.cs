using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Audit;
using Warehouse.Application.Authentication;
using Warehouse.Domain.Common;
using Warehouse.Domain.Security;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Application;

/// <summary>Вход, заключване след неуспешни опити, задължителна смяна на първоначалната парола и политика за пароли.</summary>
public sealed class AuthenticationServiceTests
{
    private const string NewPassword = "Sklad-Parola-2027";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SignIn_InitialAdministrator_SucceedsAndRequiresPasswordChange()
    {
        // Arrange
        await using TestHost host = await CreateHostAsync();

        // Act
        SignInResult result = await host.Get<IAuthenticationService>().SignInAsync("admin", TestHost.InitialAdminPassword, Ct);

        // Assert
        Assert.Equal(SignInStatus.Success, result.Status);
        Assert.True(result.MustChangePassword);
        Assert.Equal(User.InitialAdministratorUserName, result.UserName);
    }

    [Fact]
    public async Task SignIn_UnknownUserAndWrongPassword_ReturnSameMessage()
    {
        // Arrange
        await using TestHost host = await CreateHostAsync();
        var authentication = host.Get<IAuthenticationService>();

        // Act
        SignInResult unknown = await authentication.SignInAsync("nobody", "Whatever-123", Ct);
        SignInResult wrong = await authentication.SignInAsync("admin", "Wrong-Password-1", Ct);

        // Assert
        Assert.Equal(SignInStatus.InvalidCredentials, unknown.Status);
        Assert.Equal(SignInStatus.InvalidCredentials, wrong.Status);
        Assert.Equal(unknown.Message, wrong.Message);
        Assert.Null(unknown.UserId);
    }

    [Fact]
    public async Task SignIn_AfterMaxFailedAttempts_LocksAccountUntilLockoutExpires()
    {
        // Arrange
        await using TestHost host = await CreateHostAsync();
        var authentication = host.Get<IAuthenticationService>();
        SignInResult last = null!;

        // Act
        for (int attempt = 0; attempt < 5; attempt++)
        {
            last = await authentication.SignInAsync("admin", "Wrong-Password-1", Ct);
        }

        SignInResult whileLocked = await authentication.SignInAsync("admin", TestHost.InitialAdminPassword, Ct);
        host.Clock.Advance(TimeSpan.FromMinutes(16));
        SignInResult afterLockout = await authentication.SignInAsync("admin", TestHost.InitialAdminPassword, Ct);

        // Assert
        Assert.Equal(SignInStatus.LockedOut, last.Status);
        Assert.Equal(SignInStatus.LockedOut, whileLocked.Status);
        Assert.Equal(SignInStatus.Success, afterLockout.Status);
    }

    [Fact]
    public async Task SignIn_SuccessfulLogin_ResetsFailedAttemptCounter()
    {
        // Arrange
        await using TestHost host = await CreateHostAsync();
        var authentication = host.Get<IAuthenticationService>();
        for (int attempt = 0; attempt < 4; attempt++)
        {
            await authentication.SignInAsync("admin", "Wrong-Password-1", Ct);
        }

        // Act
        await authentication.SignInAsync("admin", TestHost.InitialAdminPassword, Ct);
        SignInResult afterReset = await authentication.SignInAsync("admin", "Wrong-Password-1", Ct);

        // Assert
        Assert.Equal(SignInStatus.InvalidCredentials, afterReset.Status);
    }

    [Fact]
    public async Task ChangePassword_ValidNewPassword_ClearsMandatoryChange()
    {
        // Arrange
        await using TestHost host = await CreateHostAsync();
        var authentication = host.Get<IAuthenticationService>();
        SignInResult first = await authentication.SignInAsync("admin", TestHost.InitialAdminPassword, Ct);
        host.SignInAs(first.UserId!.Value, first.UserName!);

        // Act
        await authentication.ChangePasswordAsync(TestHost.InitialAdminPassword, NewPassword, Ct);
        SignInResult withOld = await authentication.SignInAsync("admin", TestHost.InitialAdminPassword, Ct);
        SignInResult withNew = await authentication.SignInAsync("admin", NewPassword, Ct);

        // Assert
        Assert.Equal(SignInStatus.InvalidCredentials, withOld.Status);
        Assert.Equal(SignInStatus.Success, withNew.Status);
        Assert.False(withNew.MustChangePassword);
    }

    [Theory]
    [InlineData("Kratka1")]
    [InlineData("bezcifrinikakvi")]
    [InlineData("1234567890")]
    [InlineData("admin")]
    public async Task ChangePassword_PasswordViolatingPolicy_IsRejected(string candidate)
    {
        // Arrange
        await using TestHost host = await CreateHostAsync();
        var authentication = host.Get<IAuthenticationService>();
        SignInResult first = await authentication.SignInAsync("admin", TestHost.InitialAdminPassword, Ct);
        host.SignInAs(first.UserId!.Value, first.UserName!);

        // Act
        Task Act() => authentication.ChangePasswordAsync(TestHost.InitialAdminPassword, candidate, Ct);

        // Assert
        await Assert.ThrowsAsync<DomainException>(Act);
    }

    [Fact]
    public async Task ChangePassword_WrongCurrentPassword_IsRejected()
    {
        // Arrange
        await using TestHost host = await CreateHostAsync();
        var authentication = host.Get<IAuthenticationService>();
        SignInResult first = await authentication.SignInAsync("admin", TestHost.InitialAdminPassword, Ct);
        host.SignInAs(first.UserId!.Value, first.UserName!);

        // Act
        DomainException error = await Assert.ThrowsAsync<DomainException>(() => authentication.ChangePasswordAsync("Not-The-Password-1", NewPassword, Ct));

        // Assert
        Assert.Contains("Текущата парола", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SignIn_WritesSuccessAndFailureToAuditLog()
    {
        // Arrange
        await using TestHost host = await CreateHostAsync();
        var authentication = host.Get<IAuthenticationService>();

        // Act
        await authentication.SignInAsync("admin", "Wrong-Password-1", Ct);
        await authentication.SignInAsync("admin", TestHost.InitialAdminPassword, Ct);

        // Assert
        await using WarehouseDbContext context = await host.Get<IDbContextFactory<WarehouseDbContext>>().CreateDbContextAsync(Ct);
        var actions = await context.AuditLogs.AsNoTracking().Where(a => a.UserName == "admin").Select(a => a.Action).ToListAsync(Ct);
        Assert.Contains(AuditActions.LoginFailed, actions);
        Assert.Contains(AuditActions.Login, actions);
    }

    [Fact]
    public void PasswordPolicy_AcceptsStrongPasswordAndRejectsUserName()
    {
        // Act
        Exception? strong = Record.Exception(() => PasswordPolicy.Validate(NewPassword, "ivan"));
        Exception? sameAsUser = Record.Exception(() => PasswordPolicy.Validate("Ivanov2027", "ivanov2027"));

        // Assert
        Assert.Null(strong);
        Assert.IsType<DomainException>(sameAsUser);
    }

    private static async Task<TestHost> CreateHostAsync()
    {
        var host = new TestHost();
        await using WarehouseDbContext context = await host.CreateInitializedContextAsync(Ct);
        return host;
    }
}
