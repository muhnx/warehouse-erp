using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Audit;
using Warehouse.Application.Common;
using Warehouse.Application.Settings;
using Warehouse.Domain.Common;
using Warehouse.Domain.Security;
using Warehouse.Domain.Settings;

namespace Warehouse.Application.Authentication;

internal sealed class RegistrationService : IRegistrationService
{
    private const string EntityType = "Потребител";

    private readonly IWarehouseDbContextFactory _contextFactory;
    private readonly IPasswordHasher _hasher;
    private readonly IAuditWriter _audit;
    private readonly ISettingsService _settings;
    private readonly ILogger<RegistrationService> _logger;

    public RegistrationService(
        IWarehouseDbContextFactory contextFactory,
        IPasswordHasher hasher,
        IAuditWriter audit,
        ISettingsService settings,
        ILogger<RegistrationService> logger)
    {
        _contextFactory = contextFactory;
        _hasher = hasher;
        _audit = audit;
        _settings = settings;
        _logger = logger;
    }

    public async Task<bool> IsEnabledAsync(CancellationToken cancellationToken = default)
    {
        string? value = await _settings.GetAsync(SettingKeys.SelfRegistrationEnabled, cancellationToken).ConfigureAwait(false);
        return bool.TryParse(value, out bool enabled) && enabled;
    }

    public async Task<long> RegisterAsync(RegistrationModel model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!await IsEnabledAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException("Регистрацията на нови потребители е изключена. Обърнете се към администратора.");
        }

        string userName = Guard.Required(model.UserName, "Потребителско име", User.MaxUserNameLength);
        string fullName = Guard.Required(model.FullName, "Име и фамилия", User.MaxFullNameLength);
        string? email = EmailAddress.Validate(model.Email);
        PasswordPolicy.Validate(model.Password, userName);

        await using IWarehouseDbContext context = await _contextFactory.CreateAsync(cancellationToken).ConfigureAwait(false);
        string normalized = Codes.Normalize(userName);
        if (await context.Users.AnyAsync(u => u.NormalizedUserName == normalized, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainException($"Потребителското име „{userName}“ е заето. Изберете друго.");
        }

        long viewerRoleId = await context.Roles
            .Where(r => r.IsSystem && r.Name == SystemRoles.Viewer)
            .Select(r => r.Id)
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);

        // Паролата е избрана от самия потребител, затова не се изисква смяна при първия вход.
        var user = new User(userName, fullName, _hasher.Hash(model.Password), mustChangePassword: false);
        user.UpdateDetails(fullName, email);
        user.AssignRole(viewerRoleId);
        context.Users.Add(user);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);

        var actor = new AuditActor(user.Id, user.UserName);
        await _audit.AddAsync(context, AuditActions.Register, EntityType, user.Id.ToString(CultureInfo.InvariantCulture),
            newValues: new { user.UserName, user.FullName, user.Email, Roles = new[] { SystemRoles.Viewer } },
            actor: actor, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveWithConcurrencyAsync(cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Регистриран нов потребител {UserName}", user.UserName);
        return user.Id;
    }
}
