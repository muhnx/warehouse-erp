namespace Warehouse.Domain.Settings;

/// <summary>Ключове на системните настройки, съхранявани в таблица ApplicationSettings.</summary>
public static class SettingKeys
{
    public const string UiTheme = "Ui.Theme";
    public const string BaseCurrency = "General.BaseCurrency";
    public const string ValuationMethod = "Valuation.Method";
    public const string AllowNegativeStock = "Stock.AllowNegative";
    public const string BackupKeepCount = "Backup.KeepCount";
    public const string BackupOnExit = "Backup.OnExit";
    public const string LoginMaxFailedAttempts = "Security.MaxFailedLoginAttempts";
    public const string LoginLockoutMinutes = "Security.LockoutMinutes";
}
