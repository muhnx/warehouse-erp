using System.Collections.Generic;
using System.Linq;
using Warehouse.Domain.Enums;

namespace Warehouse.Domain.Security;

/// <summary>Определение на право в каталога.</summary>
public sealed record PermissionDefinition(string Resource, string Operation, string Description)
{
    public string Code => $"{Resource}.{Operation}";
}

/// <summary>Пълният списък от права, които приложението проверява. Записва се в таблица Permissions при стартиране.</summary>
public static class PermissionCatalog
{
    public static class Resources
    {
        public const string Products = "Products";
        public const string Partners = "Partners";
        public const string Warehouses = "Warehouses";
        public const string Receipts = "Receipts";
        public const string Issues = "Issues";
        public const string Transfers = "Transfers";
        public const string Reservations = "Reservations";
        public const string Corrections = "Corrections";
        public const string Documents = "Documents";
        public const string Inventory = "Inventory";
        public const string Reports = "Reports";
        public const string Stock = "Stock";
        public const string Import = "Import";
        public const string Users = "Users";
        public const string Roles = "Roles";
        public const string Settings = "Settings";
        public const string Backups = "Backups";
        public const string AuditLog = "AuditLog";
    }

    public static class Operations
    {
        public const string View = "View";
        public const string Edit = "Edit";
        public const string Post = "Post";
        public const string Cancel = "Cancel";
        public const string Reverse = "Reverse";
        public const string DeleteDraft = "DeleteDraft";
        public const string DeleteOwnDraft = "DeleteOwnDraft";
        public const string ManageBarcodes = "ManageBarcodes";
        public const string Count = "Count";
        public const string Approve = "Approve";
        public const string Export = "Export";
        public const string ViewCost = "ViewCost";
        public const string ViewSalePrice = "ViewSalePrice";
        public const string AllowNegative = "AllowNegative";
        public const string IssueExpired = "IssueExpired";
        public const string Run = "Run";
        public const string Manage = "Manage";
    }

    /// <summary>Групи складови документи, за които правата се дават заедно.</summary>
    public static readonly IReadOnlyList<string> DocumentResources = new[]
    {
        Resources.Receipts, Resources.Issues, Resources.Transfers, Resources.Reservations, Resources.Corrections,
    };

    public static IReadOnlyList<PermissionDefinition> All { get; } = Build();

    public static string Code(string resource, string operation) => $"{resource}.{operation}";

    /// <summary>Ресурсът, чиито права важат за даден вид документ. Инвентаризацията има собствени права.</summary>
    public static string ResourceFor(DocumentType type) => type switch
    {
        DocumentType.WarehouseReceipt or DocumentType.SupplierDelivery
            or DocumentType.CustomerReturn or DocumentType.InternalReceipt => Resources.Receipts,
        DocumentType.Sale or DocumentType.SupplierReturn or DocumentType.InternalIssue => Resources.Issues,
        DocumentType.Transfer or DocumentType.LocationMove => Resources.Transfers,
        DocumentType.Reservation or DocumentType.ReservationRelease => Resources.Reservations,
        DocumentType.StockCorrection or DocumentType.Scrap => Resources.Corrections,
        DocumentType.Inventory => Resources.Inventory,
        DocumentType.Reversal => Resources.Documents,
        _ => throw new System.ArgumentOutOfRangeException(nameof(type), type, null),
    };

    private static List<PermissionDefinition> Build()
    {
        var list = new List<PermissionDefinition>
        {
            new(Resources.Products, Operations.View, "Преглед на артикули"),
            new(Resources.Products, Operations.Edit, "Създаване и редактиране на артикули"),
            new(Resources.Products, Operations.ManageBarcodes, "Добавяне и премахване на баркодове"),
            new(Resources.Partners, Operations.View, "Преглед на контрагенти"),
            new(Resources.Partners, Operations.Edit, "Създаване и редактиране на контрагенти"),
            new(Resources.Warehouses, Operations.View, "Преглед на складове и складови места"),
            new(Resources.Warehouses, Operations.Edit, "Създаване и редактиране на складове и складови места"),
        };

        var documentNames = new Dictionary<string, string>
        {
            [Resources.Receipts] = "заприхождаване (доставки, връщания от клиент, вътрешно заприхождаване)",
            [Resources.Issues] = "изписване (продажби, връщания към доставчик, вътрешно изписване)",
            [Resources.Transfers] = "трансфери и премествания",
            [Resources.Reservations] = "резервации",
            [Resources.Corrections] = "корекции и бракуване",
        };

        foreach (string resource in DocumentResources)
        {
            string name = documentNames[resource];
            list.Add(new(resource, Operations.View, $"Преглед на документи за {name}"));
            list.Add(new(resource, Operations.Edit, $"Създаване и редактиране на документи за {name}"));
            list.Add(new(resource, Operations.Post, $"Приключване на документи за {name}"));
            list.Add(new(resource, Operations.Cancel, $"Анулиране на неприключени документи за {name}"));
            list.Add(new(resource, Operations.DeleteDraft, $"Изтриване на чернови за {name}"));
            list.Add(new(resource, Operations.DeleteOwnDraft, $"Изтриване на собствени чернови за {name}"));
        }

        list.AddRange(new PermissionDefinition[]
        {
            new(Resources.Documents, Operations.Reverse, "Сторниране на приключени документи"),
            new(Resources.Inventory, Operations.View, "Преглед на инвентаризации"),
            new(Resources.Inventory, Operations.Edit, "Създаване на инвентаризации"),
            new(Resources.Inventory, Operations.Count, "Въвеждане на преброявания"),
            new(Resources.Inventory, Operations.Approve, "Одобряване на инвентаризации"),
            new(Resources.Reports, Operations.View, "Преглед на справки"),
            new(Resources.Reports, Operations.Export, "Експорт на справки и списъци"),
            new(Resources.Reports, Operations.ViewCost, "Преглед на доставни цени и себестойност"),
            new(Resources.Reports, Operations.ViewSalePrice, "Преглед на продажни цени"),
            new(Resources.Stock, Operations.AllowNegative, "Изписване при недостатъчна наличност"),
            new(Resources.Stock, Operations.IssueExpired, "Изписване на стока с изтекъл срок"),
            new(Resources.Import, Operations.Run, "Импорт на данни"),
            new(Resources.Users, Operations.Manage, "Управление на потребители"),
            new(Resources.Roles, Operations.Manage, "Управление на роли и права"),
            new(Resources.Settings, Operations.Manage, "Промяна на системните настройки"),
            new(Resources.Backups, Operations.Manage, "Архивиране и възстановяване"),
            new(Resources.AuditLog, Operations.View, "Преглед на журнала на действията"),
        });

        return list;
    }

    internal static IEnumerable<string> Codes(params string[] codes) => codes;

    internal static IEnumerable<string> ForResources(IEnumerable<string> resources, params string[] operations) =>
        resources.SelectMany(r => operations.Select(o => Code(r, o)));
}
