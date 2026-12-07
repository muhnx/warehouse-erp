using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Dashboard;
using Warehouse.Application.Settings;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Services;
using Warehouse.Domain.Security;
using Warehouse.Domain.Settings;
using Warehouse.Infrastructure.Storage;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels;

/// <summary>Табло: основните показатели за разрешените складове, последни операции и класации на артикули.</summary>
public sealed partial class HomeViewModel : WorkspaceViewModel, ILoadable
{
    private static readonly CultureInfo Bulgarian = CultureInfo.GetCultureInfo("bg-BG");
    private readonly IDashboardService _dashboard;
    private readonly ISettingsService _settings;
    private readonly AppPaths _paths;
    private readonly TimeProvider _timeProvider;
    private DashboardDto? _data;
    private string _baseCurrency = string.Empty;
    private string _valuationMethod = string.Empty;
    private bool _canSeeDashboard;

    public HomeViewModel(ViewModelServices services, IDashboardService dashboard, ISettingsService settings, AppPaths paths, TimeProvider timeProvider)
        : base(services)
    {
        _dashboard = dashboard;
        _settings = settings;
        _paths = paths;
        _timeProvider = timeProvider;
    }

    public override string Title => "Начало";

    public string Today => _timeProvider.GetLocalNow().ToString("dddd, d MMMM yyyy 'г.'", Bulgarian);

    public string ApplicationVersion { get; } = AppInfo.Version;

    public string DatabasePath => _paths.DatabasePath;

    public string BackupsFolder => _paths.BackupsFolder;

    public DashboardDto? Data
    {
        get => _data;
        private set
        {
            if (SetProperty(ref _data, value))
            {
                OnPropertyChanged(nameof(StockValueText));
                OnPropertyChanged(nameof(ExpiringLabel));
                OnPropertyChanged(nameof(SlowMovingLabel));
            }
        }
    }

    /// <summary>Таблото изисква право за справки; без него се показва само състоянието на системата.</summary>
    public bool CanSeeDashboard
    {
        get => _canSeeDashboard;
        private set => SetProperty(ref _canSeeDashboard, value);
    }

    public string StockValueText => Data?.StockValue is decimal value
        ? string.Format(Bulgarian, "{0:N2} {1}", value, BaseCurrency)
        : "Няма право";

    public string ExpiringLabel => $"Изтичащи партиди (до {Data?.ExpiryWarningDays ?? 30} дни)";

    public string SlowMovingLabel => $"Залежали артикули (без изписване над {Data?.SlowMovingDays ?? 90} дни)";

    public ObservableCollection<RecentDocumentDto> RecentDocuments { get; } = new();

    public ObservableCollection<ProductActivityDto> TopMovedProducts { get; } = new();

    public ObservableCollection<ProductActivityDto> SlowMovingProducts { get; } = new();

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
        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        BaseCurrency = await _settings.GetAsync(SettingKeys.BaseCurrency, cancellationToken).ConfigureAwait(true) ?? "—";
        string? method = await _settings.GetAsync(SettingKeys.ValuationMethod, cancellationToken).ConfigureAwait(true);
        ValuationMethod = method switch
        {
            "WeightedAverage" => "Среднопретеглена доставна цена",
            "Fifo" => "FIFO",
            _ => method ?? "—",
        };

        CanSeeDashboard = Can(Code(Resources.Reports, Operations.View));
        if (CanSeeDashboard)
        {
            await LoadDashboardAsync(cancellationToken).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task RefreshAsync() => await RunAsync(LoadDashboardAsync, Title).ConfigureAwait(true);

    private async Task LoadDashboardAsync(CancellationToken cancellationToken)
    {
        if (!CanSeeDashboard)
        {
            return;
        }

        DashboardDto data = await _dashboard.GetAsync(cancellationToken).ConfigureAwait(true);
        Replace(RecentDocuments, data.RecentDocuments);
        Replace(TopMovedProducts, data.TopMovedProducts);
        Replace(SlowMovingProducts, data.SlowMovingProducts);
        Data = data;
    }

    private static void Replace<T>(ObservableCollection<T> target, System.Collections.Generic.IEnumerable<T> items)
    {
        target.Clear();
        foreach (T item in items)
        {
            target.Add(item);
        }
    }
}
