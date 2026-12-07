using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Services;

namespace Warehouse.Desktop.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly INavigationService _navigation;
    private readonly IThemeService _themeService;
    private readonly IErrorHandler _errorHandler;
    private MenuItemViewModel? _selectedMenuItem;

    public MainViewModel(INavigationService navigation, IThemeService themeService, IErrorHandler errorHandler)
    {
        _navigation = navigation;
        _themeService = themeService;
        _errorHandler = errorHandler;
        _navigation.PropertyChanged += OnNavigationChanged;

        MenuItems = new ObservableCollection<MenuItemViewModel>
        {
            new(1, "Начало", typeof(HomeViewModel)),
            new(2, "Артикули", null, PlannedFor(4)),
            new(3, "Контрагенти", null, PlannedFor(4)),
            new(4, "Складове", null, PlannedFor(4)),
            new(5, "Доставки", null, PlannedFor(4)),
            new(6, "Изписвания", null, PlannedFor(4)),
            new(7, "Трансфери", null, PlannedFor(4)),
            new(8, "Инвентаризации", null, PlannedFor(4)),
            new(9, "Справки", null, PlannedFor(6)),
            new(10, "Потребители", null, PlannedFor(7)),
            new(11, "Журнал", null, PlannedFor(7)),
            new(12, "Настройки", typeof(SettingsViewModel)),
            new(13, "Архивиране", null, PlannedFor(7)),
            new(14, "Помощ", typeof(HelpViewModel)),
        };
    }

    public string WindowTitle { get; } = $"Складова информационна система {AppInfo.Version}";

    public ObservableCollection<MenuItemViewModel> MenuItems { get; }

    public ViewModelBase? CurrentViewModel => _navigation.CurrentViewModel;

    public string ThemeToggleText => _themeService.CurrentTheme == AppTheme.Light ? "Тъмна тема" : "Светла тема";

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

    /// <summary>Отваря началния екран след показване на прозореца.</summary>
    public Task InitializeAsync()
    {
        _selectedMenuItem = MenuItems[0];
        OnPropertyChanged(nameof(SelectedMenuItem));
        return _navigation.NavigateToAsync<HomeViewModel>();
    }

    [RelayCommand]
    private Task NavigateAsync(MenuItemViewModel? item)
    {
        if (item?.ViewModelType is null)
        {
            return Task.CompletedTask;
        }

        if (item.ViewModelType == typeof(HomeViewModel))
        {
            return _navigation.NavigateToAsync<HomeViewModel>();
        }

        if (item.ViewModelType == typeof(SettingsViewModel))
        {
            return _navigation.NavigateToAsync<SettingsViewModel>();
        }

        if (item.ViewModelType == typeof(HelpViewModel))
        {
            return _navigation.NavigateToAsync<HelpViewModel>();
        }

        throw new InvalidOperationException($"Няма регистрирана навигация за {item.ViewModelType.Name}.");
    }

    /// <summary>Избор на меню по пореден номер (Ctrl+1 … Ctrl+0).</summary>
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

    private static string PlannedFor(int stage) => $"Модулът се добавя в етап {stage}.";

    private void OnNavigationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(INavigationService.CurrentViewModel))
        {
            OnPropertyChanged(nameof(CurrentViewModel));
        }
    }
}
