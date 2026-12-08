using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Security;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;

namespace Warehouse.Desktop.ViewModels.Security;

/// <summary>Роля: наименование, достъп до всички складове и права по ресурс и операция.</summary>
public sealed partial class RoleEditorViewModel : DialogViewModelBase, ILoadable
{
    private readonly IRoleService _roles;
    private long? _roleId;
    private long _version;
    private string _name = string.Empty;
    private string? _description;
    private bool _grantsAllWarehouses;
    private bool _isLocked;
    private bool _isSystem;

    public RoleEditorViewModel(ViewModelServices services, IRoleService roles)
        : base(services)
    {
        _roles = roles;
    }

    public override string Title => RoleId is null ? "Нова роля" : $"Роля {Name}";

    public override double PreferredWidth => 820;

    public override double PreferredHeight => 700;

    public long? RoleId
    {
        get => _roleId;
        set
        {
            if (SetProperty(ref _roleId, value))
            {
                OnPropertyChanged(nameof(Title));
            }
        }
    }

    /// <summary>Правата; в изгледа се групират по ресурс (<see cref="CheckItem.Group"/>).</summary>
    public ObservableCollection<CheckItem> Permissions { get; } = new();

    public string Name
    {
        get => _name;
        set
        {
            if (SetProperty(ref _name, value))
            {
                Validate();
                OnPropertyChanged(nameof(Title));
            }
        }
    }

    public string? Description
    {
        get => _description;
        set => SetProperty(ref _description, value);
    }

    public bool GrantsAllWarehouses
    {
        get => _grantsAllWarehouses;
        set => SetProperty(ref _grantsAllWarehouses, value);
    }

    /// <summary>Системната роля „Администратор“ не може да губи права.</summary>
    public bool IsLocked
    {
        get => _isLocked;
        private set
        {
            if (SetProperty(ref _isLocked, value))
            {
                OnPropertyChanged(nameof(IsEditable));
            }
        }
    }

    public bool IsEditable => !IsLocked;

    /// <summary>Системните роли не се преименуват.</summary>
    public bool IsSystem
    {
        get => _isSystem;
        private set
        {
            if (SetProperty(ref _isSystem, value))
            {
                OnPropertyChanged(nameof(CanRename));
            }
        }
    }

    public bool CanRename => !IsSystem;

    public int SelectedCount => Permissions.Count(p => p.IsChecked);

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        var permissions = await _roles.GetPermissionsAsync(cancellationToken).ConfigureAwait(true);
        RoleDetailsDto? details = RoleId is long id ? await _roles.GetAsync(id, cancellationToken).ConfigureAwait(true) : null;
        foreach (PermissionDto permission in permissions)
        {
            var item = new CheckItem(permission.Id, permission.Description, permission.Code, permission.ResourceName,
                details?.PermissionIds.Contains(permission.Id) == true);
            item.PropertyChanged += (_, _) => OnPropertyChanged(nameof(SelectedCount));
            Permissions.Add(item);
        }

        if (details is not null)
        {
            _version = details.Version;
            Name = details.Name;
            Description = details.Description;
            GrantsAllWarehouses = details.GrantsAllWarehouses;
            IsLocked = details.IsLocked;
            IsSystem = details.IsSystem;
        }

        OnPropertyChanged(nameof(SelectedCount));
        Validate();
    }

    [RelayCommand]
    private void SelectGroup(string? group) => SetGroup(group, true);

    [RelayCommand]
    private void ClearGroup(string? group) => SetGroup(group, false);

    [RelayCommand]
    private async Task SaveAsync()
    {
        Validate();
        if (HasErrors)
        {
            Services.Dialogs.ShowWarning(FirstError ?? "Проверете въведените данни.");
            return;
        }

        var model = new RoleEditModel(
            Name.Trim(),
            string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
            GrantsAllWarehouses,
            Permissions.Where(p => p.IsChecked).Select(p => p.Id).ToList());

        bool saved = RoleId is long id
            ? await RunAsync(ct => _roles.UpdateAsync(id, _version, model, ct), "Запис на роля").ConfigureAwait(true)
            : await RunAsync(ct => _roles.CreateAsync(model, ct), "Създаване на роля").ConfigureAwait(true);
        if (saved)
        {
            Close(true);
        }
    }

    private void SetGroup(string? group, bool value)
    {
        if (IsLocked)
        {
            return;
        }

        foreach (CheckItem item in Permissions.Where(p => p.Group == group))
        {
            item.IsChecked = value;
        }
    }

    private void Validate() => Require(string.IsNullOrWhiteSpace(Name), nameof(Name), "Въведете наименование на ролята.");
}
