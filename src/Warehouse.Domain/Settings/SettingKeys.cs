namespace Warehouse.Domain.Settings;

/// <summary>Ключове на системните настройки, съхранявани в таблица ApplicationSettings.</summary>
public static class SettingKeys
{
    public const string UiTheme = "Ui.Theme";
    public const string BaseCurrency = "General.BaseCurrency";
    public const string ValuationMethod = "Valuation.Method";
    public const string AllowNegativeStock = "Stock.AllowNegative";

    /// <summary>Дата (yyyy-MM-dd), до която включително периодът е заключен. Празно = няма заключен период.</summary>
    public const string StockLockedUntil = "Stock.LockedUntil";

    /// <summary>Валидност на нова резервация в дни; 0 – без срок.</summary>
    public const string ReservationValidityDays = "Stock.ReservationValidityDays";
    public const string BackupKeepCount = "Backup.KeepCount";
    public const string BackupOnExit = "Backup.OnExit";
    public const string BackupFolder = "Backup.Folder";
    public const string BackupIntervalHours = "Backup.IntervalHours";
    public const string LoginMaxFailedAttempts = "Security.MaxFailedLoginAttempts";
    public const string LoginLockoutMinutes = "Security.LockoutMinutes";

    /// <summary>Дали от екрана за вход може да се създаде нов профил с роля „Наблюдател“ (true/false).</summary>
    public const string SelfRegistrationEnabled = "Security.SelfRegistration";
}
