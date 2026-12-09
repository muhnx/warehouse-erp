using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Warehouse.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Изгледи (SQL VIEW) за справките: регистър на документите, каталог на артикулите и подробни складови остатъци.
    /// Те събират данни от нормализираните таблици с JOIN, без да дублират данни. Сумите се изчисляват в C# с decimal,
    /// защото SQLite пази decimal като текст и SUM в SQL би загубил точност.
    /// </summary>
    public partial class AddReportingViews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE VIEW "vw_DocumentRegister" AS
                SELECT d."Id" AS "DocumentId",
                       d."Number",
                       d."Type",
                       d."Status",
                       d."DocumentDate",
                       d."SourceWarehouseId",
                       sw."Code" || ' – ' || sw."Name" AS "SourceWarehouse",
                       d."TargetWarehouseId",
                       tw."Code" || ' – ' || tw."Name" AS "TargetWarehouse",
                       d."PartnerId",
                       p."Name" AS "PartnerName",
                       u."FullName" AS "AuthorName",
                       (SELECT COUNT(*) FROM "StockDocumentLines" l WHERE l."DocumentId" = d."Id") AS "LineCount",
                       d."ExternalNumber"
                FROM "StockDocuments" d
                LEFT JOIN "Warehouses" sw ON sw."Id" = d."SourceWarehouseId"
                LEFT JOIN "Warehouses" tw ON tw."Id" = d."TargetWarehouseId"
                LEFT JOIN "BusinessPartners" p ON p."Id" = d."PartnerId"
                LEFT JOIN "Users" u ON u."Id" = d."AuthorUserId";
                """);

            migrationBuilder.Sql(
                """
                CREATE VIEW "vw_ProductCatalog" AS
                SELECT p."Id" AS "ProductId",
                       p."Code",
                       p."Name",
                       p."CategoryId",
                       c."Name" AS "CategoryName",
                       u."Code" AS "UnitCode",
                       t."Name" AS "TaxGroupName",
                       (SELECT b."Code" FROM "ProductBarcodes" b WHERE b."ProductId" = p."Id" AND b."IsPrimary" = 1 LIMIT 1) AS "PrimaryBarcode",
                       s."Name" AS "SupplierName",
                       p."Manufacturer",
                       p."PurchasePrice",
                       p."SalePrice",
                       p."MinQuantity",
                       p."IsActive"
                FROM "Products" p
                JOIN "UnitsOfMeasure" u ON u."Id" = p."BaseUnitId"
                LEFT JOIN "ProductCategories" c ON c."Id" = p."CategoryId"
                LEFT JOIN "TaxGroups" t ON t."Id" = p."TaxGroupId"
                LEFT JOIN "BusinessPartners" s ON s."Id" = p."DefaultSupplierId";
                """);

            migrationBuilder.Sql(
                """
                CREATE VIEW "vw_StockBalanceDetails" AS
                SELECT sb."Id" AS "BalanceId",
                       sb."WarehouseId",
                       w."Code" AS "WarehouseCode",
                       w."Name" AS "WarehouseName",
                       sb."LocationId",
                       l."FullCode" AS "LocationCode",
                       sb."ProductId",
                       p."Code" AS "ProductCode",
                       p."Name" AS "ProductName",
                       sb."BatchId",
                       b."BatchNumber",
                       b."ExpiryDate",
                       sb."Status",
                       sb."Quantity",
                       sb."ReservedQuantity",
                       sb."TotalCost"
                FROM "StockBalances" sb
                JOIN "Warehouses" w ON w."Id" = sb."WarehouseId"
                JOIN "Products" p ON p."Id" = sb."ProductId"
                LEFT JOIN "StorageLocations" l ON l."Id" = sb."LocationId"
                LEFT JOIN "Batches" b ON b."Id" = sb."BatchId";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW IF EXISTS \"vw_StockBalanceDetails\";");
            migrationBuilder.Sql("DROP VIEW IF EXISTS \"vw_ProductCatalog\";");
            migrationBuilder.Sql("DROP VIEW IF EXISTS \"vw_DocumentRegister\";");
        }
    }
}
