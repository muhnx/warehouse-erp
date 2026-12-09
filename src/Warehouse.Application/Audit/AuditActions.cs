namespace Warehouse.Application.Audit;

/// <summary>Наименования на операциите в журнала.</summary>
public static class AuditActions
{
    public const string Create = "Създаване";
    public const string Update = "Промяна";
    public const string Delete = "Изтриване";
    public const string Activate = "Активиране";
    public const string Deactivate = "Деактивиране";
    public const string PriceChange = "Промяна на цени";
    public const string Confirm = "Потвърждаване";
    public const string ReturnToDraft = "Връщане за корекция";
    public const string Post = "Приключване";
    public const string Cancel = "Анулиране";
    public const string Reverse = "Сторниране";
    public const string InventoryFreeze = "Замразяване на наличност";
    public const string InventoryCount = "Преброяване";
    public const string InventoryApprove = "Одобряване на инвентаризация";
    public const string ReservationExpire = "Изтичане на резервация";
    public const string Login = "Вход";
    public const string LoginFailed = "Неуспешен вход";
    public const string Logout = "Изход";
    public const string Register = "Регистрация";
    public const string PasswordChange = "Смяна на парола";
    public const string Import = "Импорт";
    public const string PasswordReset = "Нулиране на парола";
    public const string Unlock = "Отключване";
    public const string SettingChange = "Промяна на настройка";
    public const string Backup = "Архивиране";
    public const string Restore = "Възстановяване";
    public const string BackupDelete = "Изтриване на архив";
}
