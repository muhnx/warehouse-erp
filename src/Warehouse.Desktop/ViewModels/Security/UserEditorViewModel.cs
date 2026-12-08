using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Security;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using Warehouse.Domain.Security;

namespace Warehouse.Desktop.ViewModels.Security;

/// <summary>Нов потребител или редакция: данни, роли, достъп до складове и временна парола при създаване.</summary>
public sealed partial class UserEditorViewModel : DialogViewModelBase, ILoadable
{
    private readonly IUserAdministrationService _users;
    private long? _userId;
    private long _version;
    private string _userName = string.Empty;
    private string _fullName = string.Empty;
    private string? _email;
    private bool _isActive = true;
    private bool _allowNegativeStock;
    private string _temporaryPassword = string.Empty;
    private string _statusText = string.Empty;

    public UserEditorViewModel(ViewModelServices services, IUserAdministrationService users)
        : base(services)
    {
        _users = users;
    }

    public override string Title => UserId is null ? "Нов потребител" : $"Потребител {UserName}";

    public override double PreferredWidth => 860;

    public override double PreferredHeight => 660;

    public long? UserId
    {
        get => _userId;
        set
        {
            if (SetProperty(ref _userId, value))
            {
                OnPropertyChanged(nameof(Title));
                OnPropertyChanged(nameof(IsNew));
            }
        }
    }

    public bool IsNew => UserId is null;

    public string PolicyText { get; } = PasswordPolicy.Description + " Потребителят ще трябва да я смени при първия вход.";

    public ObservableCollection<CheckItem> RoleItems { get; } = new();

    public ObservableCollection<CheckItem> WarehouseItems { get; } = new();

    public string UserName
    {
        get => _userName;
        set => SetAndValidate(ref _userName, value);
    }

    public string FullName
    {
        get => _fullName;
        set => SetAndValidate(ref _fullName, value);
    }

