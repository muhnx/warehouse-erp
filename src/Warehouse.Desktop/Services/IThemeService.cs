using System.Threading;
using System.Threading.Tasks;

namespace Warehouse.Desktop.Services;

public enum AppTheme
{
    Light,
    Dark,
}

public interface IThemeService
{
    AppTheme CurrentTheme { get; }

    /// <summary>Зарежда записаната тема от настройките и я прилага.</summary>
    Task LoadSavedThemeAsync(CancellationToken cancellationToken = default);

    /// <summary>Прилага темата веднага и я записва като настройка.</summary>
    Task ApplyAndSaveAsync(AppTheme theme, CancellationToken cancellationToken = default);
}
