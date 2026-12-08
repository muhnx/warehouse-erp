using Warehouse.Domain.Common;

namespace Warehouse.Domain.Administration;

/// <summary>Запазени филтри и колони на потребител за даден изглед.</summary>
public sealed class UserPreference : Entity
{
    private UserPreference()
    {
        ViewKey = string.Empty;
    }

    public UserPreference(long userId, string viewKey)
    {
        UserId = Guard.Id(userId, "Потребител");
        ViewKey = Guard.Required(viewKey, "Изглед", 100);
    }

    public long UserId { get; private set; }

    public string ViewKey { get; private set; }

    public string? FiltersJson { get; private set; }

    public string? ColumnsJson { get; private set; }

    public void Update(string? filtersJson, string? columnsJson)
    {
        FiltersJson = Guard.Optional(filtersJson, "Филтри", 8000);
        ColumnsJson = Guard.Optional(columnsJson, "Колони", 8000);
    }
}
