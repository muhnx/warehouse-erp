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
    private string _productCodePrefix = string.Empty;
    private string _warehouseCodePrefix = string.Empty;
    private string _partnerCodePrefix = string.Empty;
    private bool _autoBarcode = true;
    private bool _loadedAutoBarcode = true;
    private Dictionary<string, string> _loadedPrefixes = new(StringComparer.Ordinal);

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

    /// <summary>Префикс на автоматичните кодове на артикулите (ART- → ART-00001).</summary>
    public string ProductCodePrefix
    {
        get => _productCodePrefix;
        set => SetProperty(ref _productCodePrefix, value);
    }

    /// <summary>Префикс на автоматичните кодове на складовете (SKL- → SKL-01).</summary>
    public string WarehouseCodePrefix
    {
        get => _warehouseCodePrefix;
        set => SetProperty(ref _warehouseCodePrefix, value);
    }

    /// <summary>Префикс на автоматичните кодове на контрагентите (K- → K-0001).</summary>
    public string PartnerCodePrefix
    {
        get => _partnerCodePrefix;
        set => SetProperty(ref _partnerCodePrefix, value);
    }

    /// <summary>Нов артикул без баркод получава автоматичен вътрешен EAN-13 баркод (200…).</summary>
    public bool AutoBarcode
    {
        get => _autoBarcode;
        set => SetProperty(ref _autoBarcode, value);
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        OnPropertyChanged(nameof(CanManageSettings));
        _loadedReservationValidityDays = await _settings.GetAsync(SettingKeys.ReservationValidityDays, cancellationToken).ConfigureAwait(true) ?? "0";
        ReservationValidityDays = _loadedReservationValidityDays;

        _loadedPrefixes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string key in new[] { SettingKeys.ProductCodePrefix, SettingKeys.WarehouseCodePrefix, SettingKeys.PartnerCodePrefix })
        {
            _loadedPrefixes[key] = await _settings.GetAsync(key, cancellationToken).ConfigureAwait(true) ?? string.Empty;
        }

        ProductCodePrefix = _loadedPrefixes[SettingKeys.ProductCodePrefix];
        WarehouseCodePrefix = _loadedPrefixes[SettingKeys.WarehouseCodePrefix];
        PartnerCodePrefix = _loadedPrefixes[SettingKeys.PartnerCodePrefix];
        _loadedAutoBarcode = !bool.TryParse(await _settings.GetAsync(SettingKeys.AutoBarcode, cancellationToken).ConfigureAwait(true), out bool auto) || auto;
        AutoBarcode = _loadedAutoBarcode;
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

                    if (CanManageSettings)
                    {
                        await SavePrefixAsync(SettingKeys.ProductCodePrefix, ProductCodePrefix, ct).ConfigureAwait(true);
                        await SavePrefixAsync(SettingKeys.WarehouseCodePrefix, WarehouseCodePrefix, ct).ConfigureAwait(true);
                        await SavePrefixAsync(SettingKeys.PartnerCodePrefix, PartnerCodePrefix, ct).ConfigureAwait(true);
                        if (AutoBarcode != _loadedAutoBarcode)
                        {
                            await _settings.SetAsync(SettingKeys.AutoBarcode, AutoBarcode ? "true" : "false", ct).ConfigureAwait(true);
                            _loadedAutoBarcode = AutoBarcode;
                        }
                    }
                },
                "Запис на настройките").ConfigureAwait(true))
        {
            Services.Dialogs.ShowInformation("Настройките са записани.");
        }
    }

    private async Task SavePrefixAsync(string key, string value, CancellationToken cancellationToken)
    {
        string trimmed = value.Trim().ToUpperInvariant();
        if (_loadedPrefixes.TryGetValue(key, out string? loaded) && string.Equals(loaded, trimmed, StringComparison.Ordinal))
        {
            return;
        }

        await _settings.SetAsync(key, trimmed, cancellationToken).ConfigureAwait(true);
        _loadedPrefixes[key] = trimmed;
    }
}
