using System;

namespace Warehouse.Desktop.ViewModels;

/// <summary>Елемент от основното меню.</summary>
public sealed class MenuItemViewModel
{
    public MenuItemViewModel(int order, string title, Type? viewModelType, string? unavailableReason = null)
    {
        Order = order;
        Title = title;
        ViewModelType = viewModelType;
        UnavailableReason = unavailableReason;
    }

    public int Order { get; }

    public string Title { get; }

    /// <summary>Тип на ViewModel или <c>null</c>, ако модулът още не е наличен.</summary>
    public Type? ViewModelType { get; }

    public bool IsAvailable => ViewModelType is not null;

    public string? UnavailableReason { get; }

    public string ToolTip => IsAvailable ? ShortcutText : UnavailableReason ?? "Модулът не е наличен.";

    private string ShortcutText => Order switch
    {
        <= 9 => $"Клавиш: Ctrl+{Order}",
        14 => "Клавиш: F1",
        _ => Title,
    };
}
