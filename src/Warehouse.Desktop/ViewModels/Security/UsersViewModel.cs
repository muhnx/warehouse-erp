using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Security;
using Warehouse.Application.Settings;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using Warehouse.Domain.Settings;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels.Security;

/// <summary>Потребители, роли с права и политика за вход (неуспешни опити и заключване).</summary>
public sealed partial class UsersViewModel : WorkspaceViewModel, ILoadable
{
    private readonly IUserAdministrationService _users;
    private readonly IRoleService _roles;
    private readonly ISettingsService _settings;
    private readonly Func<UserEditorViewModel> _userEditorFactory;
    private readonly Func<RoleEditorViewModel> _roleEditorFactory;
    private readonly Func<ResetPasswordViewModel> _resetPasswordFactory;
    private UserListItemDto? _selectedUser;
    private RoleListItemDto? _selectedRole;
    private string _searchText = string.Empty;
    private bool _includeInactive;
    private string _maxFailedAttempts = string.Empty;
    private string _lockoutMinutes = string.Empty;
    private bool _allowSelfRegistration;
    private readonly Debouncer _liveSearch = new(Debouncer.SearchDelay);

    public UsersViewModel(
        ViewModelServices services,
        IUserAdministrationService users,
        IRoleService roles,
        ISettingsService settings,
        Func<UserEditorViewModel> userEditorFactory,
        Func<RoleEditorViewModel> roleEditorFactory,
        Func<ResetPasswordViewModel> resetPasswordFactory)
        : base(services)
    {
        _users = users;
        _roles = roles;
        _settings = settings;
        _userEditorFactory = userEditorFactory;
        _roleEditorFactory = roleEditorFactory;
        _resetPasswordFactory = resetPasswordFactory;
    }

    public override string Title => "Потребители и роли";

    public ObservableCollection<UserListItemDto> Users { get; } = new();

    public ObservableCollection<RoleListItemDto> Roles { get; } = new();

    public bool CanManageUsers => Can(Code(Resources.Users, Operations.Manage));

    public bool CanManageRoles => Can(Code(Resources.Roles, Operations.Manage));

    public bool CanManageSettings => Can(Code(Resources.Settings, Operations.Manage));

