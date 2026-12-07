using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Warehouse.Application.Settings;
using Warehouse.Desktop.Navigation;
using Warehouse.Domain.Settings;
using Warehouse.Infrastructure.Storage;

namespace Warehouse.Desktop.ViewModels;

/// <summary>
/// Начален екран. До изграждането на таблото (етап 6) показва състоянието на системата.
/// </summary>
public sealed class HomeViewModel : ViewModelBase, ILoadable
{
    private static readonly CultureInfo Bulgarian = CultureInfo.GetCultureInfo("bg-BG");
    private readonly ISettingsService _settings;
    private readonly AppPaths _paths;
    private readonly TimeProvider _timeProvider;
    private string _baseCurrency = string.Empty;
    private string _valuationMethod = string.Empty;

    public HomeViewModel(ISettingsService settings, AppPaths paths, TimeProvider timeProvider)
    {
        _settings = settings;
        _paths = paths;
        _timeProvider = timeProvider;
    }

    public override string Title => "Начало";

    public string Today => _timeProvider.GetLocalNow().ToString("dddd, d MMMM yyyy 'г.'", Bulgarian);

    public string ApplicationVersion { get; } = AppInfo.Version;

    public string DatabasePath => _paths.DatabasePath;

    public string BackupsFolder => _paths.BackupsFolder;

    public string BaseCurrency
    {
        get => _baseCurrency;
        private set => SetProperty(ref _baseCurrency, value);
    }

    public string ValuationMethod
    {
        get => _valuationMethod;
        private set => SetProperty(ref _valuationMethod, value);
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        BaseCurrency = await _settings.GetAsync(SettingKeys.BaseCurrency, cancellationToken).ConfigureAwait(true) ?? "—";
        string? method = await _settings.GetAsync(SettingKeys.ValuationMethod, cancellationToken).ConfigureAwait(true);
        ValuationMethod = method switch
        {
            "WeightedAverage" => "Среднопретеглена доставна цена",
            "Fifo" => "FIFO",
            _ => method ?? "—",
        };
    }
}
