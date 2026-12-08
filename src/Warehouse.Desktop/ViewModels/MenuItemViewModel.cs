using System;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Warehouse.Application.Security;

namespace Warehouse.Desktop.ViewModels;

/// <summary>
/// Елемент от основното меню. Наличен е, когато модулът е реализиран и потребителят има поне едно от изброените права.
/// </summary>
public sealed class MenuItemViewModel : ObservableObject
{
    private readonly string[] _anyOfPermissions;
    private readonly string? _plannedReason;
    private bool _hasPermission;

    public MenuItemViewModel(int order, string title, Type? viewModelType, string? plannedReason = null, params string[] anyOfPermissions)
    {
        Order = order;
        Title = title;
        ViewModelType = viewModelType;
        _plannedReason = plannedReason;
        _anyOfPermissions = anyOfPermissions;
        _hasPermission = anyOfPermissions.Length == 0;
    }

    public int Order { get; }

    public string Title { get; }

    /// <summary>Тип на ViewModel или <c>null</c>, ако модулът още не е реализиран.</summary>
    public Type? ViewModelType { get; }

    public bool IsAvailable => ViewModelType is not null && _hasPermission;

    public string? UnavailableReason => ViewModelType is null
        ? _plannedReason ?? "Модулът не е наличен."
        : _hasPermission ? null : "Нямате права за този модул.";

    public string ToolTip => IsAvailable ? ShortcutText : UnavailableReason ?? Title;

    /// <summary>Прилага правата на влезлия потребител.</summary>
    public void ApplyAccess(UserAccess? access)
    {
        _hasPermission = _anyOfPermissions.Length == 0 || (access is not null && _anyOfPermissions.Any(access.Has));
        OnPropertyChanged(nameof(IsAvailable));
        OnPropertyChanged(nameof(UnavailableReason));
        OnPropertyChanged(nameof(ToolTip));
    }

    private string ShortcutText => Order switch
    {
        <= 9 => $"Клавиш: Ctrl+{Order}",
        14 => "Клавиш: F1",
        _ => Title,
    };
}