    /// <summary>Текст за търсене; списъкът се обновява 300 ms след последния натиснат клавиш.</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value) && CanManageUsers)
            {
                PendingSearch = _liveSearch.RunAsync(LiveSearchAsync);
            }
        }
    }

    /// <summary>Последното планирано търсене в реално време.</summary>
    public Task PendingSearch { get; private set; } = Task.CompletedTask;

    public bool IncludeInactive
    {
        get => _includeInactive;
        set
        {
            if (SetProperty(ref _includeInactive, value))
            {
                RefreshUsersCommand.Execute(null);
            }
        }
    }

    public UserListItemDto? SelectedUser
    {
        get => _selectedUser;
        set
        {
            if (SetProperty(ref _selectedUser, value))
            {
                EditUserCommand.NotifyCanExecuteChanged();
                ResetPasswordCommand.NotifyCanExecuteChanged();
                UnlockCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public RoleListItemDto? SelectedRole
    {
        get => _selectedRole;
        set
        {
            if (SetProperty(ref _selectedRole, value))
            {
                EditRoleCommand.NotifyCanExecuteChanged();
                DeleteRoleCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Брой поредни неуспешни опити за вход до заключване (1–20).</summary>
    public string MaxFailedAttempts
    {
        get => _maxFailedAttempts;
        set => SetProperty(ref _maxFailedAttempts, value);
    }

    /// <summary>Разрешава регистрацията на нови потребители (с роля „Наблюдател“) от екрана за вход.</summary>
    public bool AllowSelfRegistration
    {
        get => _allowSelfRegistration;
        set => SetProperty(ref _allowSelfRegistration, value);
    }

    /// <summary>Продължителност на заключването в минути (1–1440).</summary>
    public string LockoutMinutes
    {
        get => _lockoutMinutes;
        set => SetProperty(ref _lockoutMinutes, value);
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        OnPropertyChanged(nameof(CanManageUsers));
        OnPropertyChanged(nameof(CanManageRoles));
        OnPropertyChanged(nameof(CanManageSettings));
        NewUserCommand.NotifyCanExecuteChanged();
        NewRoleCommand.NotifyCanExecuteChanged();
        SavePolicyCommand.NotifyCanExecuteChanged();

        if (CanManageUsers)
        {
            await LoadUsersAsync(cancellationToken).ConfigureAwait(true);
        }

        if (CanManageRoles)
        {
            await LoadRolesAsync(cancellationToken).ConfigureAwait(true);
        }

        MaxFailedAttempts = await _settings.GetAsync(SettingKeys.LoginMaxFailedAttempts, cancellationToken).ConfigureAwait(true) ?? string.Empty;
        LockoutMinutes = await _settings.GetAsync(SettingKeys.LoginLockoutMinutes, cancellationToken).ConfigureAwait(true) ?? string.Empty;
        AllowSelfRegistration = bool.TryParse(await _settings.GetAsync(SettingKeys.SelfRegistrationEnabled, cancellationToken).ConfigureAwait(true), out bool allowed)
                                && allowed;
    }

    private async Task LiveSearchAsync(CancellationToken cancellationToken)
    {
        try
        {
            await LoadUsersAsync(cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Services.Errors.Handle(ex, "Потребители");
        }
    }

    [RelayCommand]
    private async Task RefreshUsersAsync()
    {
        _liveSearch.Cancel();
        if (CanManageUsers)
        {
            await RunAsync(LoadUsersAsync, "Потребители").ConfigureAwait(true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanManageUsers))]
    private async Task NewUserAsync() => await OpenUserEditorAsync(null).ConfigureAwait(true);

    private bool HasUser() => SelectedUser is not null && CanManageUsers;

    [RelayCommand(CanExecute = nameof(HasUser))]
    private async Task EditUserAsync()
    {
        if (SelectedUser is not null)
        {
            await OpenUserEditorAsync(SelectedUser.Id).ConfigureAwait(true);
        }
    }

    [RelayCommand(CanExecute = nameof(HasUser))]
    private async Task ResetPasswordAsync()
    {
        if (SelectedUser is not { } user)
        {
            return;
        }

        ResetPasswordViewModel dialog = _resetPasswordFactory();
        dialog.UserId = user.Id;
        dialog.UserName = user.UserName;
        if (Services.Windows.ShowDialog(dialog))
        {
            await RunAsync(LoadUsersAsync, "Потребители").ConfigureAwait(true);
        }
    }

    private bool CanUnlock() => SelectedUser is { IsLockedOut: true } && CanManageUsers;

    [RelayCommand(CanExecute = nameof(CanUnlock))]
    private async Task UnlockAsync()
    {
        if (SelectedUser is not { } user)
        {
            return;
        }

        if (Services.Dialogs.Confirm($"Да отключа ли потребителя „{user.UserName}“? Броячът на неуспешните опити ще бъде нулиран.")
            && await RunAsync(ct => _users.UnlockAsync(user.Id, ct), "Отключване на потребител").ConfigureAwait(true))
        {
            await RunAsync(LoadUsersAsync, "Потребители").ConfigureAwait(true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanManageRoles))]
    private async Task NewRoleAsync() => await OpenRoleEditorAsync(null).ConfigureAwait(true);

    private bool HasRole() => SelectedRole is not null && CanManageRoles;

    [RelayCommand(CanExecute = nameof(HasRole))]
    private async Task EditRoleAsync()
    {
        if (SelectedRole is not null)
        {
            await OpenRoleEditorAsync(SelectedRole.Id).ConfigureAwait(true);
        }
    }

    private bool CanDeleteRole() => SelectedRole is { IsSystem: false, UserCount: 0 } && CanManageRoles;

    [RelayCommand(CanExecute = nameof(CanDeleteRole))]
    private async Task DeleteRoleAsync()
    {
        if (SelectedRole is not { } role)
        {
            return;
        }

        if (Services.Dialogs.Confirm($"Да изтрия ли ролята „{role.Name}“?")
            && await RunAsync(ct => _roles.DeleteAsync(role.Id, role.Version, ct), "Изтриване на роля").ConfigureAwait(true))
        {
            await RunAsync(LoadRolesAsync, "Роли").ConfigureAwait(true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanManageSettings))]
    private async Task SavePolicyAsync()
    {
        if (!int.TryParse(MaxFailedAttempts, NumberStyles.Integer, CultureInfo.CurrentCulture, out int attempts)
            || !int.TryParse(LockoutMinutes, NumberStyles.Integer, CultureInfo.CurrentCulture, out int minutes))
        {
            Services.Dialogs.ShowWarning("Въведете цели числа за броя опити и минутите на заключване.");
            return;
        }

        if (await RunAsync(
                async ct =>
                {
                    await _settings.SetAsync(SettingKeys.LoginMaxFailedAttempts, attempts.ToString(CultureInfo.InvariantCulture), ct).ConfigureAwait(true);
                    await _settings.SetAsync(SettingKeys.LoginLockoutMinutes, minutes.ToString(CultureInfo.InvariantCulture), ct).ConfigureAwait(true);
                    await _settings.SetAsync(SettingKeys.SelfRegistrationEnabled, AllowSelfRegistration ? "true" : "false", ct).ConfigureAwait(true);
                },
                "Политика за вход").ConfigureAwait(true))
        {
            Services.Dialogs.ShowInformation("Политиката за вход е записана.");
        }
    }

    private async Task OpenUserEditorAsync(long? userId)
    {
        UserEditorViewModel editor = _userEditorFactory();
        editor.UserId = userId;
        if (Services.Windows.ShowDialog(editor))
        {
            await RunAsync(LoadUsersAsync, "Потребители").ConfigureAwait(true);
            if (CanManageRoles)
            {
                await RunAsync(LoadRolesAsync, "Роли").ConfigureAwait(true);
            }
        }
    }

    private async Task OpenRoleEditorAsync(long? roleId)
    {
        RoleEditorViewModel editor = _roleEditorFactory();
        editor.RoleId = roleId;
        if (Services.Windows.ShowDialog(editor))
        {
            await RunAsync(LoadRolesAsync, "Роли").ConfigureAwait(true);
        }
    }

    private async Task LoadUsersAsync(CancellationToken cancellationToken)
    {
        long? selected = SelectedUser?.Id;
        var users = await _users.GetUsersAsync(string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim(), IncludeInactive, cancellationToken)
            .ConfigureAwait(true);
        Users.Clear();
        foreach (UserListItemDto user in users)
        {
            Users.Add(user);
        }

        SelectedUser = selected is long id ? FindUser(id) : null;
    }

    private async Task LoadRolesAsync(CancellationToken cancellationToken)
    {
        long? selected = SelectedRole?.Id;
        var roles = await _roles.GetRolesAsync(cancellationToken).ConfigureAwait(true);
        Roles.Clear();
        foreach (RoleListItemDto role in roles)
        {
            Roles.Add(role);
        }

        SelectedRole = null;
        foreach (RoleListItemDto role in Roles)
        {
            if (role.Id == selected)
            {
                SelectedRole = role;
            }
        }
    }

    private UserListItemDto? FindUser(long id)
    {
        foreach (UserListItemDto user in Users)
        {
            if (user.Id == id)
            {
                return user;
            }
        }

        return null;
    }
}
