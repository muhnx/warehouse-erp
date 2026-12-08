using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Settings;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Services;
using Warehouse.Domain.Settings;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels;

public sealed record ThemeOption(AppTheme Theme, string DisplayName);

/// <summary>Лични настройки (тема) и общи складови настройки, достъпни с право „Управление на настройките“.</summary>
public sealed partial class SettingsViewModel : WorkspaceViewModel, ILoadable
{
    private readonly IThemeService _themeService;
    private readonly ISettingsService _settings;
    private ThemeOption _selectedTheme;
    private string _reservationValidityDays = string.Empty;
    private string _loadedReservationValidityDays = string.Empty;

    public SettingsViewModel(ViewModelServices services, IThemeService themeService, ISettingsService settings)
        : base(services)
    {
        _themeService = themeService;
        _settings = settings;

        ThemeOptions = new List<ThemeOption>
        {
            new(AppTheme.Light, "Светла"),
            new(AppTheme.Dark, "Тъмна"),
        };
        _selectedTheme = _themeService.CurrentTheme == AppTheme.Dark ? ThemeOptions[1] : ThemeOptions[0];
    }

    public override string Title => "Настройки";

    public IReadOnlyList<ThemeOption> ThemeOptions { get; }

    public ThemeOption SelectedTheme
    {
        get => _selectedTheme;
        set => SetProperty(ref _selectedTheme, value);
    }

    public bool CanManageSettings => Can(Code(Resources.Settings, Operations.Manage));

    /// <summary>Валидност на новите резервации в дни (0 – без срок). Изтеклите резервации се освобождават автоматично.</summary>
    public string ReservationValidityDays
    {
        get => _reservationValidityDays;
        set => SetProperty(ref _reservationValidityDays, value);
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        OnPropertyChanged(nameof(CanManageSettings));
        _loadedReservationValidityDays = await _settings.GetAsync(SettingKeys.ReservationValidityDays, cancellationToken).ConfigureAwait(true) ?? "0";
        ReservationValidityDays = _loadedReservationValidityDays;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        int days = 0;
        bool changeReservations = CanManageSettings && ReservationValidityDays.Trim() != _loadedReservationValidityDays;
        if (changeReservations && !int.TryParse(ReservationValidityDays, NumberStyles.Integer, CultureInfo.CurrentCulture, out days))
        {
            Services.Dialogs.ShowWarning("Въведете цяло число дни за валидността на резервациите (0 – без срок).");
            return;
        }

        if (await RunAsync(
                async ct =>
                {
                    await _themeService.ApplyAndSaveAsync(SelectedTheme.Theme, ct).ConfigureAwait(true);
                    if (changeReservations)
                    {
                        await _settings.SetAsync(SettingKeys.ReservationValidityDays, days.ToString(CultureInfo.InvariantCulture), ct).ConfigureAwait(true);
                        _loadedReservationValidityDays = days.ToString(CultureInfo.InvariantCulture);
                    }
                },
                "Запис на настройките").ConfigureAwait(true))
        {
            Services.Dialogs.ShowInformation("Настройките са записани.");
        }
    }
}
