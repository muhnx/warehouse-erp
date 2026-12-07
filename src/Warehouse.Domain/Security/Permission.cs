using Warehouse.Domain.Common;

namespace Warehouse.Domain.Security;

/// <summary>Право във формат Ресурс.Операция, например Receipts.Post.</summary>
public sealed class Permission : Entity
{
    private Permission()
    {
        Code = string.Empty;
        Resource = string.Empty;
        Operation = string.Empty;
        Description = string.Empty;
    }

    public Permission(string resource, string operation, string description)
    {
        Resource = Guard.Required(resource, "Ресурс", 50);
        Operation = Guard.Required(operation, "Операция", 50);
        Code = $"{Resource}.{Operation}";
        Description = Guard.Required(description, "Описание", 200);
    }

    public string Code { get; private set; }

    public string Resource { get; private set; }

    public string Operation { get; private set; }

    public string Description { get; private set; }

    public void ChangeDescription(string description) => Description = Guard.Required(description, "Описание", 200);
}
