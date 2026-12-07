using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Warehouse.Application.Settings;
using Warehouse.Domain.Settings;

namespace Warehouse.Desktop.Services;

/// <summary>
/// Сменя речника с цветове (Themes/Light.xaml или Themes/Dark.xaml) в ресурсите на приложението.
/// Стиловете използват DynamicResource, затова промяната се вижда веднага.
/// </summary>
public sealed class ThemeService : IThemeService
{
    private const string ThemeFolder = "Themes/";
    private readonly ISettingsService _settings;

    public ThemeService(ISettingsService settings)
    {
        _settings = settings;
    }

    public AppTheme CurrentTheme { get; private set; } = AppTheme.Light;

    public async Task LoadSavedThemeAsync(CancellationToken cancellationToken = default)
    {
        string? saved = await _settings.GetAsync(SettingKeys.UiTheme, cancellationToken).ConfigureAwait(true);
        AppTheme theme = Enum.TryParse(saved, ignoreCase: true, out AppTheme parsed) ? parsed : AppTheme.Light;
        Apply(theme);
    }

    public async Task ApplyAndSaveAsync(AppTheme theme, CancellationToken cancellationToken = default)
    {
        Apply(theme);
        await _settings.SetAsync(SettingKeys.UiTheme, theme.ToString(), cancellationToken).ConfigureAwait(true);
    }

    private void Apply(AppTheme theme)
    {
        var resources = System.Windows.Application.Current.Resources.MergedDictionaries;
        ResourceDictionary? current = resources.FirstOrDefault(d =>
            d.Source is not null && d.Source.OriginalString.StartsWith(ThemeFolder, StringComparison.OrdinalIgnoreCase)
            && !d.Source.OriginalString.EndsWith("Styles.xaml", StringComparison.OrdinalIgnoreCase));

        var replacement = new ResourceDictionary
        {
            Source = new Uri($"{ThemeFolder}{theme}.xaml", UriKind.Relative),
        };

        if (current is null)
        {
            resources.Insert(0, replacement);
        }
        else
        {
            resources[resources.IndexOf(current)] = replacement;
        }

        CurrentTheme = theme;
    }
}
