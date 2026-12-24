using System.Collections.Generic;

namespace Warehouse.Domain.Settings;

/// <summary>Стандартни стойности на настройките, създавани при първо стартиране.</summary>
public static class DefaultSettings
{
    public static IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>
    {
        [SettingKeys.UiTheme] = "Light",
        [SettingKeys.BaseCurrency] = "EUR",
        [SettingKeys.ValuationMethod] = "WeightedAverage",
        [SettingKeys.AllowNegativeStock] = "false",
        [SettingKeys.StockLockedUntil] = "",
        [SettingKeys.ReservationValidityDays] = "0",
        [SettingKeys.BackupKeepCount] = "20",
        [SettingKeys.BackupOnExit] = "true",
        [SettingKeys.BackupFolder] = "",
        [SettingKeys.BackupIntervalHours] = "0",
        [SettingKeys.LoginMaxFailedAttempts] = "5",
        [SettingKeys.LoginLockoutMinutes] = "15",
        [SettingKeys.SelfRegistrationEnabled] = "true",
        [SettingKeys.ProductCodePrefix] = "ART-",
        [SettingKeys.WarehouseCodePrefix] = "SKL-",
        [SettingKeys.PartnerCodePrefix] = "K-",
        [SettingKeys.AutoBarcode] = "true",
    };
}
