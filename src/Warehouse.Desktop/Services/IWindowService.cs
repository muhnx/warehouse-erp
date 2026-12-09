using Warehouse.Desktop.ViewModels;

namespace Warehouse.Desktop.Services;

/// <summary>Показва ViewModel в модален прозорец. Изгледът се избира чрез DataTemplate.</summary>
public interface IWindowService
{
    /// <summary>Показва диалога и връща true, ако е затворен с потвърждение.</summary>
    bool ShowDialog(DialogViewModelBase viewModel);

    /// <summary>Скрива основния прозорец (при изход от профила, докато се показва екранът за вход).</summary>
    void HideMainWindow();

    /// <summary>Показва отново основния прозорец след нов вход.</summary>
    void ShowMainWindow();

    /// <summary>Затваря приложението (например след възстановяване на базата от архив).</summary>
    void ShutdownApplication();
}
