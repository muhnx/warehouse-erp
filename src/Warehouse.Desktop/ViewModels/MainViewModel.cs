using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Authentication;
using Warehouse.Application.Security;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Services;
using Warehouse.Desktop.ViewModels.Audit;
using Warehouse.Desktop.ViewModels.Backups;
using Warehouse.Desktop.ViewModels.Catalog;
using Warehouse.Desktop.ViewModels.Documents;
using Warehouse.Desktop.ViewModels.Inventory;
using Warehouse.Desktop.ViewModels.Reports;
using Warehouse.Desktop.ViewModels.Partners;
using Warehouse.Desktop.ViewModels.Sales;
using Warehouse.Desktop.ViewModels.Security;
using Warehouse.Desktop.ViewModels.Warehousing;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels;

/// <summary>Основен прозорец: меню според правата, навигация, влязъл потребител, тема, смяна на парола и изход от профила.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly INavigationService _navigation;
    private readonly IThemeService _themeService;
    private readonly IErrorHandler _errorHandler;
    private readonly IPermissionService _permissions;
    private readonly IWindowService _windows;
    private readonly CurrentUserContext _session;
    private readonly IDialogService _dialogs;
    private readonly IAuthenticationService _authentication;
    private readonly Func<ChangePasswordViewModel> _changePasswordFactory;
    private readonly Func<LoginViewModel> _loginFactory;
    private MenuItemViewModel? _selectedMenuItem;

    public MainViewModel(
        INavigationService navigation,
        IThemeService themeService,
        IErrorHandler errorHandler,
        IPermissionService permissions,
        IWindowService windows,
        CurrentUserContext session,
        IDialogService dialogs,
        IAuthenticationService authentication,
        Func<ChangePasswordViewModel> changePasswordFactory,
        Func<LoginViewModel> loginFactory)
    {
        _navigation = navigation;
        _themeService = themeService;
        _errorHandler = errorHandler;
        _permissions = permissions;
        _windows = windows;
        _session = session;
        _dialogs = dialogs;
        _authentication = authentication;
        _changePasswordFactory = changePasswordFactory;
        _loginFactory = loginFactory;
        _navigation.PropertyChanged += OnNavigationChanged;

        MenuItems = new ObservableCollection<MenuItemViewModel>
        {
            new(1, "Начало", typeof(HomeViewModel)),
            new(0, "Продажба", typeof(SaleViewModel), null, Code(Resources.Issues, Operations.Edit)),
            new(2, "Артикули", typeof(ProductListViewModel), null, Code(Resources.Products, Operations.View)),
            new(3, "Контрагенти", typeof(PartnerListViewModel), null, Code(Resources.Partners, Operations.View)),
            new(4, "Складове", typeof(WarehouseListViewModel), null, Code(Resources.Warehouses, Operations.View)),
            new(5, "Доставки", typeof(DeliveriesViewModel), null, Code(Resources.Receipts, Operations.View)),
            new(6, "Изписвания", typeof(IssuesViewModel), null,
                Code(Resources.Issues, Operations.View), Code(Resources.Reservations, Operations.View), Code(Resources.Corrections, Operations.View)),
            new(7, "Трансфери", typeof(TransfersViewModel), null, Code(Resources.Transfers, Operations.View)),
            new(8, "Инвентаризации", typeof(InventoryListViewModel), null, Code(Resources.Inventory, Operations.View)),
            new(9, "Справки", typeof(ReportsViewModel), null, Code(Resources.Reports, Operations.View)),
            new(10, "Потребители", typeof(UsersViewModel), null, Code(Resources.Users, Operations.Manage), Code(Resources.Roles, Operations.Manage)),
            new(11, "Журнал", typeof(AuditLogViewModel), null, Code(Resources.AuditLog, Operations.View)),
            new(12, "Настройки", typeof(SettingsViewModel)),
            new(13, "Архивиране", typeof(BackupViewModel), null, Code(Resources.Backups, Operations.Manage)),
            new(14, "Помощ", typeof(HelpViewModel)),
        };
    }

    public string WindowTitle { get; } = $"Складова информационна система {AppInfo.Version}";

    public ObservableCollection<MenuItemViewModel> MenuItems { get; }

    public ViewModelBase? CurrentViewModel => _navigation.CurrentViewModel;

    public string ThemeToggleText => _themeService.CurrentTheme == AppTheme.Light ? "Тъмна тема" : "Светла тема";

    /// <summary>Влезлият потребител, показван в долната част на менюто.</summary>
    public string SignedInUser => _session.UserName is null ? string.Empty : $"{_session.FullName} ({_session.UserName})";

    public MenuItemViewModel? SelectedMenuItem
    {
        get => _selectedMenuItem;
        set
        {
            if (value is { IsAvailable: false })
            {
                return;
            }

            if (SetProperty(ref _selectedMenuItem, value) && value is not null)
            {
                NavigateCommand.Execute(value);
            }
        }
    }

    /// <summary>Прилага правата към менюто и отваря началния екран след вход.</summary>
    public async Task InitializeAsync()
    {
        try
        {
            UserAccess access = await _permissions.GetAccessAsync(CancellationToken.None).ConfigureAwait(true);
            foreach (MenuItemViewModel item in MenuItems)
            {
                item.ApplyAccess(access);
            }
        }
        catch (Exception ex)
        {
            _errorHandler.Handle(ex, "Зареждане на правата");
        }

        OnPropertyChanged(nameof(SignedInUser));
        _selectedMenuItem = MenuItems[0];
        OnPropertyChanged(nameof(SelectedMenuItem));
        await _navigation.NavigateToAsync<HomeViewModel>().ConfigureAwait(true);
    }

    [RelayCommand]
    private Task NavigateAsync(MenuItemViewModel? item) =>
        item is { IsAvailable: true, ViewModelType: { } type } ? _navigation.NavigateToAsync(type) : Task.CompletedTask;

    /// <summary>Избор на меню по пореден номер (Ctrl+1 … Ctrl+9; Ctrl+0 е „Продажба“).</summary>
    [RelayCommand]
    private void SelectMenuByNumber(string? number)
    {
        if (!int.TryParse(number, out int order))
        {
            return;
        }

        MenuItemViewModel? item = MenuItems.FirstOrDefault(m => m.Order == order);
        if (item is { IsAvailable: true })
        {
            SelectedMenuItem = item;
        }
    }

    [RelayCommand]
    private void OpenHelp() => SelectMenuByNumber("14");

    [RelayCommand]
    private void ChangePassword()
    {
        // Диалогът сам показва потвърждение при успешна смяна.
        _windows.ShowDialog(_changePasswordFactory());
    }

    /// <summary>
    /// Изход от профила: записва изхода в журнала, затваря сесията и показва отново екрана за вход.
    /// След нов вход менюто се изгражда според правата на новия потребител; при отказ приложението се затваря.
    /// </summary>
    [RelayCommand]
    private async Task SignOutAsync()
    {
        if (!_dialogs.Confirm("Да изляза ли от профила?\n\nНезаписаните промени в отворените прозорци ще бъдат загубени.", "Изход от профила"))
        {
            return;
        }

        try
        {
            await _authentication.SignOutAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // Изходът продължава и при неуспешен запис в журнала: потребителят не трябва да остане влязъл.
            _errorHandler.Handle(ex, "Изход от профила");
        }

        _session.SignOut();
        _permissions.Invalidate();
        OnPropertyChanged(nameof(SignedInUser));
        _windows.HideMainWindow();

        if (!_windows.ShowDialog(_loginFactory()))
        {
            _windows.ShutdownApplication();
            return;
        }

        _windows.ShowMainWindow();
        await InitializeAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ToggleThemeAsync()
    {
        AppTheme next = _themeService.CurrentTheme == AppTheme.Light ? AppTheme.Dark : AppTheme.Light;
        try
        {
            await _themeService.ApplyAndSaveAsync(next).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _errorHandler.Handle(ex, "Смяна на темата");
        }

        OnPropertyChanged(nameof(ThemeToggleText));
    }

    private void OnNavigationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(INavigationService.CurrentViewModel))
        {
            OnPropertyChanged(nameof(CurrentViewModel));
        }
    }
}