    public string? Email
    {
        get => _email;
        set => SetAndValidate(ref _email, value);
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    public bool AllowNegativeStock
    {
        get => _allowNegativeStock;
        set => SetProperty(ref _allowNegativeStock, value);
    }

    /// <summary>Временната парола се показва като текст, за да бъде предадена на потребителя.</summary>
    public string TemporaryPassword
    {
        get => _temporaryPassword;
        set => SetAndValidate(ref _temporaryPassword, value);
    }

    /// <summary>Състояние на съществуващ потребител: заключване, последен вход, смяна на паролата.</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>Роля с достъп до всички складове прави избора на складове излишен.</summary>
    public bool AllWarehousesByRole => RoleItems.Any(r => r.IsChecked && r.Group == "all");

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        var roles = await _users.GetRoleChoicesAsync(cancellationToken).ConfigureAwait(true);
        var warehouses = await _users.GetWarehouseChoicesAsync(cancellationToken).ConfigureAwait(true);
        UserDetailsDto? details = UserId is long id ? await _users.GetAsync(id, cancellationToken).ConfigureAwait(true) : null;

        foreach (RoleChoiceDto role in roles)
        {
            var item = new CheckItem(role.Id, role.Name, role.Description, role.GrantsAllWarehouses ? "all" : null,
                details?.RoleIds.Contains(role.Id) == true);
            item.PropertyChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(AllWarehousesByRole));
                Validate();
            };
            RoleItems.Add(item);
        }

        foreach (WarehouseChoiceDto warehouse in warehouses)
        {
            string name = $"{warehouse.Code} – {warehouse.Name}" + (warehouse.IsActive ? string.Empty : " (неактивен)");
            WarehouseItems.Add(new CheckItem(warehouse.Id, name, isChecked: details?.WarehouseIds.Contains(warehouse.Id) == true));
        }

        if (details is not null)
        {
            _version = details.Version;
            UserName = details.UserName;
            FullName = details.FullName;
            Email = details.Email;
            IsActive = details.IsActive;
            AllowNegativeStock = details.AllowNegativeStock;
            StatusText = Describe(details);
            OnPropertyChanged(nameof(Title));
        }
        else
        {
            TemporaryPassword = PasswordPolicy.GenerateTemporary();
        }

        OnPropertyChanged(nameof(AllWarehousesByRole));
        Validate();
    }

    [RelayCommand]
    private void GeneratePassword() => TemporaryPassword = PasswordPolicy.GenerateTemporary();

    [RelayCommand]
    private async Task SaveAsync()
    {
        Validate();
        if (HasErrors)
        {
            Services.Dialogs.ShowWarning(FirstError ?? "Проверете въведените данни.");
            return;
        }

        var model = new UserEditModel
        {
            UserName = UserName.Trim(),
            FullName = FullName.Trim(),
            Email = string.IsNullOrWhiteSpace(Email) ? null : Email.Trim(),
            IsActive = IsActive,
            AllowNegativeStock = AllowNegativeStock,
            RoleIds = RoleItems.Where(r => r.IsChecked).Select(r => r.Id).ToList(),
            WarehouseIds = WarehouseItems.Where(w => w.IsChecked).Select(w => w.Id).ToList(),
        };

        if (UserId is long id)
        {
            if (await RunAsync(ct => _users.UpdateAsync(id, _version, model, ct), "Запис на потребител").ConfigureAwait(true))
            {
                Close(true);
            }

            return;
        }

        string password = TemporaryPassword;
        if (await RunAsync(ct => _users.CreateAsync(model, password, ct), "Създаване на потребител").ConfigureAwait(true))
        {
            Services.Dialogs.ShowInformation(
                $"Потребителят „{model.UserName}“ е създаден.\n\nВременна парола: {password}\n\nПредайте я на потребителя по сигурен начин. При първия вход системата ще поиска нова парола.");
            Close(true);
        }
    }

    private static string Describe(UserDetailsDto details)
    {
        string lastLogin = details.LastLoginUtc is DateTime login
            ? login.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
            : "няма";
        string changed = details.PasswordChangedAtUtc is DateTime pwd
            ? pwd.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
            : "не е сменяна";
        string text = $"Последен вход: {lastLogin} · Парола сменена: {changed}";
        if (details.IsLockedOut)
        {
            text += " · ЗАКЛЮЧЕН";
        }

        if (details.MustChangePassword)
        {
            text += " · трябва да смени паролата";
        }

        return text;
    }

    private void Validate()
    {
        Require(string.IsNullOrWhiteSpace(UserName), nameof(UserName), "Въведете потребителско име.");
        if (!string.IsNullOrWhiteSpace(UserName))
        {
            Require(UserName.Trim().Any(char.IsWhiteSpace), nameof(UserName), "Потребителското име не съдържа интервали.");
        }

        Require(string.IsNullOrWhiteSpace(FullName), nameof(FullName), "Въведете име и фамилия.");
        Require(!string.IsNullOrWhiteSpace(Email) && !Email.Contains('@', StringComparison.Ordinal), nameof(Email), "Невалиден адрес на електронна поща.");
        Require(RoleItems.Count > 0 && !RoleItems.Any(r => r.IsChecked), nameof(RoleItems), "Изберете поне една роля.");
        if (IsNew)
        {
            Require(!IsPasswordValid(TemporaryPassword, UserName), nameof(TemporaryPassword), PasswordPolicy.Description);
        }
        else
        {
            SetError(nameof(TemporaryPassword), null);
        }
    }

    private static bool IsPasswordValid(string password, string userName)
    {
        try
        {
            PasswordPolicy.Validate(password, userName.Trim());
            return true;
        }
        catch (Warehouse.Domain.Common.DomainException)
        {
            return false;
        }
    }

    private void SetAndValidate<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
    {
        if (SetProperty(ref field, value, propertyName))
        {
            Validate();
            if (propertyName == nameof(UserName))
            {
                OnPropertyChanged(nameof(Title));
            }
        }
    }
}
