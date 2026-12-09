using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Warehouse.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Ценовата история остава защитена от изтриване за всеки артикул със складова история (движения, редове в документи
    /// или инвентаризации). Позволява се само заедно с изтриването на артикул, който никога не е използван,
    /// защото иначе създаден по грешка артикул с начални цени не би могъл да се изтрие.
    /// </summary>
    public partial class AllowDeletingUnusedProducts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TR_PriceHistory_NoDelete\";");
            migrationBuilder.Sql(
                """
                CREATE TRIGGER "TR_PriceHistory_NoDelete" BEFORE DELETE ON "PriceHistory"
                WHEN EXISTS (SELECT 1 FROM "StockMovements" m WHERE m."ProductId" = OLD."ProductId")
                  OR EXISTS (SELECT 1 FROM "StockDocumentLines" l WHERE l."ProductId" = OLD."ProductId")
                  OR EXISTS (SELECT 1 FROM "InventoryLines" i WHERE i."ProductId" = OLD."ProductId")
                BEGIN SELECT RAISE(ABORT, 'Записите в PriceHistory не могат да се изтриват.'); END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TR_PriceHistory_NoDelete\";");
            migrationBuilder.Sql(
                "CREATE TRIGGER \"TR_PriceHistory_NoDelete\" BEFORE DELETE ON \"PriceHistory\" " +
                "BEGIN SELECT RAISE(ABORT, 'Записите в PriceHistory не могат да се изтриват.'); END;");
        }
    }
}
