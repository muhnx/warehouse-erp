using System.Collections.Generic;
using Warehouse.Infrastructure.Storage;

namespace Warehouse.Desktop.ViewModels;

public sealed record ShortcutInfo(string Keys, string Description);

public sealed class HelpViewModel : ViewModelBase
{
    private readonly AppPaths _paths;

    public HelpViewModel(AppPaths paths)
    {
        _paths = paths;
    }

    public override string Title => "Помощ";

    public string ApplicationVersion { get; } = AppInfo.Version;

    public string DataFolder => _paths.DataFolder;

    public string BackupsFolder => _paths.BackupsFolder;

    public string LogsFolder => _paths.LogsFolder;

    public IReadOnlyList<ShortcutInfo> Shortcuts { get; } = new List<ShortcutInfo>
    {
        new("Ctrl+1 … Ctrl+9", "Отваряне на модул от менюто по номер (наличните модули)"),
        new("Ctrl+0", "Продажба"),
        new("F9", "Записва продажбата (в екран „Продажба“) или приключва документа"),
        new("F1", "Помощ"),
        new("Ctrl+T", "Смяна между светла и тъмна тема"),
        new("Tab / Shift+Tab", "Преминаване между полетата"),
        new("Стрелки нагоре и надолу", "Избор в менюто"),
    };
}
