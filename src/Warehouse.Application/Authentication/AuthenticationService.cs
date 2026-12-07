using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Audit;
using Warehouse.Application.Common;
using Warehouse.Application.Security;
using Warehouse.Application.Settings;
using Warehouse.Domain.Common;
using Warehouse.Domain.Security;
using Warehouse.Domain.Settings;

namespace Warehouse.Application.Authentication;

internal sealed class AuthenticationService : IAuthenticationService
{
    private const string EntityType = "Потребител";
    private const string InvalidCredentialsMessage = "Грешно потребителско име или парола.";

    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly IPasswordHasher _hasher;
    private readonly IAuditWriter _audit;
    private readonly ISettingsService _settings;
    private readonly ICurrentUserContext _currentUser;
    private readonly IPermissionService _permissions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AuthenticationService> _logger;

    public AuthenticationService(
        IWarehouseDbContextFactory contextFactory,
        IPasswordHasher hasher,
        IAuditWriter audit,
        ISettingsService settings,
        ICurrentUserContext currentUser,
        IPermissionService permissions,
        TimeProvider timeProvider,
        ILogger<AuthenticationService> logger)
    {
        _contextFactory = contextFactory;
        _hasher = hasher;
        _audit = audit;
        _settings = settings;
        _currentUser = currentUser;
        _permissions = permissions;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<SignInResult> SignInAsync(string userName, string password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrEmpty(password))
        {
            return Failure(SignInStatus.InvalidCredentials, "Въведете потребителско име и парола.");
        }

        string normalized = Codes.Normalize(userName.Trim());
        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        int maxAttempts = await ReadIntAsync(SettingKeys.LoginMaxFailedAttempts, 5, cancellationToken).ConfigureAwait(false);
        int lockoutMinutes = await ReadIntAsync(SettingKeys.LoginLockoutMinutes, 15, cancellationToken).ConfigureAwait(false);

        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        User? user = await context.Users.FirstOrDefaultAsync(u => u.NormalizedUserName == normalized, cancellationToken).ConfigureAwait(false);
        var actor = new AuditActor(user?.Id, userName.Trim());

        if (user is null)
        {
            // Хешира се и при несъществуващ потребител, за да не се познава по времето за отговор кои имена съществуват.
            _hasher.Hash(password);
            await AuditFailureAsync(context, actor, null, "Непознато потребителско име", cancellationToken).ConfigureAwait(false);
            return Failure(SignInStatus.InvalidCredentials, InvalidCredentialsMessage);
        }

        if (user.IsLockedOut(nowUtc))
        {
            await AuditFailureAsync(context, actor, user.Id, "Заключен акаунт", cancellationToken).ConfigureAwait(false);
            DateTime localEnd = TimeZoneInfo.ConvertTimeFromUtc(user.LockoutEndUtc!.Value, _timeProvider.LocalTimeZone);
            return Failure(SignInStatus.LockedOut,
                $"Акаунтът е временно заключен след няколко неуспешни опита. Опитайте отново след {localEnd.ToString("HH:mm", CultureInfo.GetCultureInfo("bg-BG"))} ч.");
        }

        PasswordVerificationResult verification = _hasher.Verify(password, user.PasswordHash, user.PasswordSalt, user.PasswordIterations);
        if (verification == PasswordVerificationResult.Failed)
        {
            bool locked = user.RegisterFailedLogin(maxAttempts, TimeSpan.FromMinutes(lockoutMinutes), nowUtc);
            await AuditFailureAsync(context, actor, user.Id, locked ? "Грешна парола, акаунтът е заключен" : "Грешна парола", cancellationToken).ConfigureAwait(false);
            return locked
                ? Failure(SignInStatus.LockedOut, $"Акаунтът е заключен за {lockoutMinutes} минути след {maxAttempts} неуспешни опита.")
                : Failure(SignInStatus.InvalidCredentials, InvalidCredentialsMessage);
        }

        if (!user.IsActive)
        {
            await AuditFailureAsync(context, actor, user.Id, "Деактивиран потребител", cancellationToken).ConfigureAwait(false);
            return Failure(SignInStatus.Inactive, "Потребителят е деактивиран. Обърнете се към администратора.");
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.UpgradePasswordHash(_hasher.Hash(password));
        }

        user.RegisterSuccessfulLogin(nowUtc);
        await _audit.AddAsync(context, AuditActions.Login, EntityType, Id(user.Id), cancellationToken: cancellationToken, actor: actor).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        _permissions.Invalidate();
        _logger.LogInformation("Вход на потребител {UserName}", user.UserName);
        return new SignInResult(SignInStatus.Success, user.Id, user.UserName, user.FullName, user.MustChangePassword, "Успешен вход.");
    }

    public async Task ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currentPassword);
        ArgumentNullException.ThrowIfNull(newPassword);
        long userId = _currentUser.UserId ?? throw new AccessDeniedException("Не сте влезли в системата.");

        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        User user = (await context.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken).ConfigureAwait(false))
            .OrNotFound("Потребителят не е намерен.");
        if (_hasher.Verify(currentPassword, user.PasswordHash, user.PasswordSalt, user.PasswordIterations) == PasswordVerificationResult.Failed)
        {
            throw new DomainException("Текущата парола е грешна.");
        }

        if (currentPassword == newPassword)
        {
            throw new DomainException("Новата парола трябва да е различна от текущата.");
        }

        PasswordPolicy.Validate(newPassword, user.UserName);
        user.ChangePassword(_hasher.Hash(newPassword), isTemporary: false, _timeProvider.GetUtcNow().UtcDateTime);
        await _audit.AddAsync(context, AuditActions.PasswordChange, EntityType, Id(user.Id), cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        if (_currentUser.UserId is not long userId)
        {
            return;
        }

        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        await _audit.AddAsync(context, AuditActions.Logout, EntityType, Id(userId), cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        _permissions.Invalidate();
    }

    private async Task AuditFailureAsync(IWarehouseDbContext context, AuditActor actor, long? userId, string reason, CancellationToken cancellationToken)
    {
        await _audit.AddAsync(context, AuditActions.LoginFailed, EntityType, userId is long id ? Id(id) : null, reason: reason,
            cancellationToken: cancellationToken, actor: actor).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        _logger.LogWarning("Неуспешен вход за {UserName}: {Reason}", actor.UserName, reason);
    }

    private async Task<int> ReadIntAsync(string key, int fallback, CancellationToken cancellationToken)
    {
        string? value = await _settings.GetAsync(key, cancellationToken).ConfigureAwait(false);
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed > 0 ? parsed : fallback;
    }

    private static SignInResult Failure(SignInStatus status, string message) => new(status, null, null, null, false, message);

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
}
