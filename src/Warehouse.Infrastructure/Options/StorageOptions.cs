namespace Warehouse.Infrastructure.Options;

/// <summary>Секция "Storage" от appsettings.json. Пътищата поддържат променливи на средата.</summary>
public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    public string BackupsFolder { get; set; } = @"%ProgramData%\WarehouseErp\Backups";

    public string ImagesFolder { get; set; } = @"%ProgramData%\WarehouseErp\Images";

    public string LogsFolder { get; set; } = @"%LocalAppData%\WarehouseErp\Logs";
}
