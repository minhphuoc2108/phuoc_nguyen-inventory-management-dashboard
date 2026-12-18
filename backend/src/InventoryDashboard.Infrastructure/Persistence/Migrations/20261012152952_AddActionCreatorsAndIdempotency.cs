using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InventoryDashboard.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddActionCreatorsAndIdempotency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CreatedBy",
                table: "ActionHistory",
                type: "TEXT",
                maxLength: 120,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                table: "ActionHistory",
                type: "TEXT",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ActionHistory_VehicleId_IdempotencyKey",
                table: "ActionHistory",
                columns: new[] { "VehicleId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ActionHistory_VehicleId_IdempotencyKey",
                table: "ActionHistory");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                table: "ActionHistory");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "ActionHistory");
        }
    }
}
