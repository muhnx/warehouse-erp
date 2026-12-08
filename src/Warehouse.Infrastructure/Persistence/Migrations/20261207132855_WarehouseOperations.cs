using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Warehouse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WarehouseOperations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_InventoryDocuments_Stage",
                table: "InventoryDocuments");

            migrationBuilder.AddColumn<int>(
                name: "Direction",
                table: "StockDocumentLines",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "SerialNumberId",
                table: "Reservations",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_StockDocumentLines_Direction",
                table: "StockDocumentLines",
                sql: "\"Direction\" IS NULL OR \"Direction\" IN (1, -1)");

            migrationBuilder.CreateIndex(
                name: "IX_Reservations_SerialNumberId",
                table: "Reservations",
                column: "SerialNumberId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InventoryDocuments_Stage",
                table: "InventoryDocuments",
                sql: "\"Stage\" BETWEEN 1 AND 6");

            migrationBuilder.AddForeignKey(
                name: "FK_Reservations_SerialNumbers_SerialNumberId",
                table: "Reservations",
                column: "SerialNumberId",
                principalTable: "SerialNumbers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Reservations_SerialNumbers_SerialNumberId",
                table: "Reservations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_StockDocumentLines_Direction",
                table: "StockDocumentLines");

            migrationBuilder.DropIndex(
                name: "IX_Reservations_SerialNumberId",
                table: "Reservations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InventoryDocuments_Stage",
                table: "InventoryDocuments");

            migrationBuilder.DropColumn(
                name: "Direction",
                table: "StockDocumentLines");

            migrationBuilder.DropColumn(
                name: "SerialNumberId",
                table: "Reservations");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InventoryDocuments_Stage",
                table: "InventoryDocuments",
                sql: "\"Stage\" BETWEEN 1 AND 5");
        }
    }
}
