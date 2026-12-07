using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Desktop.Services;

namespace Warehouse.Desktop.ViewModels;

public sealed record ThemeOption(AppTheme Theme, string DisplayName);

public sealed partial class SettingsViewModel : ViewModelBase
{
    private readonly IThemeService _themeService;
    private readonly IDialogService _dialogs;
    private readonly IErrorHandler _errorHandler;
    private ThemeOption _selectedTheme;

    public SettingsViewModel(IThemeService themeService, IDialogService dialogs, IErrorHandler errorHandler)
    {
        _themeService = themeService;
        _dialogs = dialogs;
        _errorHandler = errorHandler;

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

    [RelayCommand]
    private async Task SaveAsync()
    {
        IsBusy = true;
        try
        {
            await _themeService.ApplyAndSaveAsync(SelectedTheme.Theme).ConfigureAwait(true);
            _dialogs.ShowInformation("Настройките са записани.");
        }
        catch (Exception ex)
        {
            _errorHandler.Handle(ex, "Запис на настройките");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
